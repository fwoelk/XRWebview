using System;
using System.Collections.Generic;
using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>World-space Panel: owns a Backend, shows its Frames on this object's renderer and keeps the Viewport aspect ratio.</summary>
    [RequireComponent(typeof(Renderer))]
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

        CdpBackend backend;
        PanelMessage panelMessage;

        public IBrowserBackend Backend => backend;

        /// <summary>What the page reports under the Pointer.</summary>
        public HoverTarget Hover { get; private set; }

        /// <summary>The page reports a text field gaining (true) or losing (false) focus. Survives Backend recreation.</summary>
        public event Action<bool> EditableFocusChanged;

        /// <summary>The user pressed on the page (not the Toolbar); raised by the pointing inputs.</summary>
        public event Action PagePressed;

        public void NotifyPagePressed() => PagePressed?.Invoke();

        readonly List<IPanelPointerSource> pointerSources = new List<IPanelPointerSource>();

        /// <summary>The pointing devices that currently point at this Panel, in registration order; the Toolbar reads them.</summary>
        public IReadOnlyList<IPanelPointerSource> PointerSources => pointerSources;

        public void AddPointerSource(IPanelPointerSource source) { if (!pointerSources.Contains(source)) pointerSources.Add(source); }

        public void RemovePointerSource(IPanelPointerSource source) => pointerSources.Remove(source);

        /// <summary>Set by the pointing input each frame: is the Pointer on the Panel, and what is it doing.</summary>
        public bool PointerOver { get; set; }
        public PointerState PointerState { get; set; }

        /// <summary>The address of the link under the Pointer, or null.</summary>
        public string HoverLink => PointerOver ? PointerFeedback.StatusLink(PointerState, Hover) : null;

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
            GetComponent<Renderer>().material.mainTexture = session.Texture;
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
            if (panelMessage == null) panelMessage = PanelMessage.Create(transform, GetComponent<Renderer>().sharedMaterial);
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
