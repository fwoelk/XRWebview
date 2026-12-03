using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenWebViewKit;
using UnityEngine;

namespace XRWebview
{
    /// <summary>Thin internal seam over <see cref="OpenWebView"/> so <see cref="OpenWebViewBackend"/> can be tested in EditMode.</summary>
    internal interface IHeadsetWebView : IDisposable
    {
        Texture Texture { get; }
        bool IsReady { get; }

        event Action<string> OnPageStarted;
        event Action OnPageLoaded;
        event Action<string> OnUrlChanged;
        event Action<string> OnTitleChanged;
        event Action<bool, bool> OnNavStateChanged;
        event Action<string> OnError;
        event Action<bool> OnInputFocusChanged;
        event Action<WebHoverKind, string> OnHoverChanged;

        void SetResolution(int width, int height, int dpi);
        void LoadUrl(string url);
        void Reload();
        void Back();
        void Forward();
        void PointerDown(Vector2 uv);
        void PointerMove(Vector2 uv);
        void PointerUp(Vector2 uv);
        void Hover(Vector2 uv);
        void HoverExit(Vector2 uv);
        void Scroll(Vector2 delta, Vector2 atUv);
        void SendText(string text);
        void SendKey(int androidKeyCode);

        /// <summary>Runs <paramref name="js"/> in the page; <paramref name="onResult"/> gets its JSON-encoded value (or null) on the main thread, and is never called once the view is destroyed.</summary>
        void ExecuteJavaScript(string js, Action<string> onResult);
    }

    internal sealed class OpenWebViewAdapter : IHeadsetWebView
    {
        readonly GameObject host;
        readonly OpenWebView view;

        public OpenWebViewAdapter(Transform parent)
        {
            host = new GameObject("HeadsetWebView");
            if (parent != null) host.transform.SetParent(parent, false);
            view = host.AddComponent<OpenWebView>();
        }

        public Texture Texture => view != null ? view.Texture : null;
        public bool IsReady => view != null && view.IsReady;

        public event Action<string> OnPageStarted { add => view.OnPageStarted += value; remove => view.OnPageStarted -= value; }
        public event Action OnPageLoaded { add => view.OnPageLoaded += value; remove => view.OnPageLoaded -= value; }
        public event Action<string> OnUrlChanged { add => view.OnUrlChanged += value; remove => view.OnUrlChanged -= value; }
        public event Action<string> OnTitleChanged { add => view.OnTitleChanged += value; remove => view.OnTitleChanged -= value; }
        public event Action<bool, bool> OnNavStateChanged { add => view.OnNavStateChanged += value; remove => view.OnNavStateChanged -= value; }
        public event Action<string> OnError { add => view.OnError += value; remove => view.OnError -= value; }
        public event Action<bool> OnInputFocusChanged { add => view.OnInputFocusChanged += value; remove => view.OnInputFocusChanged -= value; }
        public event Action<WebHoverKind, string> OnHoverChanged { add => view.OnHoverChanged += value; remove => view.OnHoverChanged -= value; }

        public void SetResolution(int width, int height, int dpi) => view.SetResolution(width, height, dpi);
        public void LoadUrl(string url) => view.LoadUrl(url);
        public void Reload() => view.Reload();
        public void Back() => view.Back();
        public void Forward() => view.Forward();
        public void PointerDown(Vector2 uv) => view.PointerDown(uv);
        public void PointerMove(Vector2 uv) => view.PointerMove(uv);
        public void PointerUp(Vector2 uv) => view.PointerUp(uv);
        public void Hover(Vector2 uv) => view.Hover(uv);
        public void HoverExit(Vector2 uv) => view.HoverExit(uv);
        public void Scroll(Vector2 delta, Vector2 atUv) => view.Scroll(delta, atUv);
        public void SendText(string text) => view.SendText(text);
        public void SendKey(int androidKeyCode) => view.SendKey(androidKeyCode);
        public void ExecuteJavaScript(string js, Action<string> onResult) => view.ExecuteJavaScript(js, onResult);

