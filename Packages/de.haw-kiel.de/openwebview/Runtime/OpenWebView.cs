using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Serialization;

namespace OpenWebViewKit
{
    /// <summary>
    /// A live, interactive Android system WebView rendered onto a <see cref="Texture"/>.
    ///
    /// Tier A implementation: the page is hosted inside an Android <c>Presentation</c> on a
    /// <c>VirtualDisplay</c> and captured with <c>WebView.draw(Canvas)</c> into a reused
    /// <c>Bitmap</c>. The raw pixels are uploaded into a <see cref="Texture2D"/> each frame.
    /// There is no GPU / Surface / GL interop, so this works under Vulkan trivially.
    /// (Limitation: no hardware-accelerated video; fine for browsing/reading.)
    ///
    /// In the Unity Editor (and any non-Android platform) the native bridge is absent, so the
    /// texture stays a placeholder and the input/JS calls are no-ops. Build to an Android XR
    /// device (e.g. Meta Quest 3/3S) to see live content.
    /// </summary>
    public class OpenWebView : MonoBehaviour
    {
        const string BridgeClass = "com.reidpersson.openwebview.OpenWebViewBridge";
        // Anisotropic sampling level for the mipmapped panel surface (ADR-0004). 4 rather than 9: the
        // panel is usually near head-on, and max-level anisotropic sampling costs real bandwidth on a
        // tiled mobile GPU for a case that is not the default viewing geometry.
        const int PanelAnisoLevel = 4;

        // The shipped capture tier. WebViewPanel.prefab serializes the same value and PanelTierTests
        // keeps the two in step; before that, the field defaulted to false while the prefab said true,
        // so "the default" had three different answers depending on how the component was created.
        internal const bool DefaultUseGpuCompositing = true;

        [Header("Page surface")]
        [Tooltip("WebView render resolution in device pixels (also the texture size). Higher = sharper " +
                 "in the headset, but more CPU for the software draw and more upload bandwidth per frame. " +
                 "Scale it with the panel's angular size: Quest 3 resolves ~18.8 px per degree " +
                 "horizontally (~23 vertically), and a 1 m panel seen from 1 m subtends ~53°, so 1280 " +
                 "already delivers ~1.28x the pixels per degree horizontally and ~1.05x vertically at " +
                 "render scale 1. The URP render scale multiplies those: this project renders at 1.5, " +
                 "which wants ~1500 px for the same 1 m panel. A panel at 2 m subtends ~28° and needs " +
                 "~530 px horizontally (~645 vertically) at render scale 1.")]
        [SerializeField] int _width = 1280;
        [Tooltip("WebView render height in device pixels.")]
        [SerializeField] int _height = 1280;
        [Tooltip("Build a mip pyramid for the page texture and sample it anisotropically (level 4), so the " +
                 "page stays sharp when the panel is small on screen or viewed at a grazing angle. " +
                 "Tier A only: the Tier B GPU path displays a captured hardware buffer, which has no mip " +
                 "levels (ADR-0004). Takes effect on the next resize, or the next time the panel loads. Turning this off " +
                 "saves the per-frame CPU mip rebuild but reintroduces minification aliasing.")]
        [SerializeField] bool _useMipmaps = true;
        [Tooltip("Virtual-display density in dpi. Sets devicePixelRatio (= dpi/160) and the page's CSS " +
                 "layout width (= renderWidth * 160 / dpi). Default 250 => dpr 1.5625 and ~819 CSS px at " +
                 "1280 (a comfortable reading width, mildly supersampled for sharpness without too much " +
                 "per-frame cost). Use 160 for a 1:1 desktop-width layout. Set <= 0 to inherit the " +
                 "device's own density (non-deterministic across devices).")]
        [SerializeField] int _webViewDpi = 250;

        [Header("Startup")]
        [Tooltip("URL loaded automatically on Start. Leave empty to load nothing.")]
        [SerializeField] string _initialUrl = "https://www.wikipedia.org";

        [Header("Rendering (Tier B — GPU zero-copy)")]
        [Tooltip("Tier B: capture the WebView's GPU-composited output as a zero-copy texture (imported " +
                 "as a Vulkan VkImage). Required to capture <video>/WebGL, and avoids the per-frame " +
                 "software copy. Falls back automatically to the Tier A software path on unsupported " +
                 "devices. OFF = Tier A (software capture).")]
        [FormerlySerializedAs("_hostOnActivity")]
        [SerializeField] bool _useGpuCompositing = DefaultUseGpuCompositing;

        [Header("Capture")]
        [Tooltip("Target capture rate on the Android side (frames per second).")]
        [Range(1, 30)]
        [SerializeField] int _captureHz = 12;

        /// <summary>The live page texture. Assign this to a material to display the page.</summary>
        public Texture Texture => _texture;

        /// <summary>Raised when a navigation starts (Android <c>onPageStarted</c>); arg is the URL.</summary>
        public event Action<string> OnPageStarted;

        /// <summary>Raised when a navigation finishes loading (Android <c>onPageFinished</c>).</summary>
        public event Action OnPageLoaded;

        /// <summary>Raised whenever the page's URL changes — including client-side History API navigations
        /// (<c>pushState</c>/<c>replaceState</c>/hash) on SPA sites (YouTube/Reddit/X), where
        /// <see cref="OnPageStarted"/> does <b>not</b> fire. Use this (not <see cref="OnPageStarted"/>) to
        /// keep an address bar / history accurate. The latest value is cached in <see cref="Url"/>.</summary>
        public event Action<string> OnUrlChanged;

        /// <summary>The current page URL (updated on full loads and SPA History-API navigations). Empty
        /// until the first navigation.</summary>
        public string Url { get; private set; } = "";

        /// <summary>
        /// Raised on a main-frame load error (network or HTTP). Arg is a human-readable message,
        /// e.g. "ERR -2: net::ERR_NAME_NOT_RESOLVED (https://…)" or "HTTP 404 (https://…)".
        /// </summary>
        public event Action<string> OnError;

        /// <summary>Structured main-frame load error — branch on data, not text. Distinguishes an HTTP
        /// status response (<see cref="WebLoadError.IsHttp"/>: the server returned a body, e.g. a 404 page
        /// or 401 auth challenge — <b>not</b> a navigation failure) from a real network failure
        /// (<c>net::ERR_*</c>, which warrants a connectivity error page). Fires alongside the legacy
        /// <see cref="OnError"/> string.</summary>
        public event Action<WebLoadError> OnLoadError;

        /// <summary>Raised when the page posts a message to Unity via the JS bridge (<c>OpenWebView.postMessage</c>).</summary>
        public event Action<string> OnMessage;

        /// <summary>
        /// Raised when an editable element (input/textarea/contenteditable) gains (true) or loses
        /// (false) focus in the page — use it to show/hide a keyboard.
        /// </summary>
        public event Action<bool> OnInputFocusChanged;

        /// <summary>
        /// Raised while the pointer moves over the panel, when the KIND of element under it changes —
        /// at most once per animation frame, and never for an unchanged (kind, url). Drives XR haptics,
        /// reticle shape, and link previews. For a <see cref="WebHoverKind.Link"/> the string arg is the
        /// resolved absolute href; otherwise it is empty. <see cref="WebHoverKind.None"/> means the pointer
        /// is over plain content or has left the panel. Also cached in <see cref="HoveredKind"/>/
        /// <see cref="HoveredLinkUrl"/>. Raised with <see cref="WebHoverKind.None"/> when a navigation
        /// starts too, since the new document invalidates the previous classification. Android only —
        /// never fires in the Editor or on other platforms.
        /// </summary>
        public event Action<WebHoverKind, string> OnHoverChanged;

        /// <summary>Kind of element currently under the pointer; None when the pointer left the panel.</summary>
        public WebHoverKind HoveredKind => _hover.Kind;

        /// <summary>Absolute href of the hovered link, or empty when the hovered element isn't a link.</summary>
        public string HoveredLinkUrl => _hover.Url;

        /// <summary>Raised when the page title changes (Android <c>onReceivedTitle</c>). Also cached in <see cref="Title"/>.</summary>
        public event Action<string> OnTitleChanged;

        /// <summary>Raised when the page favicon is available. Arg is a <see cref="Texture2D"/> owned by
        /// this panel (reused/destroyed with it — don't dispose it). Also cached in <see cref="Favicon"/>.</summary>
        public event Action<Texture2D> OnFaviconChanged;

        /// <summary>Raised as the page loads; arg is 0..1 (Android <c>onProgressChanged</c>). Also cached in <see cref="LoadProgress"/>.</summary>
        public event Action<float> OnProgressChanged;

        /// <summary>Raised when back/forward availability changes; args are (canGoBack, canGoForward).
        /// Also cached in <see cref="CanGoBack"/>/<see cref="CanGoForward"/>.</summary>
        public event Action<bool, bool> OnNavStateChanged;

        /// <summary>Raised when the page opens a JS dialog (<c>alert</c>/<c>confirm</c>/<c>prompt</c>).
        /// The page's JS is BLOCKED until you respond — render your own in-VR dialog and call
        /// <see cref="JsDialogRequest.Accept"/>/<see cref="JsDialogRequest.Cancel"/>. If nothing
        /// subscribes, the panel auto-dismisses (Cancel) so the page never hangs.</summary>
        public event Action<JsDialogRequest> OnJsDialog;

