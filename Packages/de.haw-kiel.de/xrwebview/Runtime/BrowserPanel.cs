using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace XRWebview
{
    /// <summary>
    /// World-space Panel: owns a Backend and follows the requested Viewport at a fixed 1280 pixels per meter (ADR 0004). The Frames are shown, and pointer input is taken, by the
    /// UI Toolkit document in the child <see cref="document"/> (<see cref="PageView"/>, <see cref="PanelChrome"/>). This object is not scaled:
    /// the page is <see cref="PageSize"/> meters, centered on it, and the document is laid out to match.
    /// </summary>
    public sealed class BrowserPanel : MonoBehaviour
    {
        /// <summary>Editor-only seam: when <see cref="endpoint"/> is empty, supplies an endpoint (the Editor assembly launches Chrome here).</summary>
        internal static Func<string> EndpointProvider;

        /// <summary>Editor-only seam: set while play mode is ending, so the expected loss of the Remote Browser is not reported as an error.</summary>
        internal static bool ShuttingDown;

        /// <summary>Test seam: overrides whether the Panel considers itself on a headset (where <see cref="RemoteBrowser"/> false selects the Headset Browser).</summary>
        internal static bool? HeadsetPlatformOverride;

        /// <summary>Test seam: supplies a custom <see cref="IHeadsetWebView"/> for <see cref="OpenWebViewBackend"/>.</summary>
        internal static Func<Transform, IHeadsetWebView> HeadsetWebViewFactory;

        [Tooltip("On the headset, unticked uses the Headset Browser (Android WebView) and ticked uses the Remote Browser (CDP). In the Editor, Play Mode always uses the Remote Browser.")]
        [SerializeField] bool remoteBrowser;
        [Tooltip("HTTP debug endpoint of the Remote Browser. On a device this is reached through `adb reverse` (Scripts~/start-remote-browser.sh in the package).")]
        [SerializeField] string endpoint = "http://127.0.0.1:9222";
        [Tooltip("In the Editor, launch and use the Editor Chrome instead of the endpoint above. Untick to point the Editor at the start script's Chrome.")]
        [SerializeField] bool useEditorChrome = true;
        [SerializeField] string startUrl = "https://wikipedia.com";
        [Tooltip("The requested Viewport in page pixels; changing it while running re-lays out the page. The Panel is Viewport / 1280 meters.")]
        [SerializeField] int viewportWidth = 1280;
        [SerializeField] int viewportHeight = 720;
        [Tooltip("Smallest Viewport the Panel accepts. A bigger Viewport costs more JPEG decode time on the Quest (about 10 ms at 1280x720).")]
        [SerializeField] Vector2Int minViewport = new Vector2Int(640, 360);
        [SerializeField] Vector2Int maxViewport = new Vector2Int(1920, 1080);
        [Tooltip("The child with the UIDocument. It is scaled to 1280 pixels per meter (the document is laid out at 100 pixels per unit) and sized to the Viewport plus the Toolbar and Status Bar, whichever are shown.")]
        [SerializeField] Transform document;
        [Tooltip("Show the Toolbar above the page. Untick when the Host app draws its own header; read once when the Panel starts.")]
        [SerializeField] bool showToolbar = true;
        [Tooltip("Show the Status Bar below the page. Untick to leave the connection state to StateChanged; read once when the Panel starts.")]
        [SerializeField] bool showStatusBar = true;
        [Tooltip("The Host app places and moves the Panel: no PanelPlacement is added, and resizing keeps the Panel's transform where it is.")]
        [SerializeField] bool hostOwnsPose;
        [Tooltip("Draw the Reticle (the shape at the Pointer). Untick when the Host app draws its own from Hover; the haptics and sounds stay.")]
        [SerializeField] bool showReticle = true;
        [Tooltip("Colors, size, distance from the page and transition time of the Reticle.")]
        [SerializeField] ReticleStyle reticleStyle = new ReticleStyle();
        [Tooltip("Unlit material the Reticle copies.")]
        [SerializeField] Material shapeMaterial;

        IBrowserBackend backend;
        bool started;
        bool activeIsRemote;
        bool appliedRemoteBrowser;
        string currentUrl;

        internal IBrowserBackend Backend => backend;
        internal Task PendingStart { get; private set; }

        /// <summary>Raised when <see cref="Backend"/> is replaced or disconnected.</summary>
        internal event Action BackendChanged;

        static bool DefaultIsHeadset
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        internal bool UseRemoteBrowser => remoteBrowser || !(HeadsetPlatformOverride ?? DefaultIsHeadset);

        /// <summary>
        /// On the headset, <c>false</c> (default) runs the Headset Browser and <c>true</c> runs the Remote Browser (CDP).
        /// In the Unity Editor, Play Mode always runs the Remote Browser regardless of this flag.
        /// Toggling while running switches the Backend, keeping the current Viewport and page address.
        /// </summary>
        public bool RemoteBrowser
        {
            get => remoteBrowser;
            set
            {
                if (remoteBrowser == value) return;
                remoteBrowser = value;
                if (started) SwitchBackend();
            }
        }

        /// <summary>Material for the shapes drawn on the Panel (Reticle).</summary>
        internal Material ShapeMaterial => shapeMaterial;

        /// <summary>Raised after each Frame is decoded into the Backend's texture.</summary>
        internal event Action FrameDecoded;

        /// <summary>What the page reports under the Pointer: its kind and, over a link, the address. <see cref="HoverTarget.None"/> while the Pointer is off the page or no Backend is connected.</summary>
        public HoverTarget Hover { get; private set; }

        /// <summary>Draw the Reticle. Off hides the shape only; haptics and sounds keep playing. Can be changed while running.</summary>
        public bool ShowReticle { get => showReticle; set => showReticle = value; }

        /// <summary>How the Reticle is drawn. Can be changed while running; takes effect on the next frame. Null resets to the defaults.</summary>
        public ReticleStyle ReticleStyle { get => reticleStyle; set => reticleStyle = value ?? new ReticleStyle(); }

        /// <summary>Raised on the main thread when <see cref="Hover"/> changes, also with <see cref="HoverTarget.None"/> when the Pointer leaves the page, the Backend is switched or the connection is lost. Not raised for a repeated report.</summary>
        public event Action<HoverTarget> HoverChanged;

        void SetHover(HoverTarget hover)
        {
            if (hover.Kind == Hover.Kind && hover.Link == Hover.Link) return;
            Hover = hover;
            HoverChanged?.Invoke(hover);
        }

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

        /// <summary>The page's size in meters (the Viewport at 1280 pixels per meter), centered on this object.</summary>
        internal Vector2 PageSize => PanelGeometry.SizeMeters(Viewport);

        /// <summary>Position in this object's local space of a point on the page given in Panel texture coordinates (may lie outside 0..1), <paramref name="z"/> in front of the page.</summary>
        internal Vector3 PageToLocal(Vector2 uv, float z = 0f) => new Vector3((uv.x - 0.5f) * PageSize.x, (uv.y - 0.5f) * PageSize.y, z);

        /// <summary>World position of a point on the page given in Panel texture coordinates (may lie outside 0..1).</summary>
        internal Vector3 PageToWorld(Vector2 uv) => transform.TransformPoint(PageToLocal(uv));

        /// <summary>The Backend if it exists and is connected.</summary>
        internal bool TryGetConnectedBackend(out IBrowserBackend connected)
        {
            connected = backend is { IsConnected: true } ? backend : null;
            return connected != null;
        }

        const int ScrollStateTimeoutMs = 2000;
        const float BarHeightPixels = 56f; // Toolbar and Status Bar (BrowserPanel.uss)
        const float UnitsPerPixel = 0.01f; // the document is laid out at 100 pixels per unit
        Vector2Int appliedViewport;
        bool layoutDirty;

        /// <summary>The Viewport in page pixels currently requested.</summary>
        internal Vector2Int Viewport => new Vector2Int(viewportWidth, viewportHeight);

        /// <summary>
        /// Switches to another Viewport (clamped to the allowed range) while running: Chrome re-lays out the page, the screencast restarts
        /// and the Panel grows or shrinks at 1280 pixels per meter with its top-left corner staying in place.
        /// </summary>
        internal void SetViewport(int width, int height)
        {
            var clamped = new Vector2Int(Mathf.Clamp(width, minViewport.x, maxViewport.x), Mathf.Clamp(height, minViewport.y, maxViewport.y));
            viewportWidth = clamped.x;
            viewportHeight = clamped.y;
            ApplyViewport();
        }

        /// <summary>
        /// Sets the Panel's height in meters; the Viewport follows at 1280 pixels per meter (ADR 0004), within the Viewport limits. The width follows the
        /// Viewport's current aspect ratio, so the Panel keeps its shape.
        /// </summary>
        public void SetSize(float heightMeters) => SetSize(new Vector2(heightMeters * viewportWidth / viewportHeight, heightMeters));

        /// <summary>Sets the Panel's width and height in meters independently; the Viewport follows at 1280 pixels per meter (ADR 0004), within the Viewport limits.</summary>
        public void SetSize(Vector2 sizeMeters)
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
            if (TryGetConnectedBackend(out var connected))
            {
                if (!string.IsNullOrEmpty(url)) currentUrl = url;
                connected.Navigate(url);
            }
            else if (backend == null || backend.State == ConnectionState.Connecting)
            {
                startUrl = url;
                currentUrl = url;
            }
        }

        /// <summary>Goes one entry back in the page's history; does nothing at its start or while the Remote Browser is not connected.</summary>
        public void GoBack() { if (TryGetConnectedBackend(out var connected)) connected.Back(); }

        /// <summary>Goes one entry forward in the page's history; does nothing at its end or while the Remote Browser is not connected.</summary>
        public void GoForward() { if (TryGetConnectedBackend(out var connected)) connected.Forward(); }

        /// <summary>Reloads the page; does nothing while the Remote Browser is not connected.</summary>
        public void Reload() { if (TryGetConnectedBackend(out var connected)) connected.Reload(); }

        /// <summary>
        /// Scrolls the page's Scroll area by a fraction of its visible height, positive down, without animation. The Scroll area is the whole page
        /// if it can scroll, otherwise its largest visible part that can. Does nothing while the browser is not connected.
        /// </summary>
        public void ScrollByVisibleHeight(float fraction) => RunInPage(ScrollArea.ByVisibleHeightScript(fraction));

        /// <summary>Jumps to the top of the page's Scroll area; does nothing while the browser is not connected.</summary>
        public void ScrollToTop() => RunInPage(ScrollArea.ToTopScript);

        /// <summary>Jumps to the bottom of what the page's Scroll area has loaded now; does nothing while the browser is not connected.</summary>
        public void ScrollToBottom() => RunInPage(ScrollArea.ToBottomScript);

        void RunInPage(string js) { if (TryGetConnectedBackend(out var connected)) _ = connected.EvaluateAsync(js); }

        /// <summary>
        /// Reads where the page's Scroll area is scrolled to, after any scroll requested before. Null when there is no answer: not connected,
        /// the page navigates away meanwhile, the Backend is switched or the Panel disabled, or the page does not answer within 2 seconds.
        /// </summary>
        public async Task<BrowserScrollState?> GetScrollStateAsync()
        {
            if (!TryGetConnectedBackend(out var connected)) return null;
            var reply = connected.EvaluateAsync(ScrollArea.StateScript);
            if (await Task.WhenAny(reply, Task.Delay(ScrollStateTimeoutMs)) != reply) return null;
            return ScrollArea.ParseState(await reply);
        }

        /// <summary>The page has an earlier history entry, so <see cref="GoBack"/> does something.</summary>
        public bool CanGoBack => backend is { CanGoBack: true };

        /// <summary>The page has a later history entry, so <see cref="GoForward"/> does something.</summary>
        public bool CanGoForward => backend is { CanGoForward: true };

        /// <summary>Raised when <see cref="CanGoBack"/> or <see cref="CanGoForward"/> changes, so a Host app can grey its buttons.</summary>
        public event Action NavigationChanged;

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
            if (appliedViewport != Vector2Int.zero && !hostOwnsPose)
                transform.position = PanelGeometry.AnchoredPosition(transform.position, transform.rotation, oldSize, newSize);
            appliedViewport = requested;
            backend?.SetViewport(requested.x, requested.y);
            layoutDirty = true;
        }

        // Inspector edits while running.
        void OnValidate()
        {
            if (!Application.isPlaying || !isActiveAndEnabled) return;
            SetViewport(viewportWidth, viewportHeight);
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
            float topBar = showToolbar ? BarHeightPixels : 0f, bottomBar = showStatusBar ? BarHeightPixels : 0f;
            float totalHeight = h + topBar + bottomBar;
            document.localScale = Vector3.one * (100f / PanelGeometry.PixelsPerMeter);
            // The page stays at this object's origin, so a one-sided bar moves the document (and its collider) off the origin instead.
            document.localPosition = new Vector3(document.localPosition.x, PanelGeometry.DocumentOffsetMeters(topBar, bottomBar), document.localPosition.z);
            ui.worldSpaceSize = new Vector2(w, totalHeight);
            if (document.TryGetComponent<BoxCollider>(out var box))
                box.size = new Vector3(w * UnitsPerPixel, totalHeight * UnitsPerPixel, box.size.z);
            SetShown(root.Q("toolbar"), showToolbar);
            SetShown(root.Q("status-bar"), showStatusBar);
            var message = root.Q("message");
            if (message != null) message.style.top = topBar;
            var overlay = root.Q("overlay");
            if (overlay != null) overlay.style.top = topBar;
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

        static void SetShown(VisualElement element, bool shown)
        {
            if (element != null) element.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
        }

        async void OnEnable()
        {
            appliedViewport = Vector2Int.zero; // the first apply lays out without moving the Panel
            ApplyViewport();
            if (!hostOwnsPose && GetComponent<PanelPlacement>() == null) gameObject.AddComponent<PanelPlacement>();
            await StartBackendAsync();
        }

        string TargetUrl => !string.IsNullOrEmpty(currentUrl) ? currentUrl : startUrl;

        internal Task StartBackendAsync()
        {
            started = true;
            appliedRemoteBrowser = remoteBrowser;
            ShowMessage(null);
            if (!UseRemoteBrowser)
            {
                StartHeadsetBackend();
                PendingStart = Task.CompletedTask;
                return PendingStart;
            }
            string resolved = PanelEndpoint.Resolve(endpoint, EndpointProvider, useEditorChrome);
            if (string.IsNullOrEmpty(resolved))
            {
                activeIsRemote = true;
                Fail("No Remote Browser endpoint configured.");
                PendingStart = Task.CompletedTask;
                return PendingStart;
            }
            PendingStart = ConnectAsync(resolved);
            return PendingStart;
        }

        void SwitchBackend()
        {
            appliedRemoteBrowser = remoteBrowser;
            if (backend != null && UseRemoteBrowser == activeIsRemote) return;
            bool hadBack = CanGoBack;
            bool hadForward = CanGoForward;
            Disconnect();
            PendingStart = StartBackendAsync();
            if (CanGoBack != hadBack || CanGoForward != hadForward) NavigationChanged?.Invoke();
        }

        void StartHeadsetBackend()
        {
            var options = new BackendOptions { ViewportWidth = viewportWidth, ViewportHeight = viewportHeight };
            var session = HeadsetWebViewFactory != null
                ? new OpenWebViewBackend(HeadsetWebViewFactory(transform), options)
                : new OpenWebViewBackend(transform, options);
            backend = session;
            activeIsRemote = false;
            WireBackend(session);
            session.FrameUpdated += () => { if (backend == session) FrameDecoded?.Invoke(); };
            BackendChanged?.Invoke();
            if (session.IsConnected)
            {
                session.Navigate(TargetUrl);
            }
            else
            {
                Action<ConnectionState> onConnected = null;
                onConnected = st =>
                {
                    if (st != ConnectionState.Connected) return;
                    session.StateChanged -= onConnected;
                    if (backend == session) session.Navigate(TargetUrl);
                };
                session.StateChanged += onConnected;
            }
        }

        // Creates the Backend for the endpoint and connects it; the page to load is the current URL or the start URL.
        internal async Task ConnectAsync(string resolved)
        {
            started = true;
            var session = new CdpBackend(resolved, new BackendOptions { ViewportWidth = viewportWidth, ViewportHeight = viewportHeight });
            backend = session;
            activeIsRemote = true;
            WireBackend(session);
            session.FrameDecoded += _ => { if (backend == session) FrameDecoded?.Invoke(); };
            BackendChanged?.Invoke();
            try
            {
                await session.ConnectAsync();
                if (backend != session) return; // disabled or switched while connecting
                session.Navigate(TargetUrl);
            }
            catch (Exception e)
            {
                if (backend == session) Fail("Cannot reach the Remote Browser at " + resolved + ". Is the start-remote-browser.sh script running? (" + e.Message + ")");
            }
        }

        void WireBackend(IBrowserBackend session)
        {
            session.HoverTargetChanged += h => { if (backend == session) SetHover(h); };
            session.EditableFocusChanged += focused => { if (backend == session) EditableFocusChanged?.Invoke(focused); };
            // A lost connection is shown by the Status Bar while the Backend reconnects; only other failures cover the page.
            session.Error += msg => { if (backend == session && !ShuttingDown && session.State != ConnectionState.Lost) Fail(msg); };
            session.TitleChanged += t => { if (backend == session) TitleChanged?.Invoke(t); };
            session.UrlChanged += u =>
            {
                if (backend != session) return;
                if (!string.IsNullOrEmpty(u) && u != "about:blank") currentUrl = u;
                UrlChanged?.Invoke(u);
            };
            session.StateChanged += st => { if (backend == session) StateChanged?.Invoke(st); };
            session.NavigationChanged += () => { if (backend == session) NavigationChanged?.Invoke(); };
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
            if (started && remoteBrowser != appliedRemoteBrowser) SwitchBackend();
            Pump();
        }

        internal void Pump() => backend?.Pump();

        void OnDisable()
        {
            started = false;
            Disconnect();
        }

        internal void Disconnect()
        {
            backend?.Dispose();
            backend = null;
            SetHover(HoverTarget.None);
            BackendChanged?.Invoke();
        }
    }
}
