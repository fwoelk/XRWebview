using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace XRWebview
{
    /// <summary>
    /// World-space Panel: owns a Backend and follows the requested Viewport at a fixed 720 pixels per meter (ADR 0004). The Frames are shown, and pointer input is taken, by the
    /// UI Toolkit document in the child <see cref="document"/> (<see cref="PageView"/>, <see cref="PanelChrome"/>). This object is not scaled:
    /// the page is <see cref="PageSize"/> meters, centered on it, and the document is laid out to match.
    /// </summary>
    public sealed class BrowserPanel : MonoBehaviour
    {
        /// <summary>Editor-only seam: when <see cref="endpoint"/> is empty, supplies an endpoint (the Editor assembly launches Chrome here).</summary>
        internal static Func<string> EndpointProvider;

        /// <summary>Editor-only seam: set while play mode is ending, so the expected loss of the Remote Browser is not reported as an error.</summary>
        internal static bool ShuttingDown;

        [Tooltip("HTTP debug endpoint of the Remote Browser. On a device this is reached through `adb reverse` (Scripts~/start-remote-browser.sh in the package).")]
        [SerializeField] string endpoint = "http://127.0.0.1:9222";
        [Tooltip("In the Editor, launch and use the Editor Chrome instead of the endpoint above. Untick to point the Editor at the start script's Chrome.")]
        [SerializeField] bool useEditorChrome = true;
        [SerializeField] string startUrl = "https://wikipedia.com";
        [Tooltip("The requested Viewport in page pixels; changing it while running re-lays out the page. The Panel is Viewport / 720 meters.")]
        [SerializeField] int viewportWidth = 1280;
        [SerializeField] int viewportHeight = 720;
        [Tooltip("Smallest Viewport the Panel accepts. A bigger Viewport costs more JPEG decode time on the Quest (about 10 ms at 1280x720).")]
        [SerializeField] Vector2Int minViewport = new Vector2Int(640, 360);
        [SerializeField] Vector2Int maxViewport = new Vector2Int(1920, 1080);
        [Tooltip("The child with the UIDocument. It is scaled to 720 pixels per meter (the document is laid out at 100 pixels per unit) and sized to the Viewport plus the Toolbar and Status Bar.")]
        [SerializeField] Transform document;
        [Tooltip("Unlit material the Reticle copies.")]
        [SerializeField] Material shapeMaterial;

        CdpBackend backend;

        internal IBrowserBackend Backend => backend;

        /// <summary>Material for the shapes drawn on the Panel (Reticle).</summary>
        internal Material ShapeMaterial => shapeMaterial;

        /// <summary>Raised after each Frame is decoded into the Backend's texture.</summary>
        internal event Action FrameDecoded;

        /// <summary>What the page reports under the Pointer.</summary>
        internal HoverTarget Hover { get; private set; }

        /// <summary>The page reports a text field gaining (true) or losing (false) focus. Survives Backend recreation.</summary>
        internal event Action<bool> EditableFocusChanged;

        /// <summary>The user pressed on the page (not the Toolbar); raised by the <see cref="PageView"/>.</summary>
        internal event Action PagePressed;

        internal void NotifyPagePressed() => PagePressed?.Invoke();

        /// <summary>Set by the pointing input each frame: is the Pointer on the Panel, and what is it doing.</summary>
        internal bool PointerOver { get; set; }
        internal PointerState PointerState { get; set; }

        /// <summary>The error shown over the page, or null.</summary>
        internal string Message { get; private set; }

        /// <summary>The page's size in meters (the Viewport at 720 pixels per meter), centered on this object.</summary>
        internal Vector2 PageSize => PanelGeometry.SizeMeters(new Vector2Int(viewportWidth, viewportHeight));

        /// <summary>Position in this object's local space of a point on the page given in Panel texture coordinates (may lie outside 0..1), <paramref name="z"/> in front of the page.</summary>
        internal Vector3 PageToLocal(Vector2 uv, float z = 0f) => new Vector3((uv.x - 0.5f) * PageSize.x, (uv.y - 0.5f) * PageSize.y, z);

        /// <summary>World position of a point on the page given in Panel texture coordinates (may lie outside 0..1).</summary>
        internal Vector3 PageToWorld(Vector2 uv) => transform.TransformPoint(PageToLocal(uv));

        /// <summary>Page size in pixels; one Panel texture coordinate unit spans this many pixels.</summary>
        internal Vector2 ViewportSize => new Vector2(viewportWidth, viewportHeight);

        /// <summary>The Backend if it exists and is connected.</summary>
        internal bool TryGetConnectedBackend(out IBrowserBackend connected)
        {
            connected = backend is { IsConnected: true } ? backend : null;
            return connected != null;
        }

        const float BarHeightPixels = 56f; // Toolbar and Status Bar (BrowserPanel.uss)
        const float UnitsPerPixel = 0.01f; // the document is laid out at 100 pixels per unit
        Vector2Int appliedViewport;
        bool layoutDirty;

        /// <summary>The Viewport in page pixels currently requested.</summary>
        internal Vector2Int Viewport => new Vector2Int(viewportWidth, viewportHeight);

        /// <summary>
        /// Switches to another Viewport (clamped to the allowed range) while running: Chrome re-lays out the page, the screencast restarts
        /// and the Panel grows or shrinks at 720 pixels per meter with its top-left corner staying in place.
        /// </summary>
        internal void SetViewport(int width, int height)
        {
            var clamped = new Vector2Int(Mathf.Clamp(width, minViewport.x, maxViewport.x), Mathf.Clamp(height, minViewport.y, maxViewport.y));
            viewportWidth = clamped.x;
            viewportHeight = clamped.y;
            ApplyViewport();
        }

        /// <summary>
        /// Sets the Panel's height in meters; the Viewport follows at 720 pixels per meter (ADR 0004), within the Viewport limits. The width follows the
        /// Viewport's current aspect ratio, so the Panel keeps its shape.
        /// </summary>
        public void SetSize(float heightMeters)
        {
            float aspect = (float)viewportWidth / viewportHeight;
            SetViewportMeters(new Vector2(heightMeters * aspect, heightMeters));
        }

        void SetViewportMeters(Vector2 sizeMeters)
        {
            var v = PanelGeometry.ViewportFor(sizeMeters, minViewport, maxViewport);
            SetViewport(v.x, v.y);
        }

        /// <summary>
        /// Opens <paramref name="url"/>. Before the Remote Browser is connected it becomes the page to load on connecting (instead of the start URL);
        /// while the connection is lost the call is ignored (the Backend reopens the last page when it reconnects).
        /// </summary>
        public void Navigate(string url)
        {
            if (TryGetConnectedBackend(out var connected)) connected.Navigate(url);
            else if (backend == null || backend.State == ConnectionState.Connecting) startUrl = url;
        }

        /// <summary>The page's title changed.</summary>
        public event Action<string> TitleChanged;

        /// <summary>The page's address changed (a navigation, or a redirect).</summary>
        public event Action<string> UrlChanged;

        /// <summary>The connection to the Remote Browser changed: Connected, or Lost until the automatic reconnect succeeds.</summary>
        public event Action<ConnectionState> StateChanged;

        void ApplyViewport()
        {
            var requested = Viewport;
            if (requested == appliedViewport) return;
            Vector2 oldSize = PanelGeometry.SizeMeters(appliedViewport);
            Vector2 newSize = PanelGeometry.SizeMeters(requested);
            if (appliedViewport != Vector2Int.zero)
                transform.position = PanelGeometry.AnchoredPosition(transform.position, transform.rotation, oldSize, newSize);
            appliedViewport = requested;
            backend?.SetViewport(requested.x, requested.y);
            layoutDirty = true;
        }

        // Inspector edits while running.
        void OnValidate()
        {
            if (Application.isPlaying && isActiveAndEnabled) SetViewport(viewportWidth, viewportHeight);
        }

        // Sizes the document, its collider and the page-sized elements for the Viewport. Waits for the document's root to exist.
        void ApplyLayout()
        {
            if (document == null) return;
            var ui = document.GetComponent<UIDocument>();
            var root = ui != null ? ui.rootVisualElement : null;
            if (root == null) return;
            layoutDirty = false;
            float w = appliedViewport.x, h = appliedViewport.y;
            document.localScale = Vector3.one * (100f / PanelGeometry.PixelsPerMeter);
            ui.worldSpaceSize = new Vector2(w, h + 2f * BarHeightPixels);
            if (document.TryGetComponent<BoxCollider>(out var box))
                box.size = new Vector3(w * UnitsPerPixel, (h + 2f * BarHeightPixels) * UnitsPerPixel, box.size.z);
            void Size(string name, bool withHeight)
            {
                var e = root.Q(name);
                if (e == null) return;
                e.style.width = w;
                if (withHeight) e.style.height = h;
            }
            Size("page-scroll", true);
            Size("page-view", true);
            Size("message", true);
            Size("overlay", false);
        }

        async void OnEnable()
        {
            appliedViewport = Vector2Int.zero; // the first apply lays out without moving the Panel
            ApplyViewport();
            if (GetComponent<PanelPlacement>() == null) gameObject.AddComponent<PanelPlacement>();
            ShowMessage(null);
            string resolved = PanelEndpoint.Resolve(endpoint, EndpointProvider, useEditorChrome);
            if (string.IsNullOrEmpty(resolved))
            {
                Fail("No Remote Browser endpoint configured.");
                return;
            }
            await ConnectAsync(resolved);
        }

        // Creates the Backend for the endpoint and connects it; the page to load is the start URL or what Navigate asked for meanwhile.
        internal async Task ConnectAsync(string resolved)
        {
            var session = new CdpBackend(resolved, new BackendOptions { ViewportWidth = viewportWidth, ViewportHeight = viewportHeight });
            backend = session;
            session.HoverTargetChanged += h => Hover = h;
            session.EditableFocusChanged += focused => EditableFocusChanged?.Invoke(focused);
            // A lost connection is shown by the Status Bar while the Backend reconnects; only other failures cover the page.
            session.Error += msg => { if (!ShuttingDown && session.State == ConnectionState.Connected) Fail(msg); };
            session.FrameDecoded += _ => FrameDecoded?.Invoke();
            session.TitleChanged += t => TitleChanged?.Invoke(t);
            session.UrlChanged += u => UrlChanged?.Invoke(u);
            session.StateChanged += st => StateChanged?.Invoke(st);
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

        void Update()
        {
            if (layoutDirty) ApplyLayout();
            Pump();
        }

        internal void Pump() => backend?.Pump();

        void OnDisable() => Disconnect();

        internal void Disconnect()
        {
            backend?.Dispose();
            backend = null;
            Hover = HoverTarget.None;
        }
    }
}
