using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace XRWebview
{
    /// <summary>
    /// Wires the Toolbar, Status Bar, panel message and Overlay elements of the Panel's UXML to the <see cref="BrowserPanel"/>. Pointing at the
    /// Toolbar buttons is XRI's (decision 1 in #30). Only the B button is read here: it goes Back and stays outside UI Toolkit.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class PanelChrome : MonoBehaviour
    {
        [SerializeField] BrowserPanel panel;

        readonly InputAction backAction = new InputAction("Panel Back", InputActionType.Button, "<XRController>{RightHand}/{SecondaryButton}");
        readonly OverlayStats stats = new OverlayStats();
        const double OverlayLogIntervalSeconds = 1.0;

        PanelToolbar toolbar;
        Label statusLabel, backendLabel, messageText, overlayLabel;
        VisualElement messageElement;
        string shownMessage;
        double nextOverlayLogAt;
        CdpBackend statsSource;

        void OnEnable()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            toolbar = new PanelToolbar(root, () => panel.Backend, () => Time.time);
            statusLabel = root.Q<Label>("status");
            backendLabel = root.Q<Label>("backend");
            messageElement = root.Q("message");
            messageText = root.Q<Label>("message-text");
            shownMessage = null;
#if UNITY_EDITOR || DEBUG
            overlayLabel = root.Q<Label>("overlay");
            if (overlayLabel != null)
                overlayLabel.style.display = panel != null && panel.Backend is CdpBackend ? DisplayStyle.Flex : DisplayStyle.None;
#else
            root.Q("overlay").RemoveFromHierarchy();
#endif
            backAction.Enable();
        }

        void OnDisable()
        {
            backAction.Disable();
            toolbar?.Dispose();
            toolbar = null;
            SetStatsSource(null);
            backendLabel = null;
            overlayLabel = null;
        }

        void Update()
        {
            toolbar.Tick();
            if (backAction.WasPressedThisFrame()) toolbar.Press(ToolbarItem.Back);
            StatusBarText.Apply(statusLabel, panel.Backend, panel.PointerOver ? PointerFeedback.StatusLink(panel.Hover) : null);
            StatusBarText.ApplyBackend(backendLabel, panel.Backend);
            if (panel.Message != shownMessage)
            {
                shownMessage = panel.Message;
                if (shownMessage != null) messageText.text = shownMessage;
                messageElement.style.display = shownMessage != null ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (overlayLabel != null)
            {
                var cdp = panel.Backend as CdpBackend;
                SetStatsSource(cdp);
                overlayLabel.style.display = cdp != null ? DisplayStyle.Flex : DisplayStyle.None;
                if (cdp != null) UpdateOverlay(CdpBackend.Now);
            }
        }

        void UpdateOverlay(double nowSeconds)
        {
            string line = stats.Format(nowSeconds);
            overlayLabel.text = line;
            if (nowSeconds < nextOverlayLogAt) return;
            nextOverlayLogAt = nowSeconds + OverlayLogIntervalSeconds;
            Debug.Log("XRWebview overlay: " + line);
        }

        void SetStatsSource(CdpBackend source)
        {
            if (source == statsSource) return;
            if (statsSource != null) UnwireStats(statsSource);
            statsSource = source;
            if (statsSource != null) WireStats(statsSource);
        }

        void WireStats(CdpBackend source)
        {
            source.FrameDecoded += OnFrameDecoded;
            source.PointerToFrameLatency += stats.AddLatency;
            source.MoveToFrameLatency += stats.AddMoveLatency;
            source.FrameAcked += stats.AddAck;
            if (Debug.isDebugBuild && !Application.isEditor) source.Trace += OnTrace;
        }

        void UnwireStats(CdpBackend source)
        {
            source.FrameDecoded -= OnFrameDecoded;
            source.PointerToFrameLatency -= stats.AddLatency;
            source.MoveToFrameLatency -= stats.AddMoveLatency;
            source.FrameAcked -= stats.AddAck;
            source.Trace -= OnTrace;
        }

        // Device development builds only: one log line per Frame and Touch event, for scripts/capture-overlay-log.sh.
        static void OnTrace(string line) => Debug.Log("XRWebview trace " + line);

        void OnFrameDecoded(FrameTiming t) => stats.AddFrame(t.DecodedAtSeconds, t.DecodeMs);
    }
}
