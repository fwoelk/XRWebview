using UnityEngine;

namespace OpenWebViewKit
{
    /// <summary>
    /// World-space driver for an <see cref="OpenWebView"/>: shows the live page texture on a quad
    /// and converts a pointing ray (an XR controller ray, or the Editor mouse) into WebView
    /// pointer/scroll input.
    ///
    /// The quad needs a <see cref="MeshCollider"/> so raycasts return a texture coordinate
    /// (<c>RaycastHit.textureCoord</c>), which is mapped to the page. The material samples the
    /// page texture; the prefab's material flips V so the (top-down) Android bitmap shows upright.
    ///
    /// This component is deliberately input-system agnostic: feed it rays via <see cref="ProcessRay"/>
    /// (or pre-computed UVs via <see cref="ProcessPoint"/>) from whatever input source you have.
    /// </summary>
    [RequireComponent(typeof(MeshRenderer))]
    [RequireComponent(typeof(MeshCollider))]
    public class WebViewPanel : MonoBehaviour
    {
        [Tooltip("The WebView this panel displays. If left empty, an OpenWebView on the same GameObject is used.")]
        [SerializeField] OpenWebView _webView;

        [Tooltip("Maximum ray distance when raycasting against the panel.")]
        [SerializeField] float _maxRayDistance = 50f;

        [Tooltip("Pixels of page scroll per unit of scroll delta fed to ProcessRay.")]
        [SerializeField] float _scrollScale = 40f;

        [Tooltip("Pinch-zoom speed per unit of zoom delta fed to ProcessRay (per frame, compounding). " +
                 "Higher = faster zoom. Zoom is centered on the ray's hit point.")]
        [SerializeField] float _zoomSensitivity = 0.03f;

        [Tooltip("If enabled, holding past the dead-zone and moving sends a touch drag (PointerMove) — " +
                 "for video scrubbers, range sliders, scrollbar thumbs, selection handles, canvas drawing. " +
                 "Input is injected as TOUCH (the only path Android lets an app turn into web input), so a " +
                 "drag manipulates the element under the pointer; on empty/scrollable content it scrolls, " +
                 "like dragging on a touchscreen. A still press stays a click (dead-zone).")]
        [SerializeField] bool _dragEnabled = true;

        [Tooltip("Movement dead-zone in normalized UV before a held press becomes a drag (only used when " +
                 "Drag Enabled). Absorbs residual ray jitter so a press stays a click/long-press; a " +
                 "deliberate drag (scrubber/slider/selection handle) crosses it.")]
        [SerializeField] float _moveDeadZone = 0.025f;

        [Tooltip("Smooths the controller-ray hit point to tame tracking jitter (0 = raw; higher = steadier " +
                 "but slightly laggier). Steady aim makes taps land precisely (e.g. tap-to-seek on a thin " +
                 "video scrubber) and keeps a tap from drifting into a drag.")]
        [Range(0f, 0.9f)] [SerializeField] float _pointerSmoothing = 0.55f;

        MeshRenderer _renderer;
        MeshCollider _collider;
        MaterialPropertyBlock _mpb;
        bool _wasPressed;
        Vector2 _lastUv;
        bool _haveLastUv;
        Vector2 _pressUv;
        bool _dragging;
        Vector2 _lastHoverUv = new Vector2(-1f, -1f);
        const float HoverEpsilon = 0.0015f; // min UV move before re-sending a hover (avoids idle spam)
        const float HoverRefreshDelay = 0.15f; // settle time before re-hit-testing hover after the page moves
        float _hoverRefreshAt; // unscaled time of the pending refresh; <= 0 when none is scheduled
        Vector2 _smoothUv;
        bool _haveSmooth;
        bool _scrolling; // a touch-scroll gesture is in progress (ScrollTouch..ScrollTouchEnd)
        bool _selecting; // a text-selection drag is in progress (SelectBetween..ReportSelection)
        Vector2 _selStart; // anchor UV of the current selection drag

        /// <summary>The WebView driven by this panel.</summary>
        public OpenWebView WebView => _webView;

        void Reset()
        {
            _webView = GetComponent<OpenWebView>();
        }

        void Awake()
        {
            EnsureRefs();
        }

        void OnEnable()
        {
            EnsureRefs();
            if (_webView == null) return;
            _webView.OnScrollChanged += OnPageScrolled;
            _webView.OnZoomChanged += OnZoomChanged;
            _webView.OnPageLoaded += OnPageLoaded;
        }