        /// <summary>Raised when the page enters (true) or exits (false) HTML5 fullscreen (e.g. a
        /// fullscreen <c>&lt;video&gt;</c>). The fullscreen content is composited onto the same panel
        /// texture; use this if your browser chrome should react. Also cached in <see cref="IsFullscreen"/>.</summary>
        public event Action<bool> OnFullscreenChanged;

        /// <summary>True while the page is showing HTML5 fullscreen content.</summary>
        public bool IsFullscreen { get; private set; }

        /// <summary>Raised when the page requests a new window/tab (<c>window.open</c> or a
        /// <c>target="_blank"</c> link); arg is the destination URL. The package does NOT open a window
        /// (that would freeze in VR) — you decide: open a new panel/tab, or <see cref="LoadUrl"/> in
        /// place. If nothing subscribes, the request is dropped.</summary>
        public event Action<string> OnNewWindowRequested;

        /// <summary>Raised when the page initiates a download (a download link, <c>Content-Disposition:
        /// attachment</c>, or a non-renderable response). The WebView itself never downloads — the arg
        /// carries everything you need (URL, MIME, size, suggested filename, user-agent) to fetch it
        /// yourself. The package does NOT write any file. If nothing subscribes, the download is dropped.
        /// Note: <c>blob:</c>/<c>data:</c> URLs can't be re-fetched by URL; authenticated downloads need
        /// the page's cookies (see the upcoming cookie API).</summary>
        public event Action<DownloadRequest> OnDownloadRequested;

        /// <summary>Raised when the page requests a permission (camera/microphone via <c>getUserMedia</c>,
        /// or geolocation). Respond with <see cref="PermissionRequest.Grant"/>/<see cref="PermissionRequest.Cancel"/>
        /// — show your own in-VR prompt and respond from it. If nothing subscribes, the request is denied.
        /// NOTE: granting only works if your app also holds the matching Android runtime permission
        /// (CAMERA / RECORD_AUDIO / ACCESS_FINE_LOCATION).</summary>
        public event Action<PermissionRequest> OnPermissionRequested;

        /// <summary>Raised when a page hits an SSL certificate error (expired/untrusted/host-mismatch/…).
        /// Respond with <see cref="SslErrorRequest.Proceed"/> (ignore the error — use sparingly) or
        /// <see cref="SslErrorRequest.Cancel"/>. <b>Security-critical:</b> if nothing subscribes the load
        /// is cancelled (a bad certificate is never silently accepted).</summary>
        public event Action<SslErrorRequest> OnSslError;

        /// <summary>Raised when a page requires HTTP authentication (a 401 Basic/Digest challenge).
        /// Collect credentials with your own in-VR UI and call <see cref="HttpAuthRequest.Proceed"/>
        /// with them, or <see cref="HttpAuthRequest.Cancel"/>. If nothing subscribes the request is
        /// cancelled (the load fails rather than hangs).</summary>
        public event Action<HttpAuthRequest> OnHttpAuthRequest;

        /// <summary>Raised when the page opens a file picker (<c>&lt;input type=file&gt;</c>). The native
        /// chooser would freeze in VR, so show your own in-VR picker and call
        /// <see cref="FileChooserRequest.Respond"/> with the chosen file URI(s) (<c>file://</c> or
        /// <c>content://</c>, readable by this app), or <see cref="FileChooserRequest.Cancel"/>. If
        /// nothing subscribes the picker is cancelled so the page's input doesn't stay stuck open.</summary>
        public event Action<FileChooserRequest> OnFileChooser;

        /// <summary>Raised when a request was blocked by the <see cref="SetUrlBlockList"/> filter; arg is
        /// the blocked URL. Fires only on matches (not every request), so it's safe to subscribe for a
        /// blocked-count / ad-block UI.</summary>
        public event Action<string> OnRequestBlocked;

        /// <summary>Raised when the page tries to navigate to a non-web scheme (e.g. <c>tel:</c>,
        /// <c>mailto:</c>, <c>geo:</c>, <c>intent:</c>, or your own app scheme). The WebView can't load
        /// these, so they're surfaced here for the app to handle (dial, compose, deep-link, …) instead of
        /// erroring. Web navigations (http/https/file/about/data/blob) stay in the panel and don't fire this.</summary>
        public event Action<string> OnNavigationRequest;

        /// <summary>Raised when the page scrolls; args are (scrollY, maxScrollY) in device pixels. Use
        /// the ratio for a scrollbar/position indicator. Also cached in <see cref="ScrollY"/>/
        /// <see cref="MaxScrollY"/>. Pushed at the capture rate, only on change (throttle if needed).</summary>
        public event Action<int, int> OnScrollChanged;

        /// <summary>Current vertical scroll offset in device pixels.</summary>
        public int ScrollY { get; private set; }

        /// <summary>Furthest the page can scroll vertically (content height minus viewport), device px.</summary>
        public int MaxScrollY { get; private set; }

        /// <summary>Raised when a <see cref="FindInPage"/>/<see cref="FindNext"/> result settles; args are
        /// (activeMatch, totalMatches). <c>activeMatch</c> is 1-based (0 when there are no matches). Drives
        /// a "3 / 12" find indicator.</summary>
        public event Action<int, int> OnFindResult;

        /// <summary>Raised when text is selected (the native copy/share toolbar would appear — it's
        /// invisible in VR, so this lets you show your own in-VR toolbar). Arg is the selected text.
        /// Use <see cref="CopyToClipboard"/> for a "Copy" action; handle "web search" etc. yourself.</summary>
        public event Action<string> OnTextSelected;

        /// <summary>Raised when the user long-presses a link or image (the native context menu is invisible
        /// in VR). Render your own in-VR menu from the <see cref="ContextMenuRequest"/> — e.g. open
        /// <see cref="ContextMenuRequest.LinkUrl"/> in a new tab (<see cref="LoadUrl"/>), copy it
        /// (<see cref="CopyToClipboard"/>), or save <see cref="ContextMenuRequest.ImageUrl"/>. Long-press on
        /// plain text still drives selection (<see cref="OnTextSelected"/>) instead.</summary>
        public event Action<ContextMenuRequest> OnContextMenu;

        /// <summary>Latest page title (empty until the first title arrives).</summary>
        public string Title { get; private set; } = "";

        /// <summary>Latest load progress, 0..1.</summary>
        public float LoadProgress { get; private set; }

        /// <summary>True if <see cref="Back"/> would navigate (drives a Back button's enabled state).</summary>
        public bool CanGoBack { get; private set; }

        /// <summary>True if <see cref="Forward"/> would navigate.</summary>
        public bool CanGoForward { get; private set; }

        /// <summary>Latest favicon as a panel-owned <see cref="Texture2D"/>, or null until one arrives.</summary>
        public Texture2D Favicon => _favicon;

        /// <summary>Current WebView pixel width.</summary>
        public int Width => _width;

        /// <summary>Current WebView pixel height.</summary>
        public int Height => _height;

        /// <summary>Target capture rate driven on the Android side, in frames per second.</summary>
        public int CaptureHz => _captureHz;

        /// <summary>Virtual-display density (dpi) the page renders at; sets devicePixelRatio (dpi/160)
        /// and CSS layout width (renderWidth * 160 / dpi). 0 or less = inherit the device density.
        /// <b>Settable at runtime</b> — assigning re-issues the render surface at the current resolution
        /// with the new dpi (see <see cref="SetResolution(int,int,int)"/> for why you'd scale it).</summary>
        public int WebViewDpi
        {
            get => _webViewDpi;
            set { if (value != _webViewDpi) SetResolution(_width, _height, value); }
        }

        /// <summary>True once the native Android bridge is created (always false in the Editor).</summary>
        public bool IsReady => _bridge != null;

        Texture2D _texture;
        Texture2D _favicon;
        AndroidJavaObject _bridge;
        WebViewCallbackRelay _relay;
        string _receiverName; // unique GameObject name the bridge sends UnitySendMessage callbacks to
        bool _externalTextureActive; // Tier B: _texture is an imported-AHB external texture (not the software one)
        bool _gpuCompositingActive; // effective Tier B mode: requested _useGpuCompositing AND GPU path supported
        long _nativeHandle; // per-panel native import instance (Tier B); 0 for Tier A
        int _freeRetiredFrames; // Tier B: frames left to pump the render-thread "free retired imports" event after a resize
#if UNITY_ANDROID && !UNITY_EDITOR
        IntPtr[] _frameBufferAddrs; // native addresses of the bridge's triple-buffered direct ByteBuffers
        int _frameBytes;
#endif
        readonly Dictionary<int, Action<string>> _jsCallbacks = new Dictionary<int, Action<string>>();
        int _nextJsId;
        bool _pointerIsDown;
        readonly HoverState _hover = new HoverState();

        // Separator between fields of a native payload (UnitySendMessage carries one string).
        internal const char PayloadSeparator = '\u0001';

        void Awake()
        {
            CreateCallbackRelay();
            CreatePlaceholderTexture();
        }

        // Create a private, uniquely-named child to receive UnitySendMessage callbacks. The unique
        // name guarantees per-instance routing even when several panels share a name (e.g. prefab
        // clones). See WebViewCallbackRelay.
        // GetInstanceID is removed in Unity 6000.5 in favour of GetEntityId.
        string UniqueId()
        {
#if UNITY_6000_5_OR_NEWER
            return GetEntityId().ToString();
#else
            return GetInstanceID().ToString();
#endif
        }

