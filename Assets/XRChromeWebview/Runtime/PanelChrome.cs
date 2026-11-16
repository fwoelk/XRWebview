using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace XRChromeWebview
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
        PanelToolbar toolbar;
        StatusBar statusBar;
        PanelMessage message;
        PanelOverlay overlay;
        string shownMessage;
        CdpBackend statsSource;

        void OnEnable()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            toolbar = new PanelToolbar(root, () => panel.Backend, () => Time.time);
            statusBar = new StatusBar(root);
            message = new PanelMessage(root);
            shownMessage = null;
#if UNITY_EDITOR || DEBUG
            overlay = new PanelOverlay(root, stats);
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
            overlay = null;
        }

        void Update()
        {
            toolbar.Tick();
            if (backAction.WasPressedThisFrame()) toolbar.Press(ToolbarItem.Back);
            statusBar.Update(panel.Backend, panel.PointerOver ? PointerFeedback.StatusLink(panel.Hover) : null);
            if (panel.Message != shownMessage)
            {
                shownMessage = panel.Message;
                if (shownMessage == null) message.Hide(); else message.Show(shownMessage);
            }
            if (overlay != null)
            {
                SetStatsSource(panel.Backend as CdpBackend);
                overlay.Update(CdpBackend.Now);
            }
        }

        void SetStatsSource(CdpBackend source)
        {
            if (source == statsSource) return;
            if (statsSource != null) { statsSource.FrameDecoded -= OnFrameDecoded; statsSource.PointerToFrameLatency -= stats.AddLatency; }
            statsSource = source;
            if (statsSource != null) { statsSource.FrameDecoded += OnFrameDecoded; statsSource.PointerToFrameLatency += stats.AddLatency; }
        }

        void OnFrameDecoded(FrameTiming t) => stats.AddFrame(t.DecodedAtSeconds, t.DecodeMs);
    }
}
