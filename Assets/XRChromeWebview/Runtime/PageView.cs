using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace XRChromeWebview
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

        [SerializeField] BrowserPanel panel;
        [Tooltip("Page pixels per second at full thumbstick deflection.")]
        [SerializeField] float scrollPixelsPerSecond = 1200f;
        [SerializeField] float scrollDeadzone = 0.2f;

        PageTouchRouter router;
        VisualElement pageView;
        Texture shownTexture;
        double epochOffset;
        PanelReticle reticle;
        readonly FeedbackCueTracker cueTracker = new FeedbackCueTracker();

        /// <summary>Only tracked pointers (ray and poke) drive the page. The Simulator's and the Editor's mouse also reach the page view as <c>mouse</c> pointer events and are ignored.</summary>
        public static bool IsTracked(string pointerType) => pointerType == UnityEngine.UIElements.PointerType.tracked;

        /// <summary>Seconds since the Unix epoch at the current Unity frame, for Chrome's touch timestamps.</summary>
        double FrameTimestamp => epochOffset + Time.unscaledTimeAsDouble;

        void OnEnable()
        {
            epochOffset = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds - Time.realtimeSinceStartupAsDouble;
            router = new PageTouchRouter(() => panel.TryGetConnectedBackend(out var b) ? b : null, () => FrameTimestamp, scrollDeadzone, scrollPixelsPerSecond);
            pageView = GetComponent<UIDocument>().rootVisualElement?.Q<VisualElement>(ElementName);
            if (pageView == null)
            {
                Debug.LogError("PageView: the document has no '" + ElementName + "' element.", this);
                return;
            }
            pageView.RegisterCallback<PointerDownEvent>(OnDown);
            pageView.RegisterCallback<PointerMoveEvent>(OnMove);
            pageView.RegisterCallback<PointerUpEvent>(OnUp);
            pageView.RegisterCallback<PointerCancelEvent>(OnCancel);
            pageView.RegisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
            pageView.RegisterCallback<PointerLeaveEvent>(OnLeave);
            pageView.RegisterCallback<WheelEvent>(OnWheel);
            panel.FrameDecoded += OnFrame;
        }

        void OnDisable()
        {
            if (panel != null) panel.FrameDecoded -= OnFrame;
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
            pageView.style.backgroundImage = StyleKeyword.None;
            pageView = null;
            shownTexture = null;
        }

        Vector2 Uv(Vector3 local) => PanelInputMapping.PageUv(local, pageView.contentRect.size);

        void OnDown(PointerDownEvent e)
        {
            if (!IsTracked(e.pointerType)) return;
            if (!router.Down(e.pointerId, Uv(e.localPosition))) return;
            pageView.CapturePointer(e.pointerId); // the release arrives here even though XRI sends it from outside the page
            panel.NotifyPagePressed();
            e.StopPropagation();
        }

        void OnMove(PointerMoveEvent e)
        {
            if (IsTracked(e.pointerType)) router.Move(e.pointerId, Uv(e.localPosition));
        }

        void OnUp(PointerUpEvent e)
        {
            if (!IsTracked(e.pointerType) || !router.Up(e.pointerId, Uv(e.localPosition))) return;
            if (pageView.HasPointerCapture(e.pointerId)) pageView.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }

        void OnCancel(PointerCancelEvent e)
        {
            if (IsTracked(e.pointerType)) router.Cancel(e.pointerId);
        }

        // Capture lost without a release (element removed or disabled): end the Touch instead of leaving Chrome with a stuck press.
        void OnCaptureOut(PointerCaptureOutEvent e) => router.Cancel(e.pointerId);

        void OnLeave(PointerLeaveEvent e)
        {
            if (IsTracked(e.pointerType)) router.Leave(e.pointerId);
        }

        // Stopped here so the surrounding ScrollView (there only to make the rig enable the thumbstick scroll) does not handle it too.
        void OnWheel(WheelEvent e)
        {
            router.Wheel(e.delta, Time.deltaTime);
            e.StopPropagation();
        }

        // The 2x2 placeholder texture lands in UI Toolkit's dynamic atlas, where later Frames do not show: assign the texture after the first Frame.
        void OnFrame()
        {
            var texture = panel.Backend?.Texture;
            if (pageView == null || texture == null) return;
            if (shownTexture != texture)
            {
                pageView.style.backgroundImage = new StyleBackground(Background.FromTexture2D(texture));
                shownTexture = texture;
            }
            pageView.MarkDirtyRepaint();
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
            if (reticle == null) reticle = PanelReticle.GetOrCreate(panel.transform, panel.ShapeMaterial);
            reticle.Show(this, uv, PointerFeedback.Reticle(state, panel.Hover));
            if (cues.Haptic != HapticCue.None || cues.Sound != SoundCue.None)
                FeedbackOutput.Instance.Play(cues, panel.transform.TransformPoint(new Vector3(uv.x - 0.5f, uv.y - 0.5f, 0f)));
        }
    }
}