        public void Dispose()
        {
            if (host == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(host);
            else UnityEngine.Object.DestroyImmediate(host);
        }
    }

    /// <summary>
    /// Headset Browser Backend: wraps <see cref="OpenWebView"/> (GPU compositing by default, 250 dpi) behind <see cref="IBrowserBackend"/>.
    /// </summary>
    internal sealed class OpenWebViewBackend : IBrowserBackend
    {
        public const int DefaultDpi = 250;

        const int AndroidKeyCodeEnter = 66;
        const int AndroidKeyCodeBackspace = 67;
        const int AndroidKeyCodeTab = 61;

        readonly IHeadsetWebView webView;
        readonly HashSet<TaskCompletionSource<JToken>> pendingEvaluations = new HashSet<TaskCompletionSource<JToken>>();
        string pendingUrl;
        HoverTarget lastHover;
        bool disposed;

        public OpenWebViewBackend(Transform hostParent, BackendOptions options = null)
            : this(new OpenWebViewAdapter(hostParent), options)
        {
        }

        internal OpenWebViewBackend(IHeadsetWebView webView, BackendOptions options = null)
        {
            this.webView = webView ?? throw new ArgumentNullException(nameof(webView));
            var opts = options ?? new BackendOptions();
            this.webView.SetResolution(opts.ViewportWidth, opts.ViewportHeight, DefaultDpi);

            this.webView.OnPageStarted += HandlePageStarted;
            this.webView.OnPageLoaded += HandlePageLoaded;
            this.webView.OnUrlChanged += HandleUrlChanged;
            this.webView.OnTitleChanged += HandleTitleChanged;
            this.webView.OnNavStateChanged += HandleNavStateChanged;
            this.webView.OnError += HandleError;
            this.webView.OnInputFocusChanged += HandleInputFocusChanged;
            this.webView.OnHoverChanged += HandleHoverChanged;

            if (this.webView.IsReady) State = ConnectionState.Connected;
        }

        public Texture2D Texture => webView.Texture as Texture2D;
        public bool IsTextureTopDown => true;
        public bool IsConnected => State == ConnectionState.Connected && !disposed;
        public ConnectionState State { get; private set; } = ConnectionState.Connecting;
        public bool IsLoading { get; private set; }
        public bool CanGoBack { get; private set; }
        public bool CanGoForward { get; private set; }

        public event Action<ConnectionState> StateChanged;
        public event Action NavigationChanged;
        public event Action LoadingStarted;
        public event Action Loaded;
        public event Action<string> TitleChanged;
        public event Action<string> UrlChanged;
        public event Action<string> Error;
        public event Action<HoverTarget> HoverTargetChanged;
        public event Action<bool> EditableFocusChanged;
        public event Action FrameUpdated;

        public void SetViewport(int width, int height)
        {
            if (disposed) return;
            webView.SetResolution(width, height, DefaultDpi);
        }

        public void Navigate(string url)
        {
            if (disposed || string.IsNullOrEmpty(url)) return;
            if (IsConnected)
            {
                pendingUrl = null;
                webView.LoadUrl(url);
            }
            else
            {
                pendingUrl = url;
            }
        }

        public void Reload()
        {
            if (IsConnected) webView.Reload();
        }

        public void Back()
        {
            if (IsConnected) webView.Back();
        }

        public void Forward()
        {
            if (IsConnected) webView.Forward();
        }

        public void PointerMove(Vector2 uv)
        {
            if (!IsConnected) return;
            if (uv.x < 0f || uv.x > 1f || uv.y < 0f || uv.y > 1f) webView.HoverExit(uv);
            else webView.Hover(uv);
        }

        public void TouchDown(Vector2 uv)
        {
            if (IsConnected) webView.PointerDown(uv);
        }

        public void TouchMove(Vector2 uv)
        {
            if (IsConnected) webView.PointerMove(uv);
        }

        public void TouchUp(Vector2 uv)
        {
            if (IsConnected) webView.PointerUp(uv);
        }