        void CreateCallbackRelay()
        {
            if (_relay != null) return;
            var go = new GameObject("OpenWebViewRecv_" + UniqueId());
            go.transform.SetParent(transform, false);
            _relay = go.AddComponent<WebViewCallbackRelay>();
            _relay.Owner = this;
            _receiverName = go.name;
        }

        void Start()
        {
            CreateNativeBridge();
            if (_bridge != null && !string.IsNullOrEmpty(_initialUrl))
                LoadUrl(_initialUrl);
        }

        void Update()
        {
            PumpFrame();
        }

        void OnDestroy()
        {
            if (_bridge != null)
            {
                try { _bridge.Call("destroy"); } catch (Exception e) { Debug.LogWarning("[OpenWebView] destroy failed: " + e.Message); }
                _bridge.Dispose();
                _bridge = null;
            }
            if (_texture != null) Destroy(_texture);
            if (_favicon != null) Destroy(_favicon);
        }

        void OnApplicationPause(bool paused)
        {
            Debug.Log("[OpenWebView] OnApplicationPause(" + paused + ")");
            if (_bridge == null) return;
            try { _bridge.Call(paused ? "pause" : "resume"); }
            catch (Exception e) { Debug.LogWarning("[OpenWebView] pause/resume failed: " + e.Message); }
            // Tier B: the pre-pause external VkImage is stale across the doff/don graphics cycle, so force
            // PumpFrame to build a FRESH Texture2D.CreateExternalTexture from the next composite that the
            // resume redraw-nudge triggers (the Java side invalidates the WebView so a live frame arrives).
            // Verified on Quest 3: without this the panel stays blank; with it, live frames resume in <1s.
            if (!paused && _gpuCompositingActive)
                _externalTextureActive = false;
        }

        // ---------------------------------------------------------------- Public API

        public void LoadUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            if (_bridge != null) _bridge.Call("loadUrl", url);
        }

        public void Back() { if (_bridge != null) _bridge.Call("goBack"); }
        public void Forward() { if (_bridge != null) _bridge.Call("goForward"); }
        public void Reload() { if (_bridge != null) _bridge.Call("reload"); }

        /// <summary>The browser User-Agent string. Setting null/empty resets to the WebView default;
        /// set a desktop UA to request desktop sites. The change applies on the next navigation, so
        /// <see cref="Reload"/> after setting it to re-fetch the current page.</summary>
        public string UserAgent
        {
            get => _bridge != null ? (_bridge.Call<string>("getUserAgent") ?? "") : "";
            set { if (_bridge != null) _bridge.Call("setUserAgent", value ?? ""); }
        }

        /// <summary>Cookies for <paramref name="url"/> as a "name=value; name2=value2" string (empty if
        /// none). Only non-HttpOnly cookies are visible.</summary>
        public string GetCookies(string url) => _bridge != null ? (_bridge.Call<string>("getCookies", url) ?? "") : "";

        /// <summary>Set a cookie for <paramref name="url"/> using standard Set-Cookie syntax
        /// (e.g. <c>"name=value; path=/; max-age=3600"</c>).</summary>
        public void SetCookie(string url, string cookie) { if (_bridge != null) _bridge.Call("setCookie", url, cookie); }

        /// <summary>Delete all cookies. Android WebView's cookie store is process-wide, so this affects
        /// every panel.</summary>
        public void ClearCookies() { if (_bridge != null) _bridge.Call("clearCookies"); }

        /// <summary>Clear the HTTP cache.</summary>
        public void ClearCache() { if (_bridge != null) _bridge.Call("clearCache"); }

        /// <summary>Clear this panel's back/forward history.</summary>
        public void ClearHistory() { if (_bridge != null) _bridge.Call("clearHistory"); }

        /// <summary>Clear all browsing data: cookies, HTTP cache, history, and web storage
        /// (localStorage/IndexedDB/…). Use this as a "clear browsing data" / sign-out action.
        /// <b>Note:</b> cookies and web storage are process-wide in Android WebView, so there is no true
        /// per-panel "incognito" without separate processes — for a private session, call this on close.</summary>
        public void ClearBrowsingData() { if (_bridge != null) _bridge.Call("clearBrowsingData"); }

        /// <summary>Block any request whose URL contains one of these substrings (case-insensitive) —
        /// e.g. ad/tracker hosts. Matching requests fail to load and raise <see cref="OnRequestBlocked"/>.
        /// Pass none (or an empty array) to clear the filter. Matching runs natively on the network
        /// thread, so it scales to large lists without stalling the page. To instead *serve* a body for
        /// matching requests, use <see cref="RegisterCustomResource"/>.</summary>
        public void SetUrlBlockList(params string[] substrings)
        {
            string joined = (substrings == null || substrings.Length == 0)
                ? "" : string.Join(PayloadSeparator.ToString(), substrings);
            if (_bridge != null) _bridge.Call("setUrlBlockList", joined);
        }