        void OnDisable()
        {
            if (_webView == null) return;
            _webView.OnScrollChanged -= OnPageScrolled;
            _webView.OnZoomChanged -= OnZoomChanged;
            _webView.OnPageLoaded -= OnPageLoaded;
        }

        // Lazily (re)acquire runtime refs. Awake does not re-run after a domain reload (e.g. a
        // recompile while in Play mode), which nulls non-serialized fields like _mpb — so guard here.
        void EnsureRefs()
        {
            if (_renderer == null) _renderer = GetComponent<MeshRenderer>();
            if (_collider == null) _collider = GetComponent<MeshCollider>();
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            if (_webView == null) _webView = GetComponent<OpenWebView>();
        }

        void LateUpdate()
        {
            RefreshHoverIfDue();
            // Keep the displayed texture pointed at the (possibly reallocated) live texture.
            if (_webView == null || _webView.Texture == null) return;
            EnsureRefs();
            if (_renderer == null) return;
            _renderer.GetPropertyBlock(_mpb);
            _mpb.SetTexture(ShaderIds.BaseMap, _webView.Texture);
            _mpb.SetTexture(ShaderIds.MainTex, _webView.Texture);
            _renderer.SetPropertyBlock(_mpb);
        }

        /// <summary>
        /// Raycast the panel with <paramref name="ray"/>. If it hits, returns the hit UV
        /// (bottom-left origin, matching the WebView's normalized pointer space).
        /// </summary>
        public bool TryRaycast(Ray ray, out Vector2 uv)
        {
            uv = default;
            EnsureRefs();
            if (_collider == null) return false;
            if (_collider.Raycast(ray, out RaycastHit hit, _maxRayDistance))
            {
                uv = hit.textureCoord;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Drive the WebView from a pointing ray and a pressed state. Call every frame.
        /// Handles down/move/up transitions and (optionally) scrolling while pressed.
        /// </summary>
        /// <param name="ray">Pointing ray (controller or camera-through-cursor).</param>
        /// <param name="pressed">Whether the "click" button is held this frame.</param>
        /// <param name="scrollDelta">Optional scroll delta in arbitrary units (see scrollScale).</param>
        /// <param name="zoomDelta">Optional pinch-zoom delta (per frame; + zooms in, - zooms out). When
        /// active it takes priority over scrolling, and zooms around the ray's hit point.</param>
        /// <param name="selecting">When true, a held press drives link-agnostic text selection (the page
        /// Selection API) from the press anchor to the pointer instead of normal click/drag/scroll — see
        /// <see cref="OpenWebView.SelectBetween"/>. Releasing raises <see cref="OpenWebView.OnTextSelected"/>.</param>
        public void ProcessRay(Ray ray, bool pressed, Vector2 scrollDelta = default, float zoomDelta = 0f, bool selecting = false)
        {
            bool hit = TryRaycast(ray, out Vector2 uv);
            // Smooth the hit point to tame controller-ray jitter (steadier aim; cleaner taps + caret placement).
            if (hit && _pointerSmoothing > 0f)
            {
                _smoothUv = _haveSmooth ? Vector2.Lerp(uv, _smoothUv, _pointerSmoothing) : uv;
                _haveSmooth = true;
                uv = _smoothUv;
            }

            // Text-selection mode short-circuits pointer/scroll/zoom: drag from the anchor to the pointer
            // drives the page Selection API (no synthetic touch, so it crosses hyperlinks); release reports.
            if (selecting || _selecting)
            {
                if (selecting && hit && pressed)
                {
                    if (!_selecting) { _selStart = uv; _selecting = true; }
                    if (_webView != null) _webView.SelectBetween(_selStart, uv);
                }
                else if (_selecting) // released, or left select mode / the panel
                {
                    if (_webView != null) _webView.ReportSelection();
                    _selecting = false;
                }
                _wasPressed = pressed;
                if (!hit) _haveSmooth = false;
                return;
            }

            if (hit)
            {
                ProcessPoint(uv, pressed);
            }
            else
            {
                _haveSmooth = false;
                if (_wasPressed) ReleaseOutside();
                // Left the panel: clear any :hover (once).
                if (_webView != null && _lastHoverUv.x >= 0f) { _webView.HoverExit(_lastHoverUv); _lastHoverUv = new Vector2(-1f, -1f); }
            }

            // Zoom toward the aim point: programmatic page-zoom (not a synthetic pinch), so it works over
            // any element and pins the point under the ray. Per-frame multiplier from the zoom input.
            bool wantZoom = hit && !pressed && Mathf.Abs(zoomDelta) > 1e-4f && _webView != null;
            if (wantZoom)
                _webView.ZoomBy(uv, 1f + zoomDelta * _zoomSensitivity);

            // Engine-native scroll: while the user pushes scroll input and isn't trigger-dragging or
            // zooming, drive a synthetic touch-pan so the WebView scrolls kinetically and flings natively
            // on release. Gated on !pressed/!wantZoom so it never fights another touch stream; ended
            // (-> fling) the frame the input stops or the pointer leaves the panel.
            bool wantScroll = hit && !pressed && !wantZoom && scrollDelta.sqrMagnitude > 0f && _webView != null;
            if (wantScroll)
            {
                // uv is the hit point so the element under the pointer scrolls. Negate y so the gesture
                // matches the input direction (pushing the stick up scrolls the page up).
                _webView.ScrollTouch(uv, new Vector2(scrollDelta.x * _scrollScale, -scrollDelta.y * _scrollScale));
                _scrolling = true;
            }
            else if (_scrolling)
            {
                _webView.ScrollTouchEnd();
                _scrolling = false;
            }
        }

        /// <summary>
        /// Drive the WebView from an already-computed UV (bottom-left origin) and a pressed state.
        /// </summary>
        public void ProcessPoint(Vector2 uv, bool pressed)
        {
            if (_webView == null) return;
            uv = new Vector2(Mathf.Clamp01(uv.x), Mathf.Clamp01(uv.y));

            if (pressed && !_wasPressed)
            {
                _webView.PointerDown(uv);
                _pressUv = uv;
                _dragging = false;
            }
            else if (pressed)
            {
                // Held -> touch drag. Wait until the pointer clearly leaves the press point (dead-zone)
                // so a still press stays a clean click. A drag manipulates the element/selection under
                // the pointer (scrubber/slider/handle); on empty or scrollable content it scrolls, the
                // same touch semantics as dragging on a phone.
                if (_dragEnabled)
                {
                    if (!_dragging && (uv - _pressUv).magnitude >= _moveDeadZone) _dragging = true;
                    if (_dragging) _webView.PointerMove(uv);
                }
            }
            else if (_wasPressed) // released this frame (pressed is false here)
            {
                // Snap a tap's release back to the press point, so ray jitter between down and up can't
                // turn a click into a tiny drag/miss. A real drag releases at the live point.
                _webView.PointerUp(_dragging ? uv : _pressUv);
                _dragging = false;
            }
            else
            {
                // Pointing, no button -> mouse hover (drives :hover / link highlight). Throttled to
                // actual movement so a still pointer doesn't spam events.
                if ((uv - _lastHoverUv).sqrMagnitude >= HoverEpsilon * HoverEpsilon)
                {
                    _webView.Hover(uv);
                    _lastHoverUv = uv;
                }
            }

            _wasPressed = pressed;
            _lastUv = uv;
            _haveLastUv = true;
        }

        void ReleaseOutside()
        {
            if (_webView != null && _haveLastUv) _webView.PointerUp(_lastUv);
            _wasPressed = false;
        }

        // Content moved under a stationary pointer, so no mouseover/mouseout will fire and the reported
        // hover kind would go stale. Re-hit-test once movement settles: a fling reports scroll at the
        // capture rate, so each event just pushes the deadline out instead of flooding the page.
        void OnPageScrolled(int scrollY, int maxScrollY) { QueueHoverRefresh(); }

        void OnZoomChanged(float factor) { QueueHoverRefresh(); }

        void OnPageLoaded() { QueueHoverRefresh(); }

        void QueueHoverRefresh()
        {
            _hoverRefreshAt = Time.unscaledTime + HoverRefreshDelay;
        }

        void RefreshHoverIfDue()
        {
            if (_hoverRefreshAt <= 0f || Time.unscaledTime < _hoverRefreshAt) return;
            _hoverRefreshAt = 0f;
            if (_webView == null || _lastHoverUv.x < 0f) return;
            // Hover is only dispatched unpressed, so try again once the gesture ends instead of dropping
            // the refresh — a drag-scroll that stops while the trigger is held must still re-hit-test.
            if (_wasPressed) { QueueHoverRefresh(); return; }
            _webView.Hover(_lastHoverUv); // deliberately unthrottled: bypasses ProcessPoint's UV epsilon
        }

        static class ShaderIds
        {
            public static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
            public static readonly int MainTex = Shader.PropertyToID("_MainTex");
        }
    }
}
