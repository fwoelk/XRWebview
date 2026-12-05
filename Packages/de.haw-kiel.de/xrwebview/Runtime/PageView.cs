using System.Collections.Generic;
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace XRWebview
{
    /// <summary>
    /// The page view of the Panel's UI Toolkit document: the <c>page-view</c> element (Viewport size in document pixels) shows the Backend's
    /// texture, and the tracked pointers XRI sends to it (Controller ray and poke) are handed to a <see cref="PageTouchRouter"/>.
    /// XRI is the only input owner (decision 1 in #30): this component reads no controller buttons. It also draws the Reticle and
    /// plays the feedback cues for the pointer the router follows.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class PageView : MonoBehaviour
    {
        public const string ElementName = "page-view";
        internal const string ImageElementName = "page-image";

        [SerializeField] BrowserPanel panel;
        [Tooltip("Page pixels per second at full thumbstick deflection.")]
        [SerializeField] float scrollPixelsPerSecond = 1200f;
        [SerializeField] float scrollDeadzone = 0.2f;

        PageTouchRouter router;
        VisualElement pageView;
        VisualElement pageImage;
        Texture shownTexture;
        float shownScaleY;
        PanelReticle reticle;
        PageInteractable interactable;
        readonly List<PointingHand> pointing = new List<PointingHand>();
        readonly FeedbackCueTracker cueTracker = new FeedbackCueTracker();

        void OnEnable()
        {
            router = new PageTouchRouter(() => panel.TryGetConnectedBackend(out var b) ? b : null, scrollDeadzone, scrollPixelsPerSecond);
            pageView = GetComponent<UIDocument>().rootVisualElement?.Q<VisualElement>(ElementName);
            if (pageView == null)
            {
                Debug.LogError("PageView: the document has no '" + ElementName + "' element.", this);
                return;
            }
            pageImage = pageView.Q<VisualElement>(ImageElementName) ?? pageView;
            pageView.RegisterCallback<PointerDownEvent>(OnDown);
            pageView.RegisterCallback<PointerMoveEvent>(OnMove);
            pageView.RegisterCallback<PointerUpEvent>(OnUp);
            pageView.RegisterCallback<PointerCancelEvent>(OnCancel);
            pageView.RegisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
            pageView.RegisterCallback<PointerLeaveEvent>(OnLeave);
            pageView.RegisterCallback<WheelEvent>(OnWheel);
            panel.FrameDecoded += OnFrame;
            panel.BackendChanged += OnBackendChanged;
        }

        void OnDisable()
        {
            if (panel != null)
            {
                panel.FrameDecoded -= OnFrame;
                panel.BackendChanged -= OnBackendChanged;
            }
            if (reticle != null) reticle.Hide(this);
            if (panel != null) { panel.PointerOver = false; panel.PointerState = PointerState.Idle; }
            if (pageView == null) return;
            pageView.UnregisterCallback<PointerDownEvent>(OnDown);
            pageView.UnregisterCallback<PointerMoveEvent>(OnMove);
            pageView.UnregisterCallback<PointerUpEvent>(OnUp);
            pageView.UnregisterCallback<PointerCancelEvent>(OnCancel);
            pageView.UnregisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
            pageView.UnregisterCallback<PointerLeaveEvent>(OnLeave);
            pageView.UnregisterCallback<WheelEvent>(OnWheel);
            if (pageImage != null)
            {
                pageImage.style.backgroundImage = StyleKeyword.None;
                pageImage.style.scale = StyleKeyword.Null;
            }
            pageImage = null;
            pageView = null;
            shownTexture = null;
            shownScaleY = 0f;
        }

        Vector2 Uv(Vector3 local) => PanelInputMapping.PageUv(local, pageView.contentRect.size);

        void OnDown(PointerDownEvent e)
        {
            if (!PanelInputMapping.IsTracked(e.pointerType)) return;
            if (!router.Down(e.pointerId, Uv(e.localPosition))) return;
            pageView.CapturePointer(e.pointerId); // the release arrives here even though XRI sends it from outside the page
            panel.NotifyPagePressed();
            e.StopPropagation();
        }

        void OnMove(PointerMoveEvent e)
        {
            if (PanelInputMapping.IsTracked(e.pointerType)) router.Move(e.pointerId, Uv(e.localPosition));
        }

        void OnUp(PointerUpEvent e)
        {
            if (!PanelInputMapping.IsTracked(e.pointerType) || !router.Up(e.pointerId, Uv(e.localPosition))) return;
            if (pageView.HasPointerCapture(e.pointerId)) pageView.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }

        void OnCancel(PointerCancelEvent e)
        {
            if (PanelInputMapping.IsTracked(e.pointerType)) router.Cancel(e.pointerId);
        }

        // Capture lost without a release (element removed or disabled): end the Touch instead of leaving Chrome with a stuck press.
        void OnCaptureOut(PointerCaptureOutEvent e) => router.Cancel(e.pointerId);

        void OnLeave(PointerLeaveEvent e)
        {
            if (PanelInputMapping.IsTracked(e.pointerType)) router.Leave(e.pointerId);
        }

        // Stopped here so the surrounding ScrollView (there only to make the rig enable the thumbstick scroll) does not handle it too.
        void OnWheel(WheelEvent e)
        {
            router.Wheel(e.delta, Time.deltaTime);
            e.StopPropagation();
        }

        void OnBackendChanged()
        {
            if (pageImage == null) return;
            shownTexture = null;
            pageImage.style.backgroundImage = StyleKeyword.None;
            var backend = panel != null ? panel.Backend : null;
            ApplyOrientation(backend is { IsTextureTopDown: true });
        }

        // The 2x2 placeholder texture lands in UI Toolkit's dynamic atlas, where later Frames do not show: assign the texture after the first Frame.
        void OnFrame()
        {
            var backend = panel.Backend;
            if (backend == null) return;
            ApplyFrame(backend.Texture, backend.IsTextureTopDown);
        }

        // Top-down textures (Android WebView buffers) flip vertically on the non-interactive page-image child so page-view's pointer coordinates stay unflipped (ADR 0005).
        internal void ApplyFrame(Texture2D texture, bool topDown)
        {
            if (pageImage == null || texture == null) return;
            if (shownTexture != texture)
            {
                pageImage.style.backgroundImage = new StyleBackground(Background.FromTexture2D(texture));
                shownTexture = texture;
            }
            ApplyOrientation(topDown);
        }

        void ApplyOrientation(bool topDown)
        {
            float scaleY = topDown ? -1f : 1f;
            if (shownScaleY != scaleY)
            {
                pageImage.style.scale = new Scale(new Vector2(1f, scaleY));
                shownScaleY = scaleY;
            }
            pageImage.MarkDirtyRepaint();
        }

        void Update()
        {
            if (panel == null || router == null) return;
            bool has = router.TryGetPointer(out var uv);
            var state = router.Touching ? PointerState.Touching : PointerState.Idle;
            panel.PointerOver = has;
            panel.PointerState = state;

            var cues = cueTracker.Step(has, state, panel.Hover);
            if (!has)
            {
                if (reticle != null) reticle.Hide(this);
                return;
            }
            if (panel.ShowReticle)
            {
                if (reticle == null) reticle = PanelReticle.GetOrCreate(panel, panel.ShapeMaterial);
                reticle.Show(this, uv, PointerFeedback.Reticle(state, panel.Hover), panel.ReticleStyle);
            }
            else if (reticle != null) reticle.Hide(this);
            if (cues.Haptic != HapticCue.None || cues.Sound != SoundCue.None)
            {
                var world = panel.PageToWorld(uv);
                if (interactable == null) interactable = panel.GetComponentInChildren<PageInteractable>(true);
                pointing.Clear();
                if (interactable != null) interactable.GetPointing(pointing);
                FeedbackOutput.Instance.Play(cues, world, HapticHandRule.Choose(pointing, world));
            }
        }
    }
}
