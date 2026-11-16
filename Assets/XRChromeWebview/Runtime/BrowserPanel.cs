using System;
using System.Collections.Generic;
using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>
    /// World-space Panel: owns a Backend and keeps the Viewport aspect ratio. The Frames are shown, and pointer input is taken, by the
    /// UI Toolkit document in the child <see cref="document"/> (<see cref="PageView"/>). This object stays scaled to (aspect, 1, 1)
    /// for the Toolbar, Status Bar, Overlay, message and Reticle children (positions in Panel units), until #33 moves them into the document.
    /// </summary>
    public sealed class BrowserPanel : MonoBehaviour
    {
        /// <summary>Editor-only seam: when <see cref="endpoint"/> is empty, supplies an endpoint (the Editor assembly launches Chrome here).</summary>
        public static Func<string> EndpointProvider;

        /// <summary>Editor-only seam: set while play mode is ending, so the expected loss of the Remote Browser is not reported as an error.</summary>
        public static bool ShuttingDown;

        [Tooltip("HTTP debug endpoint of the Remote Browser. On a device this is reached through `adb reverse` (scripts/start-remote-browser.sh).")]
        [SerializeField] string endpoint = "http://127.0.0.1:9222";
        [Tooltip("In the Editor, launch and use the Editor Chrome instead of the endpoint above. Untick to point the Editor at the start script's Chrome.")]
        [SerializeField] bool useEditorChrome = true;
        [SerializeField] string startUrl = "https://wikipedia.com";
        [SerializeField] int viewportWidth = 1280;
        [SerializeField] int viewportHeight = 720;
        [Tooltip("World height of the Panel in meters; the width follows the Viewport aspect ratio.")]
        [SerializeField] float height = 1f;
        [Tooltip("The child with the UIDocument. Its scale is set so the page is `height` meters tall (the document is Viewport pixels at 100 pixels per unit).")]
        [SerializeField] Transform document;
        [Tooltip("Unlit material the Toolbar, Reticle and message backdrop copy.")]
        [SerializeField] Material shapeMaterial;

        CdpBackend backend;
        PanelMessage panelMessage;

        public IBrowserBackend Backend => backend;

        /// <summary>Material for the shapes drawn on the Panel (Toolbar buttons, Reticle, message backdrop).</summary>
        public Material ShapeMaterial => shapeMaterial;

        /// <summary>Raised after each Frame is decoded into the Backend's texture.</summary>
        public event Action FrameDecoded;

        /// <summary>What the page reports under the Pointer.</summary>
        public HoverTarget Hover { get; private set; }

        /// <summary>The page reports a text field gaining (true) or losing (false) focus. Survives Backend recreation.</summary>
        public event Action<bool> EditableFocusChanged;

        /// <summary>The user pressed on the page (not the Toolbar); raised by the <see cref="PageView"/>.</summary>
        public event Action PagePressed;

        public void NotifyPagePressed() => PagePressed?.Invoke();

        /// <summary>Set by the pointing input each frame: is the Pointer on the Panel, and what is it doing.</summary>
        public bool PointerOver { get; set; }
        public PointerState PointerState { get; set; }

        /// <summary>The address of the link under the Pointer, or null.</summary>
        public string HoverLink => PointerOver ? PointerFeedback.StatusLink(Hover) : null;

        /// <summary>Page size in pixels; one Panel texture coordinate unit spans this many pixels.</summary>
        public Vector2 ViewportSize => new Vector2(viewportWidth, viewportHeight);

        /// <summary>The Backend if it exists and is connected.</summary>
        public bool TryGetConnectedBackend(out IBrowserBackend connected)
        {
            connected = backend is { IsConnected: true } ? backend : null;
            return connected != null;
        }

        async void OnEnable()
        {
            transform.localScale = new Vector3(height * viewportWidth / viewportHeight, height, 1f);
            if (document != null)
            {
                // The document is Viewport pixels at 100 per unit; scale it to `height` meters, undoing this object's stretch.
                float s = height * 100f / viewportHeight;
                document.localScale = new Vector3(s / transform.localScale.x, s, s);
            }
            if (GetComponent<PanelPlacement>() == null) gameObject.AddComponent<PanelPlacement>();
            if (GetComponent<PanelToolbar>() == null) PanelToolbar.Create(this);
            ShowMessage(null);
            string resolved = PanelEndpoint.Resolve(endpoint, EndpointProvider, useEditorChrome);
            if (string.IsNullOrEmpty(resolved))
            {
                Fail("No Remote Browser endpoint configured.");
                return;
            }
            var session = new CdpBackend(resolved, new BackendOptions { ViewportWidth = viewportWidth, ViewportHeight = viewportHeight });
            backend = session;
#if UNITY_EDITOR || DEBUG
            overlay = PanelOverlay.Attach(this, session);
#endif
            statusBar = StatusBar.Attach(this, session);
            session.HoverTargetChanged += h => Hover = h;
            session.EditableFocusChanged += focused => EditableFocusChanged?.Invoke(focused);
            // A lost connection is shown by the Status Bar while the Backend reconnects; only other failures cover the page.
            session.Error += msg => { if (!ShuttingDown && session.State == ConnectionState.Connected) Fail(msg); };
            session.FrameDecoded += _ => FrameDecoded?.Invoke();
            try
            {
                await session.ConnectAsync();
                if (backend != session) return; // disabled while connecting
                session.Navigate(startUrl);
            }
            catch (Exception e)
            {
                if (backend == session) Fail("Cannot reach the Remote Browser at " + resolved + ". Is scripts/start-remote-browser.sh running? (" + e.Message + ")");
            }
        }

        void Fail(string message)
        {
            Debug.LogError("BrowserPanel: " + message, this);
            ShowMessage(message);
        }

        void ShowMessage(string message)
        {
            if (message == null)
            {
                if (panelMessage != null) panelMessage.Hide();
                return;
            }
            if (panelMessage == null) panelMessage = PanelMessage.Create(transform, shapeMaterial);
            panelMessage.Show(message);
        }

        void Update() => backend?.Pump();

#if UNITY_EDITOR || DEBUG
        PanelOverlay overlay;
#endif

        StatusBar statusBar;

        void OnDisable()
        {
            if (statusBar != null) Destroy(statusBar.gameObject);
            statusBar = null;
#if UNITY_EDITOR || DEBUG
            if (overlay != null) Destroy(overlay.gameObject);
            overlay = null;
#endif
            backend?.Dispose();
            backend = null;
            Hover = HoverTarget.None;
        }
    }
}
