using System;
using System.Collections.Generic;
using UnityEngine;

namespace XRWebview
{
    /// <summary>
    /// World-space Panel: owns a Backend and keeps the Viewport aspect ratio. The Frames are shown, and pointer input is taken, by the
    /// UI Toolkit document in the child <see cref="document"/> (<see cref="PageView"/>, <see cref="PanelChrome"/>). This object is not scaled:
    /// the page is <see cref="PageSize"/> meters, centered on it, and the document is scaled to match.
    /// </summary>
    public sealed class BrowserPanel : MonoBehaviour
    {
        /// <summary>Editor-only seam: when <see cref="endpoint"/> is empty, supplies an endpoint (the Editor assembly launches Chrome here).</summary>
        public static Func<string> EndpointProvider;

        /// <summary>Editor-only seam: set while play mode is ending, so the expected loss of the Remote Browser is not reported as an error.</summary>
        public static bool ShuttingDown;

        [Tooltip("HTTP debug endpoint of the Remote Browser. On a device this is reached through `adb reverse` (Scripts~/start-remote-browser.sh in the package).")]
        [SerializeField] string endpoint = "http://127.0.0.1:9222";
        [Tooltip("In the Editor, launch and use the Editor Chrome instead of the endpoint above. Untick to point the Editor at the start script's Chrome.")]
        [SerializeField] bool useEditorChrome = true;
        [SerializeField] string startUrl = "https://wikipedia.com";
        [SerializeField] int viewportWidth = 1280;
        [SerializeField] int viewportHeight = 720;
        [Tooltip("World height of the Panel in meters; the width follows the Viewport aspect ratio.")]
        [SerializeField] float height = 1f;
        [Tooltip("The child with the UIDocument. Its scale is set so the page is `height` meters tall (the page view is Viewport pixels at 100 pixels per unit).")]
        [SerializeField] Transform document;
        [Tooltip("Unlit material the Reticle copies.")]
        [SerializeField] Material shapeMaterial;

        CdpBackend backend;

        public IBrowserBackend Backend => backend;

        /// <summary>Material for the shapes drawn on the Panel (Reticle).</summary>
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

        /// <summary>The error shown over the page, or null.</summary>
        public string Message { get; private set; }

        /// <summary>The page's size in meters (the Viewport aspect ratio at <c>height</c> meters tall), centered on this object.</summary>
        public Vector2 PageSize => new Vector2(height * viewportWidth / viewportHeight, height);

        /// <summary>Position in this object's local space of a point on the page given in Panel texture coordinates (may lie outside 0..1), <paramref name="z"/> in front of the page.</summary>
        public Vector3 PageToLocal(Vector2 uv, float z = 0f) => new Vector3((uv.x - 0.5f) * PageSize.x, (uv.y - 0.5f) * PageSize.y, z);

        /// <summary>World position of a point on the page given in Panel texture coordinates (may lie outside 0..1).</summary>
        public Vector3 PageToWorld(Vector2 uv) => transform.TransformPoint(PageToLocal(uv));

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
            if (document != null) document.localScale = Vector3.one * (height * 100f / viewportHeight); // Viewport pixels at 100 per unit
            if (GetComponent<PanelPlacement>() == null) gameObject.AddComponent<PanelPlacement>();
            ShowMessage(null);
            string resolved = PanelEndpoint.Resolve(endpoint, EndpointProvider, useEditorChrome);
            if (string.IsNullOrEmpty(resolved))
            {
                Fail("No Remote Browser endpoint configured.");
                return;
            }
            var session = new CdpBackend(resolved, new BackendOptions { ViewportWidth = viewportWidth, ViewportHeight = viewportHeight });
            backend = session;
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
                if (backend == session) Fail("Cannot reach the Remote Browser at " + resolved + ". Is the start-remote-browser.sh script running? (" + e.Message + ")");
            }
        }

        void Fail(string message)
        {
            Debug.LogError("BrowserPanel: " + message, this);
            ShowMessage(message);
        }

        void ShowMessage(string message)
        {
            Message = message;
        }

        void Update() => backend?.Pump();

        void OnDisable()
        {
            backend?.Dispose();
            backend = null;
            Hover = HoverTarget.None;
        }
    }
}