        public void Scroll(Vector2 uv, Vector2 delta)
        {
            if (IsConnected) webView.Scroll(delta, uv);
        }

        public void InsertText(string text)
        {
            if (IsConnected && !string.IsNullOrEmpty(text)) webView.SendText(text);
        }

        public void Key(BrowserKey key)
        {
            if (!IsConnected) return;
            switch (key)
            {
                case BrowserKey.Enter: webView.SendKey(AndroidKeyCodeEnter); break;
                case BrowserKey.Backspace: webView.SendKey(AndroidKeyCodeBackspace); break;
                case BrowserKey.Tab: webView.SendKey(AndroidKeyCodeTab); break;
            }
        }

        public Task<JToken> EvaluateAsync(string js)
        {
            if (!IsConnected) return Task.FromResult<JToken>(null);
            var evaluation = new TaskCompletionSource<JToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            pendingEvaluations.Add(evaluation);
            webView.ExecuteJavaScript(js, json =>
            {
                pendingEvaluations.Remove(evaluation);
                JToken value = null;
                try { if (json != null) value = JToken.Parse(json); }
                catch (JsonException) { /* not a value: no answer */ }
                evaluation.TrySetResult(value);
            });
            return evaluation.Task;
        }

        public void Pump()
        {
            if (disposed) return;
            if (State != ConnectionState.Connected && webView.IsReady)
            {
                State = ConnectionState.Connected;
                StateChanged?.Invoke(ConnectionState.Connected);
                if (!string.IsNullOrEmpty(pendingUrl))
                {
                    var url = pendingUrl;
                    pendingUrl = null;
                    webView.LoadUrl(url);
                }
            }
            if (IsConnected && Texture != null) FrameUpdated?.Invoke();
        }

        void HandlePageStarted(string url)
        {
            IsLoading = true;
            LoadingStarted?.Invoke();
        }

        void HandlePageLoaded()
        {
            IsLoading = false;
            Loaded?.Invoke();
        }

        void HandleUrlChanged(string url) => UrlChanged?.Invoke(url);

        void HandleTitleChanged(string title) => TitleChanged?.Invoke(title);

        void HandleNavStateChanged(bool canGoBack, bool canGoForward)
        {
            if (CanGoBack == canGoBack && CanGoForward == canGoForward) return;
            CanGoBack = canGoBack;
            CanGoForward = canGoForward;
            NavigationChanged?.Invoke();
        }

        void HandleError(string message) => Error?.Invoke(message);

        void HandleInputFocusChanged(bool focused) => EditableFocusChanged?.Invoke(focused);

        void HandleHoverChanged(WebHoverKind kind, string url)
        {
            var next = MapHover(kind, url);
            if (next.Kind == lastHover.Kind && next.Link == lastHover.Link) return;
            lastHover = next;
            HoverTargetChanged?.Invoke(next);
        }

        static HoverTarget MapHover(WebHoverKind kind, string url)
        {
            switch (kind)
            {
                case WebHoverKind.Link: return new HoverTarget(HoverKind.Clickable, HoverTarget.SanitizeLink(url));
                case WebHoverKind.Control: return new HoverTarget(HoverKind.Clickable, null);
                case WebHoverKind.EditableField: return new HoverTarget(HoverKind.TextField, null);
                default: return HoverTarget.None;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            webView.OnPageStarted -= HandlePageStarted;
            webView.OnPageLoaded -= HandlePageLoaded;
            webView.OnUrlChanged -= HandleUrlChanged;
            webView.OnTitleChanged -= HandleTitleChanged;
            webView.OnNavStateChanged -= HandleNavStateChanged;
            webView.OnError -= HandleError;
            webView.OnInputFocusChanged -= HandleInputFocusChanged;
            webView.OnHoverChanged -= HandleHoverChanged;
            webView.Dispose();
            // The destroyed view never calls back.
            foreach (var evaluation in pendingEvaluations) evaluation.TrySetResult(null);
            pendingEvaluations.Clear();
        }
    }
}