        /// <summary>
        /// Serve a custom response body for any request whose URL contains <paramref name="urlSubstring"/>
        /// (case-insensitive), instead of hitting the network — local content, a mock API, or the body for
        /// a custom URL scheme, with no server. Re-registering the same substring replaces it; clear with
        /// <see cref="ClearCustomResources"/>. Custom resources are matched before the block-list.
        /// </summary>
        /// <param name="urlSubstring">Substring to match in the request URL (e.g. <c>"/api/config"</c> or
        /// a custom scheme prefix).</param>
        /// <param name="mimeType">Content-Type to report (e.g. <c>"application/json"</c>, <c>"text/html"</c>).</param>
        /// <param name="content">The response body. Encoded as UTF-8.</param>
        public void RegisterCustomResource(string urlSubstring, string mimeType, string content)
        {
            if (_bridge == null || string.IsNullOrEmpty(urlSubstring)) return;
            string b64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(content ?? ""));
            _bridge.Call("setCustomResource", urlSubstring, mimeType ?? "text/plain", b64);
        }

        /// <summary>Serve raw bytes (e.g. an image) for requests matching <paramref name="urlSubstring"/>.
        /// See <see cref="RegisterCustomResource(string,string,string)"/>.</summary>
        public void RegisterCustomResource(string urlSubstring, string mimeType, byte[] content)
        {
            if (_bridge == null || string.IsNullOrEmpty(urlSubstring)) return;
            string b64 = Convert.ToBase64String(content ?? Array.Empty<byte>());
            _bridge.Call("setCustomResource", urlSubstring, mimeType ?? "application/octet-stream", b64);
        }

        /// <summary>Remove all resources registered via <see cref="RegisterCustomResource"/>.</summary>
        public void ClearCustomResources() { if (_bridge != null) _bridge.Call("clearCustomResources"); }

        /// <summary>Allow media to play without a user gesture on this WebView. Off by default (Chromium's
        /// autoplay policy requires a gesture, so ordinary pages can't autoplay). Enable only for a trusted
        /// surface you control (e.g. a local result page), so its scripted <c>audio.play()</c> isn't blocked.</summary>
        public void SetMediaAutoplay(bool allow) { if (_bridge != null) _bridge.Call("setMediaAutoplay", allow); }

        /// <summary>Stop the current page load (the "X" button while a page is loading).</summary>
        public void StopLoading() { if (_bridge != null) _bridge.Call("stopLoading"); }

        /// <summary>Text zoom as a percent (100 = default; 150 = larger). Affects text size without
        /// reflowing images/layout the way full zoom would. Applies immediately.</summary>
        public int TextZoom
        {
            get => _textZoom;
            set { _textZoom = value < 1 ? 100 : value; if (_bridge != null) _bridge.Call("setTextZoom", _textZoom); }
        }
        int _textZoom = 100;

        /// <summary>Highlight all matches of <paramref name="text"/> and report the count via
        /// <see cref="OnFindResult"/> (empty text clears the highlights).</summary>
        public void FindInPage(string text) { if (_bridge != null) _bridge.Call("findInPage", text ?? ""); }

        /// <summary>Move to the next (<paramref name="forward"/>=true) or previous match of the current
        /// <see cref="FindInPage"/>; the new active index arrives via <see cref="OnFindResult"/>.</summary>
        public void FindNext(bool forward) { if (_bridge != null) _bridge.Call("findNext", forward); }

        /// <summary>Clear find-in-page highlights.</summary>
        public void ClearFindMatches() { if (_bridge != null) _bridge.Call("clearFindMatches"); }

        /// <summary>Put text on the system clipboard (wire this to a "Copy" action in your in-VR
        /// selection toolbar; see <see cref="OnTextSelected"/>).</summary>
        public void CopyToClipboard(string text) { if (_bridge != null) _bridge.Call("copyToClipboard", text ?? ""); }

        /// <summary>Resize the WebView's render surface at the current DPI. Reallocates the texture and
        /// native bitmap.</summary>
        public void SetResolution(int w, int h) => SetResolution(w, h, _webViewDpi);

        /// <summary>
        /// Resize the render surface <b>and</b> set the virtual-display DPI in one call. Scaling DPI
        /// together with resolution (e.g. <c>dpi = baseDpi * scale</c> alongside <c>w,h = base * scale</c>)
        /// holds the page's CSS layout width constant (<c>cssWidth = w * 160 / dpi</c>) while raising
        /// texture sharpness — so a VR window can grow/shrink and stay crisp <i>without the page
        /// reflowing</i>. Pass <paramref name="dpi"/> &lt;= 0 to inherit the device density.
        /// </summary>
        public void SetResolution(int w, int h, int dpi)
        {
            w = Mathf.Max(1, w);
            h = Mathf.Max(1, h);
            if (w == _width && h == _height && dpi == _webViewDpi && _texture != null) return;
            _width = w;
            _height = h;
            _webViewDpi = dpi;
            CreatePlaceholderTexture();
            // Tier B: CreatePlaceholderTexture just replaced _texture with a plain Texture2D, so the
            // old imported external texture is gone. Clear the flag so PumpFrame rebuilds an external
            // texture (at the new size) on the next imported frame instead of calling
            // UpdateExternalTexture on the placeholder. The placeholder shows for the frame or two
            // until the resized AHB import arrives.
            _externalTextureActive = false;
            // Tier B: the Java side retires the old-size imports; pump the render-thread free event for
            // a window long enough to outlast their frame-aging (OWV_RETIRE_DELAY=12 + the ~1 frame the
            // async retire takes to land), so they're destroyed safely once Unity has released the old
            // external texture's image view.
            _freeRetiredFrames = 24;
            if (_bridge != null)
            {
                _bridge.Call("setSize", _width, _height, Mathf.Max(0, _webViewDpi)); // synchronously reallocates the native buffers
#if UNITY_ANDROID && !UNITY_EDITOR
                if (!_gpuCompositingActive) FetchFrameBuffers(); // Tier A only; Tier B has no software buffers
#endif
            }
        }

        // Pointer coords are normalized 0..1 with origin at the BOTTOM-LEFT (matching UV space).
        // The Android side converts v -> top-down pixel rows.
        public void PointerDown(Vector2 n) { _pointerIsDown = true; if (_bridge != null) _bridge.Call("pointerDown", n.x, n.y); }
        public void PointerMove(Vector2 n) { if (_bridge != null) _bridge.Call("pointerMove", n.x, n.y); }
        public void PointerUp(Vector2 n) { _pointerIsDown = false; if (_bridge != null) _bridge.Call("pointerUp", n.x, n.y); }

        /// <summary>Mouse hover at a UV point (no button) so <c>:hover</c>/link-highlight/hover-menus
        /// work. Call while the pointer is over the panel but not pressed.</summary>
        public void Hover(Vector2 n) { if (_bridge != null) _bridge.Call("pointerHover", n.x, n.y); }

        /// <summary>The pointer left the panel — clears <c>:hover</c>. Call once on the hit→miss edge.</summary>
        public void HoverExit(Vector2 n) { if (_bridge != null) _bridge.Call("pointerHoverExit", n.x, n.y); }

        /// <summary>True between a <see cref="PointerDown"/> and the matching <see cref="PointerUp"/>.</summary>
        public bool PointerIsDown => _pointerIsDown;

        /// <summary>Scroll the page by a delta in WebView pixels (dx right, dy down).</summary>
        /// <summary>Scroll with the pointer at the panel centre (no hit point). Prefer the overload
        /// that takes the hit UV so nested scroll areas (menus, iframes) scroll under the pointer.</summary>
        public void Scroll(Vector2 delta) => Scroll(delta, new Vector2(0.5f, 0.5f));

        /// <summary>Scroll as a mouse wheel positioned at <paramref name="atUv"/> (bottom-left origin),
        /// so the browser scrolls whatever scrollable element is under the pointer — page, nested div,
        /// iframe, or the video controls' playback-speed menu — not just the page.</summary>
        public void Scroll(Vector2 delta, Vector2 atUv)
        {
            if (_bridge == null) return;
            _bridge.Call("scrollWheel", atUv.x, atUv.y, delta.y);
        }

        /// <summary>
        /// Engine-native scroll step: drives a synthetic touch-pan at <paramref name="atUv"/> so the
        /// WebView does real kinetic scrolling and, on <see cref="ScrollTouchEnd"/>, a native fling
        /// (true deceleration, nested scrollers, overscroll). Call every frame the user is scrolling
        /// with the per-frame content delta in WebView pixels (dy &gt; 0 scrolls down), then call
        /// <see cref="ScrollTouchEnd"/> once when the scroll input stops. Do not interleave with a
        /// held <see cref="PointerDown"/> drag (that gesture scrolls/flings on its own).
        /// </summary>
        public void ScrollTouch(Vector2 atUv, Vector2 deltaPx)
        {
            if (_bridge != null) _bridge.Call("scrollTouch", atUv.x, atUv.y, deltaPx.x, deltaPx.y);
        }

        /// <summary>Ends the current <see cref="ScrollTouch"/> session, releasing the synthetic finger
        /// so the WebView flings from the gesture's velocity. Safe to call when not scrolling.</summary>
        public void ScrollTouchEnd()
        {
            if (_bridge != null) _bridge.Call("scrollTouchEnd");
        }

        /// <summary>
        /// Zoom the page toward <paramref name="atUv"/> (bottom-left origin) by <paramref name="factor"/>
        /// (a per-call multiplier: &gt;1 zooms in, &lt;1 zooms out). Call every frame while the user holds
        /// a zoom input. Uses the WebView's programmatic page-zoom (not a synthetic pinch), so it works
        /// uniformly over any element — videos, scroll containers, anything — and keeps the page-point
        /// under <paramref name="atUv"/> pinned, so it zooms toward where you aim. Zoom works on every
        /// page (a viewport fix is injected to defeat <c>user-scalable=no</c>).
        /// </summary>
        public void ZoomBy(Vector2 atUv, float factor)
        {
            if (_bridge != null) _bridge.Call("zoomBy", atUv.x, atUv.y, factor);
        }

        /// <summary>The current page-zoom factor relative to the page's natural fit: <c>1.0</c> = 100%,
        /// <c>1.5</c> = 150%. Updated from the WebView's own scale (so it reflects <see cref="ZoomBy"/>,
        /// pinch, and page-load fit alike) and raised via <see cref="OnZoomChanged"/>.</summary>
        public float CurrentZoom { get; private set; } = 1f;

        /// <summary>Raised whenever the page-zoom factor changes (load fit, aim-point <see cref="ZoomBy"/>,
        /// or <see cref="SetPageZoom"/>); arg is the new factor (1.0 = 100%). Drives a zoom-level readout.</summary>
        public event Action<float> OnZoomChanged;

        /// <summary>Set an <b>absolute</b> page zoom: <paramref name="factor"/> 1.0 = the page's natural
        /// 100%, 1.5 = 150%, etc. (centered). Unlike <see cref="ZoomBy"/> (relative), this targets a level —
        /// use it for a zoom bar's presets, a default-zoom setting, and reset. Clamped to the page's limits;
        /// the achieved value comes back via <see cref="OnZoomChanged"/>/<see cref="CurrentZoom"/>.</summary>
        public void SetPageZoom(float factor) { if (_bridge != null) _bridge.Call("setPageZoom", factor); }

        /// <summary>Reset page zoom to the page's natural 100% (<c>SetPageZoom(1)</c>).</summary>
        public void ResetZoom() { if (_bridge != null) _bridge.Call("resetPageZoom"); }

        /// <summary>
        /// Insert text into the page's currently focused field (input/textarea/contenteditable) at the
        /// caret, firing an <c>input</c> event so the page reacts. Pair with <see cref="OnInputFocusChanged"/>
        /// to drive it from your own in-VR keyboard UI.
        /// <para>
        /// <b>By design — no system IME.</b> A WebView on a VirtualDisplay has no on-screen keyboard, so
        /// text is committed via JS rather than an InputConnection. Consequences to be aware of:
        /// <list type="bullet">
        /// <item>Final text only — there is no IME <i>composition</i> (the half-typed underlined state for
        /// CJK/accent input). Do any composition in your own keyboard and commit the finished string.</item>
        /// <item>Standard <c>&lt;input&gt;</c>/<c>&lt;textarea&gt;</c>/<c>contenteditable</c> work. Editors that
        /// bypass the DOM value/<c>input</c> path (some rich-text/canvas editors, e.g. Google Docs) may not
        /// pick it up.</item>
        /// <item>Browser autofill/autocomplete is not triggered.</item>
        /// </list>
        /// For control keys (Enter, Backspace, arrows) use <see cref="SendKey"/>, which dispatches real
        /// key events.
        /// </para>
        /// </summary>
        public void SendText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (_bridge != null) _bridge.Call("sendText", text);
        }

        /// <summary>
        /// Dispatch a control key to the focused field by Android key code (e.g. 66 = Enter,
        /// 67 = Backspace/Del). For typing characters use <see cref="SendText"/> instead.
        /// </summary>
        public void SendKey(int androidKeyCode) { if (_bridge != null) _bridge.Call("sendKey", androidKeyCode); }

        /// <summary>Submit/confirm the focused field (Android KEYCODE_ENTER).</summary>
        public void SendEnter() => SendKey(66);

        /// <summary>Delete the character before the caret (Android KEYCODE_DEL / Backspace).</summary>
        public void SendBackspace() => SendKey(67);

        /// <summary>
        /// Evaluate JavaScript in the page. <paramref name="onResult"/> receives the JSON-encoded
        /// return value (or null) asynchronously on the Unity main thread.
        /// </summary>
        public void ExecuteJavaScript(string js, Action<string> onResult = null)
        {
            if (string.IsNullOrEmpty(js)) { onResult?.Invoke(null); return; }
            if (_bridge == null) { onResult?.Invoke(null); return; }
            int id = _nextJsId++;
            if (onResult != null) _jsCallbacks[id] = onResult;
            _bridge.Call("evaluateJavascript", id, js);
        }

        /// <summary>Returns the page's current text selection (<c>window.getSelection().toString()</c>).</summary>
        public void GetSelectedText(Action<string> cb)
        {
            ExecuteJavaScript("window.getSelection().toString()", v => cb?.Invoke(DecodeJsString(v)));
        }

        /// <summary>
        /// Returns the word under a normalized point (bottom-left origin), using
        /// <c>document.caretRangeFromPoint</c> and expanding the caret to a word boundary.
        /// When <paramref name="highlight"/> is true (default), the matched range is also selected
        /// in the page, so the browser visibly highlights it (handy for confirming what was picked).
        /// </summary>
        /// <remarks>
        /// The boundary is whitespace/punctuation based — fine for space-delimited languages. For
        /// Japanese (no spaces) this returns the whole clause up to the next 、/。; segment it with a
        /// morphological tokenizer (MeCab/Kuromoji/Sudachi) on the consumer side for true word lookup.
        /// </remarks>
        public void GetWordAt(Vector2 n, Action<string> cb, bool highlight = true)
        {
            // Pass normalized coords and resolve to CSS pixels in the page itself, so the mapping is
            // correct regardless of devicePixelRatio (our render buffer is in device px, but
            // caretRangeFromPoint expects CSS px). Resolve through visualViewport (offset+size) so it's
            // also correct while the page is pinch-zoomed. nx = from left, nv = from top.
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            string nx = Mathf.Clamp01(n.x).ToString("0.######", ci);
            string nv = (1f - Mathf.Clamp01(n.y)).ToString("0.######", ci);
            string js =
                "(function(){" +
                "var vv=window.visualViewport,ox=vv?vv.offsetLeft:0,oy=vv?vv.offsetTop:0," +
                "vw=vv?vv.width:window.innerWidth,vh=vv?vv.height:window.innerHeight;" +
                "var px=Math.round(ox+" + nx + "*vw),py=Math.round(oy+" + nv + "*vh);" +
                "var r=document.caretRangeFromPoint(px,py);" +
                "if(!r)return '';var n=r.startContainer;if(n.nodeType!==3)return '';" +
                "var s=n.textContent,i=r.startOffset,a=i,b=i;" +
                "var w=/[^\\s\\u3000\\u3001\\u3002\\uFF0C\\uFF0E]/;" +
                "while(a>0&&w.test(s[a-1]))a--;while(b<s.length&&w.test(s[b]))b++;" +
                (highlight
                    ? "try{var rg=document.createRange();rg.setStart(n,a);rg.setEnd(n,b);" +
                      "var sl=window.getSelection();sl.removeAllRanges();sl.addRange(rg);}catch(e){}"
                    : "") +
                "return s.substring(a,b);})()";
            ExecuteJavaScript(js, v => cb?.Invoke(DecodeJsString(v)));
        }

        /// <summary>
        /// Select the page text between two normalized points (bottom-left origin), driving the page's
        /// Selection API directly via <c>caretRangeFromPoint</c> — not synthetic touch. Because no touch
        /// is injected, a drag that crosses a hyperlink selects its text instead of the link swallowing
        /// the gesture, and the selection is precise and zoom-correct. Call live each frame during a
        /// select-drag (the browser highlights the range in the texture); call <see cref="ReportSelection"/>
        /// on release to surface the text via <see cref="OnTextSelected"/>, and <see cref="ClearSelection"/>
        /// to clear it.
        /// </summary>
        public void SelectBetween(Vector2 startUv, Vector2 endUv)
        {
            if (_bridge != null) _bridge.Call("selectBetween", startUv.x, startUv.y, endUv.x, endUv.y);
        }

        /// <summary>Clear the current text selection.</summary>
        public void ClearSelection()
        {
            if (_bridge != null) _bridge.Call("clearSelection");
        }

        /// <summary>Read the current selection and raise <see cref="OnTextSelected"/> with it (e.g. when a
        /// <see cref="SelectBetween"/> drag ends). Use <see cref="GetSelectedText"/> for a direct callback.</summary>
        public void ReportSelection()
        {
            if (_bridge != null) _bridge.Call("reportSelection");
        }

        // ---------------------------------------------------------------- Native callbacks
        // These are invoked from the Android bridge via UnityPlayer.UnitySendMessage, which routes
        // by GameObject name. To keep routing per-instance even when panels share a name, the
        // bridge actually targets a uniquely-named child carrying a WebViewCallbackRelay, which
        // forwards to the Handle* methods below. (Method names on the relay must match the bridge.)

        internal void HandlePageStarted(string url)
        {
            Url = url ?? "";
            // A new document invalidates the old classification; the panel re-hit-tests after the load
            // settles, so clear now rather than leave a reticle pointing at a link that no longer exists.
            SetHover(WebHoverKind.None, "");
            OnPageStarted?.Invoke(url);
        }

        internal void HandleUrlChanged(string url)
        {
            Url = url ?? "";
            OnUrlChanged?.Invoke(Url);
        }

        internal void HandleZoomChanged(string factor)
        {
            if (float.TryParse(factor, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float z))
            {
                CurrentZoom = z;
                OnZoomChanged?.Invoke(z);
            }
        }

        internal void HandlePageLoaded(string url)
        {
            OnPageLoaded?.Invoke();
        }

        internal void HandleError(string payload)
        {
            // Structured payload: isHttp SEP code SEP url SEP isMainFrame SEP description.
            string[] p = payload.Split(PayloadSeparator);
            if (p.Length >= 5)
            {
                bool isHttp = p[0] == "1";
                int.TryParse(p[1], out int code);
                bool isMain = p[3] == "1";
                var err = new WebLoadError(isHttp, code, p[2], isMain, p[4]);
                Debug.LogWarning("[OpenWebView] load error: " + err.Message);
                OnLoadError?.Invoke(err);
                OnError?.Invoke(err.Message); // legacy string (same wording as before)
            }
            else
            {
                Debug.LogWarning("[OpenWebView] load error: " + payload);
                OnError?.Invoke(payload);
            }
        }

        internal void HandleMessage(string message)
        {
            OnMessage?.Invoke(message);
        }

        internal void HandleInputFocus(string focused)
        {
            OnInputFocusChanged?.Invoke(focused == "1");
        }

        internal void HandleHoverChanged(string payload)
        {
            // Payload: kind SEP url (url only meaningful for Link).
            WebHoverKind kind = HoverPayload.Parse(payload, out string url);
            SetHover(kind, url);
        }

        // Publish a hover state, raising the event only when it actually changed.
        void SetHover(WebHoverKind kind, string url)
        {
            if (!_hover.Update(kind, url)) return;
            OnHoverChanged?.Invoke(_hover.Kind, _hover.Url);
        }

        internal void HandleTitleChanged(string title)
        {
            Title = title ?? "";
            OnTitleChanged?.Invoke(Title);
        }

        internal void HandleProgress(string percent)
        {
            if (int.TryParse(percent, out int p))
            {
                LoadProgress = Mathf.Clamp01(p / 100f);
                OnProgressChanged?.Invoke(LoadProgress);
            }
        }

        internal void HandleNavState(string flags)
        {
            CanGoBack = flags.Length > 0 && flags[0] == '1';
            CanGoForward = flags.Length > 1 && flags[1] == '1';
            OnNavStateChanged?.Invoke(CanGoBack, CanGoForward);
        }

        internal void HandleJsDialog(string payload)
        {
            string[] p = payload.Split(PayloadSeparator);
            string kindStr = p.Length > 0 ? p[0] : "alert";
            string message = p.Length > 1 ? p[1] : "";
            string def = p.Length > 2 ? p[2] : "";
            var kind = kindStr == "confirm" ? JsDialogKind.Confirm
                     : kindStr == "prompt" ? JsDialogKind.Prompt
                     : JsDialogKind.Alert;
            var req = new JsDialogRequest(this, kind, message, def);
            if (OnJsDialog != null) OnJsDialog.Invoke(req);
            else req.Cancel(); // no handler: dismiss so the page's blocked JS doesn't hang
        }

        // Called by JsDialogRequest.Accept/Cancel to resolve the page's blocked dialog.
        internal void RespondJsDialog(bool confirmed, string promptText)
        {
            if (_bridge != null) _bridge.Call("respondJsDialog", confirmed, promptText ?? "");
        }

        internal void HandleFullscreen(string on)
        {
            IsFullscreen = on == "1";
            OnFullscreenChanged?.Invoke(IsFullscreen);
        }

        internal void HandleNewWindow(string url)
        {
            OnNewWindowRequested?.Invoke(url);
        }

        internal void HandleDownload(string payload)
        {
            if (OnDownloadRequested == null) return;
            string[] p = payload.Split(PayloadSeparator);
            string url = p.Length > 0 ? p[0] : "";
            string mime = p.Length > 1 ? p[1] : "";
            long.TryParse(p.Length > 2 ? p[2] : "", out long len);
            string filename = p.Length > 3 ? p[3] : "";
            string userAgent = p.Length > 4 ? p[4] : "";
            OnDownloadRequested.Invoke(new DownloadRequest(url, mime, len, filename, userAgent));
        }

        internal void HandlePermission(string payload)
        {
            string[] p = payload.Split(PayloadSeparator);
            string kindsStr = p.Length > 0 ? p[0] : "";
            string origin = p.Length > 1 ? p[1] : "";
            WebPermissionKind kinds = WebPermissionKind.None;
            foreach (string tok in kindsStr.Split(','))
            {
                if (tok == "camera") kinds |= WebPermissionKind.Camera;
                else if (tok == "microphone") kinds |= WebPermissionKind.Microphone;
                else if (tok == "geolocation") kinds |= WebPermissionKind.Geolocation;
            }
            var req = new PermissionRequest(this, kinds, origin);
            if (OnPermissionRequested != null) OnPermissionRequested.Invoke(req);
            else req.Cancel(); // no handler: deny so the page's call resolves (doesn't hang)
        }

        // Called by PermissionRequest.Grant/Cancel to resolve the page's pending permission prompt.
        internal void RespondPermission(bool grant)
        {
            if (_bridge != null) _bridge.Call("respondPermission", grant);
        }

        internal void HandleSslError(string payload)
        {
            string[] p = payload.Split(PayloadSeparator);
            int.TryParse(p.Length > 0 ? p[0] : "", out int code);
            string url = p.Length > 1 ? p[1] : "";
            var req = new SslErrorRequest(this, (SslErrorKind)code, url);
            if (OnSslError != null) OnSslError.Invoke(req);
            else req.Cancel(); // security default: never silently proceed past a bad cert
        }

        // Called by SslErrorRequest.Proceed/Cancel to resolve the paused load.
        internal void RespondSslError(bool proceed)
        {
            if (_bridge != null) _bridge.Call("respondSslError", proceed);
        }

        internal void HandleHttpAuth(string payload)
        {
            string[] p = payload.Split(PayloadSeparator);
            string host = p.Length > 0 ? p[0] : "";
            string realm = p.Length > 1 ? p[1] : "";
            var req = new HttpAuthRequest(this, host, realm);
            if (OnHttpAuthRequest != null) OnHttpAuthRequest.Invoke(req);
            else req.Cancel(); // no handler: cancel so the load fails instead of hanging
        }

        // Called by HttpAuthRequest.Proceed/Cancel to resolve the auth challenge.
        internal void RespondHttpAuth(bool proceed, string user, string pass)
        {
            if (_bridge != null) _bridge.Call("respondHttpAuth", proceed, user ?? "", pass ?? "");
        }

        internal void HandleFileChooser(string payload)
        {
            string[] p = payload.Split(PayloadSeparator);
            string acceptStr = p.Length > 0 ? p[0] : "";
            bool multiple = p.Length > 1 && p[1] == "1";
            string title = p.Length > 2 ? p[2] : "";
            string[] accept = string.IsNullOrEmpty(acceptStr) ? Array.Empty<string>() : acceptStr.Split(',');
            var req = new FileChooserRequest(this, accept, multiple, title);
            if (OnFileChooser != null) OnFileChooser.Invoke(req);
            else req.Cancel(); // no handler: cancel so the page's <input type=file> doesn't stay open
        }

        // Called by FileChooserRequest.Respond/Cancel. Joins the chosen URIs with the payload separator
        // (Java splits them back into a Uri[]); empty means cancel.
        internal void RespondFileChooser(string[] uris)
        {
            string joined = (uris == null || uris.Length == 0) ? "" : string.Join(PayloadSeparator.ToString(), uris);
            if (_bridge != null) _bridge.Call("respondFileChooser", joined);
        }

        internal void HandleRequestBlocked(string url)
        {
            OnRequestBlocked?.Invoke(url);
        }

        internal void HandleNavigationRequest(string url)
        {
            OnNavigationRequest?.Invoke(url ?? "");
        }

        internal void HandleScroll(string payload)
        {
            string[] p = payload.Split(PayloadSeparator);
            int.TryParse(p.Length > 0 ? p[0] : "", out int y);
            int.TryParse(p.Length > 1 ? p[1] : "", out int max);
            ScrollY = y;
            MaxScrollY = max;
            OnScrollChanged?.Invoke(y, max);
        }

        internal void HandleFindResult(string payload)
        {
            string[] p = payload.Split(PayloadSeparator);
            int.TryParse(p.Length > 0 ? p[0] : "", out int ordinal); // 0-based, -1 if none
            int.TryParse(p.Length > 1 ? p[1] : "", out int total);
            int active = total > 0 ? ordinal + 1 : 0; // present 1-based
            OnFindResult?.Invoke(active, total);
        }

        internal void HandleTextSelected(string text)
        {
            OnTextSelected?.Invoke(text ?? "");
        }

        internal void HandleContextMenu(string payload)
        {
            string[] p = payload.Split(PayloadSeparator);
            string kindStr = p.Length > 0 ? p[0] : "";
            string linkUrl = p.Length > 1 ? p[1] : "";
            string imageUrl = p.Length > 2 ? p[2] : "";
            ContextMenuKind kind;
            switch (kindStr)
            {
                case "link": kind = ContextMenuKind.Link; break;
                case "image": kind = ContextMenuKind.Image; break;
                case "image_link": kind = ContextMenuKind.ImageLink; break;
                case "email": kind = ContextMenuKind.Email; break;
                case "phone": kind = ContextMenuKind.Phone; break;
                case "geo": kind = ContextMenuKind.Geo; break;
                default: kind = ContextMenuKind.Unknown; break;
            }
            OnContextMenu?.Invoke(new ContextMenuRequest(kind, linkUrl, imageUrl));
        }

        internal void HandleFavicon(string pngBase64)
        {
            try
            {
                byte[] png = Convert.FromBase64String(pngBase64);
                if (_favicon == null) { _favicon = new Texture2D(2, 2) { name = "OpenWebView_Favicon_" + UniqueId() }; }
                if (_favicon.LoadImage(png)) OnFaviconChanged?.Invoke(_favicon); // resizes the texture to the PNG
            }
            catch (Exception e) { Debug.LogWarning("[OpenWebView] favicon decode failed: " + e.Message); }
        }

        internal void HandleJsResult(string payload)
        {
            int sep = payload.IndexOf(PayloadSeparator);
            if (sep < 0) return;
            if (!int.TryParse(payload.Substring(0, sep), out int id)) return;
            string value = payload.Substring(sep + 1);
            if (_jsCallbacks.TryGetValue(id, out var cb))
            {
                _jsCallbacks.Remove(id);
                cb?.Invoke(value);
            }
        }

        // ---------------------------------------------------------------- Internals

        void CreatePlaceholderTexture()
        {
            if (_texture != null) Destroy(_texture);
            _texture = new Texture2D(_width, _height, TextureFormat.RGBA32, _useMipmaps)
            {
                name = "OpenWebView_" + UniqueId(),
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                // Aniso is inert without a mip chain, so it rides on the same switch.
                anisoLevel = _useMipmaps ? PanelAnisoLevel : 1
            };
            // Fill with opaque dark grey so the panel is visible before the first frame arrives.
            var fill = _texture.GetRawTextureData<Color32>();
            var placeholder = new Color32(32, 32, 36, 255);
            for (int i = 0; i < fill.Length; i++) fill[i] = placeholder;
            _texture.Apply(_useMipmaps, false);
        }

        // Upload one captured frame into the panel texture. A mipmapped texture cannot be filled with
        // LoadRawTextureData here: that path wants data for every level, and the native capture only
        // ever holds level 0. Write level 0 on its own and let Apply rebuild the pyramid from it.
        internal static void UploadFrame(Texture2D texture, IntPtr source, int bytes, bool mipmaps)
        {
            if (mipmaps)
            {
                unsafe
                {
                    var level0 = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<byte>(
                        (void*)source, bytes, Allocator.None);
#if ENABLE_UNITY_COLLECTIONS_CHECKS
                    NativeArrayUnsafeUtility.SetAtomicSafetyHandle(ref level0,
                        AtomicSafetyHandle.GetTempUnsafePtrSliceHandle());
#endif
                    texture.SetPixelData(level0, 0);
                }
            }
            else
            {
                texture.LoadRawTextureData(source, bytes);
            }
            texture.Apply(mipmaps, false);
        }

        void CreateNativeBridge()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            // Tier B B0: confirm the native render plugin (.so) loads and is callable. Harmless for
            // Tier A (the result isn't used yet); it just verifies the toolchain/load path on device.
            OpenWebViewNativePlugin.Probe();
            OpenWebViewNativePlugin.LogVulkanStatus();
            // Tier B: only take the activity + GPU path if this device actually supports it
            // (Vulkan + AHardwareBuffer import). Otherwise fall back to Tier A (Presentation + software).
            _gpuCompositingActive = _useGpuCompositing && OpenWebViewNativePlugin.CanUseGpuPath();
            if (_useGpuCompositing && !_gpuCompositingActive)
                Debug.LogWarning("[OpenWebView] GPU compositing requested but the GPU path is unsupported "
                    + "here — falling back to Tier A (Presentation + software).");
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    _bridge = new AndroidJavaObject(BridgeClass, activity, _receiverName);
                    _bridge.Call("create", _width, _height, Mathf.Max(1, _captureHz), Mathf.Max(0, _webViewDpi), _gpuCompositingActive);
                    _nativeHandle = _bridge.Call<long>("getNativeHandle"); // per-panel native import instance (0 for Tier A)
                    if (!_gpuCompositingActive) FetchFrameBuffers(); // Tier A only; Tier B has no software buffers
                    // Tier B: configure the render-thread event used to free resize-retired VkImages
                    // (queue access + outside a render pass), so SetResolution can drain them safely.
                    if (_gpuCompositingActive)
                        OpenWebViewNativePlugin.ConfigureRenderEvent(OpenWebViewNativePlugin.RenderEventFreeRetired);
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[OpenWebView] Failed to create native bridge: " + e);
                _bridge = null;
            }
#else
            // No native WebView off-device; placeholder texture stays.
            _bridge = null;
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        // Cache the native addresses of the bridge's direct frame buffers once (they're stable for
        // the buffers' lifetime). Re-fetch after a resolution change reallocates them.
        void FetchFrameBuffers()
        {
            _frameBufferAddrs = null;
            if (_bridge == null) return;
            try
            {
                _frameBytes = _bridge.Call<int>("getFrameBytes");
                int count = _bridge.Call<int>("getBufferCount");
                var addrs = new IntPtr[count];
                for (int i = 0; i < count; i++)
                {
                    using (var jb = _bridge.Call<AndroidJavaObject>("getBuffer", i))
                    {
                        if (jb == null) { addrs[i] = IntPtr.Zero; continue; }
                        // GetDirectBufferAddress returns sbyte* — cast to IntPtr in an unsafe context.
                        unsafe { addrs[i] = (IntPtr)(void*)AndroidJNI.GetDirectBufferAddress(jb.GetRawObject()); }
                    }
                }
                _frameBufferAddrs = addrs;
            }
            catch (Exception e)
            {
                Debug.LogError("[OpenWebView] FetchFrameBuffers failed: " + e);
                _frameBufferAddrs = null;
            }
        }
#endif

        void PumpFrame()
        {
            if (_bridge == null) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (_gpuCompositingActive)
            {
                // After a resize, free the retired old-size VkImages on the render thread (safe there;
                // freeing them on the UI thread races Unity's sampling). Cheap no-op once drained.
                if (_freeRetiredFrames > 0)
                {
                    OpenWebViewNativePlugin.IssueRenderEvent(OpenWebViewNativePlugin.RenderEventFreeRetired);
                    _freeRetiredFrames--;
                }

                // Tier B: display the imported AHardwareBuffer VkImage directly (zero-copy GPU path).
                // The Java side renders the WebView into AHBs and imports each as a VkImage; we just
                // point our texture at the current one. WebViewPanel's material flips V, so the
                // (top-down Android) buffer shows upright on the panel.
                IntPtr img = OpenWebViewNativePlugin.GetCurrentImagePtr(_nativeHandle);
                if (img != IntPtr.Zero)
                {
                    if (!_externalTextureActive)
                    {
                        if (_texture != null) Destroy(_texture);
                        // No mip chain here: the imported hardware buffer has a single level, and
                        // CreateExternalTexture's flag asserts the native texture's levels rather than
                        // generating them (ADR-0004). Tier A is the mipmapped path.
                        _texture = Texture2D.CreateExternalTexture(_width, _height, TextureFormat.RGBA32, false, true, img);
                        _texture.name = "OpenWebView_External_" + UniqueId();
                        _texture.wrapMode = TextureWrapMode.Clamp;
                        _texture.filterMode = FilterMode.Bilinear;
                        _externalTextureActive = true;
                        Debug.Log("[OpenWebView] Tier B: panel now displaying the imported external texture (GPU path)");
                    }
                    else
                    {
                        _texture.UpdateExternalTexture(img);
                    }
                }
                return; // Tier B path owns the texture; skip the software upload.
            }
            int idx;
            try { idx = _bridge.Call<int>("acquireReadIndex"); }
            catch (Exception e) { Debug.LogWarning("[OpenWebView] acquireReadIndex failed: " + e.Message); return; }
            if (idx < 0 || _frameBufferAddrs == null || idx >= _frameBufferAddrs.Length) return;
            IntPtr addr = _frameBufferAddrs[idx];
            if (addr == IntPtr.Zero || _frameBytes != _width * _height * 4) return;
            // Straight from the native direct buffer into the texture — no managed allocation — and a
            // fresh pyramid each time, since every captured frame changes the page (ADR-0004).
            UploadFrame(_texture, addr, _frameBytes, _useMipmaps);
#endif
        }

        static string DecodeJsString(string jsonEncoded)
        {
            // evaluateJavascript returns JSON-encoded values, e.g. a string comes back as "\"hello\"".
            if (string.IsNullOrEmpty(jsonEncoded) || jsonEncoded == "null") return string.Empty;
            string s = jsonEncoded;
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"')
            {
                s = s.Substring(1, s.Length - 2);
                s = s.Replace("\\\"", "\"").Replace("\\n", "\n").Replace("\\r", "\r")
                     .Replace("\\t", "\t").Replace("\\/", "/").Replace("\\\\", "\\");
            }
            return s;
        }
    }

    /// <summary>Kind of JavaScript dialog the page raised.</summary>
    public enum JsDialogKind { Alert, Confirm, Prompt }

    /// <summary>What kind of page element the pointer is over (see <see cref="OpenWebView.OnHoverChanged"/>).</summary>
    public enum WebHoverKind
    {
        /// <summary>Nothing actionable under the pointer, or the pointer left the panel.</summary>
        None,
        /// <summary>An element that navigates when activated; the href arrives as the event's string arg.</summary>
        Link,
        /// <summary>An element that acts in place when activated (button, select, checkbox, menu item, …).</summary>
        Control,
        /// <summary>An element that accepts text entry (textarea, contenteditable, text-like input).</summary>
        EditableField,
        /// <summary>An embedded document (e.g. a cross-origin iframe): interactive, contents not classified.</summary>
        Frame
    }

    /// <summary>
    /// A pending JavaScript dialog (<c>alert</c>/<c>confirm</c>/<c>prompt</c>). The page's JS is BLOCKED
    /// until you respond, so call <see cref="Accept"/> or <see cref="Cancel"/> exactly once (extra calls
    /// are ignored) — show your own in-VR dialog and respond from it.
    /// </summary>
    public sealed class JsDialogRequest
    {
        /// <summary>Which dialog this is.</summary>
        public JsDialogKind Kind { get; }
        /// <summary>The dialog's message text.</summary>
        public string Message { get; }
        /// <summary>The prompt's default text (empty for alert/confirm).</summary>
        public string DefaultValue { get; }

        readonly OpenWebView _owner;
        bool _answered;

        internal JsDialogRequest(OpenWebView owner, JsDialogKind kind, string message, string defaultValue)
        {
            _owner = owner; Kind = kind; Message = message ?? ""; DefaultValue = defaultValue ?? "";
        }

        /// <summary>Dismiss with OK (confirm → true). For a prompt, pass the entered text.</summary>
        public void Accept(string promptText = null)
        {
            if (_answered) return;
            _answered = true;
            _owner.RespondJsDialog(true, promptText);
        }

        /// <summary>Dismiss with Cancel (confirm → false; prompt → null). Also dismisses an alert.</summary>
        public void Cancel()
        {
            if (_answered) return;
            _answered = true;
            _owner.RespondJsDialog(false, null);
        }
    }

    /// <summary>
    /// Describes a download the page initiated. This is informational — the package does not fetch
    /// or store anything; the consuming app performs the download (e.g. via UnityWebRequest or
    /// Android's DownloadManager) using these fields.
    /// </summary>
    public readonly struct DownloadRequest
    {
        /// <summary>The download URL. May be <c>blob:</c>/<c>data:</c> (not re-fetchable by URL).</summary>
        public string Url { get; }
        /// <summary>Server-reported MIME type (may be empty or generic, e.g. <c>application/octet-stream</c>).</summary>
        public string MimeType { get; }
        /// <summary>Content length in bytes, or <c>-1</c>/<c>0</c> if unknown.</summary>
        public long ContentLength { get; }
        /// <summary>A suggested filename (from <c>Content-Disposition</c>/URL/MIME), or empty.</summary>
        public string Filename { get; }
        /// <summary>The user-agent that should be used to fetch the URL (matches the WebView's).</summary>
        public string UserAgent { get; }

        internal DownloadRequest(string url, string mimeType, long contentLength, string filename, string userAgent)
        {
            Url = url ?? ""; MimeType = mimeType ?? ""; ContentLength = contentLength;
            Filename = filename ?? ""; UserAgent = userAgent ?? "";
        }
    }

    /// <summary>What a page is asking permission for. A single request may combine several (e.g. a
    /// video call asks for <c>Camera | Microphone</c>).</summary>
    [Flags]
    public enum WebPermissionKind { None = 0, Camera = 1, Microphone = 2, Geolocation = 4 }

    /// <summary>
    /// A pending permission prompt the page raised (camera/mic via <c>getUserMedia</c>, or geolocation).
    /// The page's request is unresolved until you call <see cref="Grant"/> or <see cref="Cancel"/> exactly
    /// once (extra calls are ignored) — show your own in-VR prompt and respond from it. Granting only
    /// takes effect if the app also holds the matching Android runtime permission.
    /// </summary>
    public sealed class PermissionRequest
    {
        /// <summary>What's being requested (may combine flags).</summary>
        public WebPermissionKind Kinds { get; }
        /// <summary>The requesting page's origin (e.g. <c>https://example.com</c>), or empty.</summary>
        public string Origin { get; }

        readonly OpenWebView _owner;
        bool _answered;

        internal PermissionRequest(OpenWebView owner, WebPermissionKind kinds, string origin)
        {
            _owner = owner; Kinds = kinds; Origin = origin ?? "";
        }

        /// <summary>Allow the request (grants exactly what was asked for).</summary>
        public void Grant()
        {
            if (_answered) return;
            _answered = true;
            _owner.RespondPermission(true);
        }

        /// <summary>Deny the request.</summary>
        public void Cancel()
        {
            if (_answered) return;
            _answered = true;
            _owner.RespondPermission(false);
        }
    }

    /// <summary>Why a certificate was rejected (Android <c>SslError.getPrimaryError()</c>). A cert may
    /// have several problems; this is the primary one.</summary>
    public enum SslErrorKind
    {
        // Values MUST match android.net.http.SslError's SSL_* constants.
        /// <summary>The certificate is not yet valid.</summary>
        NotYetValid = 0,
        /// <summary>The certificate has expired.</summary>
        Expired = 1,
        /// <summary>The certificate's hostname doesn't match the site.</summary>
        IdMismatch = 2,
        /// <summary>The certificate authority is not trusted (e.g. self-signed).</summary>
        Untrusted = 3,
        /// <summary>The certificate's date is invalid.</summary>
        DateInvalid = 4,
        /// <summary>A generic / otherwise-invalid certificate error.</summary>
        Invalid = 5
    }

    /// <summary>
    /// A paused page load that hit an SSL certificate error. The load stays paused until you call
    /// <see cref="Proceed"/> or <see cref="Cancel"/> exactly once. Proceeding ignores an untrusted
    /// certificate — show a clear in-VR warning first.
    /// </summary>
    public sealed class SslErrorRequest
    {
        /// <summary>The primary reason the certificate was rejected.</summary>
        public SslErrorKind Kind { get; }
        /// <summary>The URL whose certificate failed.</summary>
        public string Url { get; }

        readonly OpenWebView _owner;
        bool _answered;

        internal SslErrorRequest(OpenWebView owner, SslErrorKind kind, string url)
        {
            _owner = owner; Kind = kind; Url = url ?? "";
        }

        /// <summary>Ignore the certificate error and continue loading (use sparingly).</summary>
        public void Proceed()
        {
            if (_answered) return;
            _answered = true;
            _owner.RespondSslError(true);
        }

        /// <summary>Cancel the load (the safe default).</summary>
        public void Cancel()
        {
            if (_answered) return;
            _answered = true;
            _owner.RespondSslError(false);
        }
    }

    /// <summary>
    /// A pending HTTP authentication challenge (401 Basic/Digest). The load is paused until you call
    /// <see cref="Proceed"/> with credentials or <see cref="Cancel"/> exactly once.
    /// </summary>
    public sealed class HttpAuthRequest
    {
        /// <summary>The host requesting authentication.</summary>
        public string Host { get; }
        /// <summary>The authentication realm (the server's prompt label), or empty.</summary>
        public string Realm { get; }

        readonly OpenWebView _owner;
        bool _answered;

        internal HttpAuthRequest(OpenWebView owner, string host, string realm)
        {
            _owner = owner; Host = host ?? ""; Realm = realm ?? "";
        }

        /// <summary>Submit credentials and continue the load.</summary>
        public void Proceed(string username, string password)
        {
            if (_answered) return;
            _answered = true;
            _owner.RespondHttpAuth(true, username, password);
        }

        /// <summary>Cancel authentication (the load fails).</summary>
        public void Cancel()
        {
            if (_answered) return;
            _answered = true;
            _owner.RespondHttpAuth(false, null, null);
        }
    }

    /// <summary>
    /// A pending <c>&lt;input type=file&gt;</c> picker. The page's input stays open until you call
    /// <see cref="Respond"/> with the chosen file URI(s) or <see cref="Cancel"/> exactly once. Provide
    /// <c>file://</c> or <c>content://</c> URIs this app can read (e.g. via a FileProvider).
    /// </summary>
    public sealed class FileChooserRequest
    {
        /// <summary>The accepted MIME types / extensions the input asked for (may be empty = any).</summary>
        public string[] AcceptTypes { get; }
        /// <summary>True if the input allows selecting multiple files (<c>multiple</c> attribute).</summary>
        public bool AllowMultiple { get; }
        /// <summary>The picker title the page supplied, or empty.</summary>
        public string Title { get; }

        readonly OpenWebView _owner;
        bool _answered;

        internal FileChooserRequest(OpenWebView owner, string[] acceptTypes, bool allowMultiple, string title)
        {
            _owner = owner; AcceptTypes = acceptTypes ?? Array.Empty<string>();
            AllowMultiple = allowMultiple; Title = title ?? "";
        }

        /// <summary>Supply the chosen file URI(s) to the page's input. Pass none (or call
        /// <see cref="Cancel"/>) to choose nothing.</summary>
        public void Respond(params string[] uris)
        {
            if (_answered) return;
            _answered = true;
            _owner.RespondFileChooser(uris);
        }

        /// <summary>Cancel the picker (the input keeps its previous value, if any).</summary>
        public void Cancel()
        {
            if (_answered) return;
            _answered = true;
            _owner.RespondFileChooser(null);
        }
    }

    /// <summary>What a <see cref="ContextMenuRequest"/> long-press landed on.</summary>
    public enum ContextMenuKind
    {
        /// <summary>An unrecognized target (no menu usually needed).</summary>
        Unknown,
        /// <summary>A hyperlink — <see cref="ContextMenuRequest.LinkUrl"/> is the href.</summary>
        Link,
        /// <summary>An image — <see cref="ContextMenuRequest.ImageUrl"/> is the src.</summary>
        Image,
        /// <summary>An image wrapped in a link — both <see cref="ContextMenuRequest.LinkUrl"/> and
        /// <see cref="ContextMenuRequest.ImageUrl"/> are set.</summary>
        ImageLink,
        /// <summary>A <c>mailto:</c> address — in <see cref="ContextMenuRequest.LinkUrl"/>.</summary>
        Email,
        /// <summary>A telephone number — in <see cref="ContextMenuRequest.LinkUrl"/>.</summary>
        Phone,
        /// <summary>A geo location — in <see cref="ContextMenuRequest.LinkUrl"/>.</summary>
        Geo
    }

    /// <summary>
    /// A long-press hit-test target (link/image), surfaced via <see cref="OpenWebView.OnContextMenu"/> so
    /// the app can render its own in-VR context menu. Read-only: act on it with the panel's own methods
    /// (e.g. <see cref="OpenWebView.LoadUrl"/>, <see cref="OpenWebView.CopyToClipboard"/>).
    /// </summary>
    public sealed class ContextMenuRequest
    {
        /// <summary>What was long-pressed (link, image, …).</summary>
        public ContextMenuKind Kind { get; }
        /// <summary>The link/email/phone/geo URL, or empty if the target isn't a link.</summary>
        public string LinkUrl { get; }
        /// <summary>The image src URL, or empty if the target isn't an image.</summary>
        public string ImageUrl { get; }

        internal ContextMenuRequest(ContextMenuKind kind, string linkUrl, string imageUrl)
        {
            Kind = kind; LinkUrl = linkUrl ?? ""; ImageUrl = imageUrl ?? "";
        }
    }

    /// <summary>
    /// A main-frame load error (<see cref="OpenWebView.OnLoadError"/>). Branch on the typed fields rather
    /// than parsing a string: an HTTP status (<see cref="IsHttp"/>) means the server returned a body — the
    /// WebView is rendering the site's own 404/error page or an auth challenge, which is <b>not</b> a
    /// navigation failure — whereas a <c>net::ERR_*</c> code is a real failure that warrants a connectivity
    /// error page.
    /// </summary>
    public sealed class WebLoadError
    {
        /// <summary>True if the server returned an HTTP error status (<see cref="Code"/> is that status);
        /// false if this is a network/WebView failure (<see cref="Code"/> is a <c>net::ERR_*</c> code).</summary>
        public bool IsHttp { get; }
        /// <summary>The HTTP status (when <see cref="IsHttp"/>) or the Android WebView error code (else).</summary>
        public int Code { get; }
        /// <summary>The HTTP status code, or 0 if this isn't an HTTP error.</summary>
        public int HttpStatus => IsHttp ? Code : 0;
        /// <summary>The network/WebView error code (e.g. -2 = name not resolved), or 0 if this is HTTP.</summary>
        public int NetErrorCode => IsHttp ? 0 : Code;
        /// <summary>The URL that errored.</summary>
        public string Url { get; }
        /// <summary>True if the error was for the main frame (sub-resource errors aren't surfaced).</summary>
        public bool IsMainFrame { get; }
        /// <summary>Human-readable reason (HTTP reason phrase or the net error description).</summary>
        public string Description { get; }
        /// <summary>The legacy formatted message (matches the old <see cref="OpenWebView.OnError"/> string).</summary>
        public string Message => IsHttp ? $"HTTP {Code} ({Url})" : $"ERR {Code}: {Description} ({Url})";

        internal WebLoadError(bool isHttp, int code, string url, bool isMainFrame, string description)
        {
            IsHttp = isHttp; Code = code; Url = url ?? ""; IsMainFrame = isMainFrame; Description = description ?? "";
        }
    }
}
