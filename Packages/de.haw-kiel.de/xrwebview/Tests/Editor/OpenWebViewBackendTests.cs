using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenWebViewKit;
using UnityEngine;

namespace XRWebview.Tests
{
    public class OpenWebViewBackendTests
    {
        sealed class FakeHeadsetWebView : IHeadsetWebView
        {
            public readonly List<string> Calls = new List<string>();
            public Texture Texture { get; set; }
            public bool IsReady { get; set; }
            public bool CanGoBack { get; set; }
            public bool CanGoForward { get; set; }
            public int WebViewDpi { get; set; } = 250;
            public bool Disposed { get; private set; }

            public event Action<string> OnPageStarted;
            public event Action OnPageLoaded;
            public event Action<string> OnUrlChanged;
            public event Action<string> OnTitleChanged;
            public event Action<bool, bool> OnNavStateChanged;
            public event Action<string> OnError;
            public event Action<bool> OnInputFocusChanged;
            public event Action<WebHoverKind, string> OnHoverChanged;

            public void SetResolution(int width, int height, int dpi)
            {
                WebViewDpi = dpi;
                Calls.Add($"resolution {width}x{height}@{dpi}");
            }

            public void LoadUrl(string url) => Calls.Add($"load {url}");
            public void Reload() => Calls.Add("reload");
            public void Back() => Calls.Add("back");
            public void Forward() => Calls.Add("forward");
            public void PointerDown(Vector2 uv) => Calls.Add($"down {uv.x:0.##},{uv.y:0.##}");
            public void PointerMove(Vector2 uv) => Calls.Add($"move {uv.x:0.##},{uv.y:0.##}");
            public void PointerUp(Vector2 uv) => Calls.Add($"up {uv.x:0.##},{uv.y:0.##}");
            public void Hover(Vector2 uv) => Calls.Add($"hover {uv.x:0.##},{uv.y:0.##}");
            public void HoverExit(Vector2 uv) => Calls.Add($"hoverExit {uv.x:0.##},{uv.y:0.##}");
            public void Scroll(Vector2 delta, Vector2 atUv) => Calls.Add($"scroll delta={delta.x:0.##},{delta.y:0.##} at={atUv.x:0.##},{atUv.y:0.##}");
            public void SendText(string text) => Calls.Add($"text {text}");
            public void SendKey(int androidKeyCode) => Calls.Add($"key {androidKeyCode}");
            public void Dispose() => Disposed = true;

            public void RaisePageStarted(string url) => OnPageStarted?.Invoke(url);
            public void RaisePageLoaded() => OnPageLoaded?.Invoke();
            public void RaiseUrlChanged(string url) => OnUrlChanged?.Invoke(url);
            public void RaiseTitleChanged(string title) => OnTitleChanged?.Invoke(title);
            public void RaiseNavStateChanged(bool back, bool forward) { CanGoBack = back; CanGoForward = forward; OnNavStateChanged?.Invoke(back, forward); }
            public void RaiseError(string message) => OnError?.Invoke(message);
            public void RaiseInputFocusChanged(bool focused) => OnInputFocusChanged?.Invoke(focused);
            public void RaiseHoverChanged(WebHoverKind kind, string url) => OnHoverChanged?.Invoke(kind, url);
        }

        [Test]
        public void StartsAt250Dpi_TopDown_TransitionsToConnectedAndFlushesQueuedUrlOnceReady()
        {
            var fake = new FakeHeadsetWebView { IsReady = false };
            using var backend = new OpenWebViewBackend(fake, new BackendOptions { ViewportWidth = 1280, ViewportHeight = 720 });

            Assert.IsTrue(backend.IsTextureTopDown);
            Assert.AreEqual(ConnectionState.Connecting, backend.State);
            Assert.IsFalse(backend.IsConnected);
            CollectionAssert.AreEqual(new[] { "resolution 1280x720@250" }, fake.Calls);

            var states = new List<ConnectionState>();
            backend.StateChanged += states.Add;

            backend.Navigate("https://example.com/first");
            backend.Navigate("https://example.com/second");
            backend.Pump();
            Assert.AreEqual(ConnectionState.Connecting, backend.State);
            Assert.AreEqual(1, fake.Calls.Count, "Navigate must wait until IsReady");

            fake.IsReady = true;
            backend.Pump();

            Assert.AreEqual(ConnectionState.Connected, backend.State);
            Assert.IsTrue(backend.IsConnected);
            CollectionAssert.AreEqual(new[] { ConnectionState.Connected }, states);
            CollectionAssert.AreEqual(new[] { "resolution 1280x720@250", "load https://example.com/second" }, fake.Calls);
        }

        [Test]
        public void NavigationHistoryLoadingMetadataErrorAndViewport_FlowThroughBackend()
        {
            var fake = new FakeHeadsetWebView { IsReady = true };
            using var backend = new OpenWebViewBackend(fake);
            fake.Calls.Clear();

            var events = new List<string>();
            backend.LoadingStarted += () => events.Add("loadingStarted");
            backend.Loaded += () => events.Add("loaded");
            backend.TitleChanged += t => events.Add("title:" + t);
            backend.UrlChanged += u => events.Add("url:" + u);
            backend.NavigationChanged += () => events.Add($"nav:{backend.CanGoBack},{backend.CanGoForward}");
            backend.Error += e => events.Add("error:" + e);

            backend.Navigate("https://example.com/");
            backend.Reload();
            backend.Back();
            backend.Forward();
            backend.SetViewport(1600, 900);

            CollectionAssert.AreEqual(new[]
            {
                "load https://example.com/",
                "reload",
                "back",
                "forward",
                "resolution 1600x900@250",
            }, fake.Calls);

            fake.RaisePageStarted("https://example.com/");
            Assert.IsTrue(backend.IsLoading);
            fake.RaiseUrlChanged("https://example.com/");
            fake.RaiseTitleChanged("Example");
            fake.RaiseNavStateChanged(true, false);
            fake.RaiseNavStateChanged(true, false); // unchanged -> no duplicate event
            fake.RaisePageLoaded();
            Assert.IsFalse(backend.IsLoading);
            fake.RaiseError("net::ERR_NAME_NOT_RESOLVED");

            CollectionAssert.AreEqual(new[]
            {
                "loadingStarted",
                "url:https://example.com/",
                "title:Example",
                "nav:True,False",
                "loaded",
                "error:net::ERR_NAME_NOT_RESOLVED",
            }, events);
        }

        [Test]
        public void InputCommands_MapTouchHoverScrollTextAndAndroidKeyCodes()
        {
            var fake = new FakeHeadsetWebView { IsReady = true };
            using var backend = new OpenWebViewBackend(fake);
            fake.Calls.Clear();

            backend.TouchDown(new Vector2(0.25f, 0.75f));
            backend.TouchMove(new Vector2(0.3f, 0.7f));
            backend.TouchUp(new Vector2(0.3f, 0.7f));
            backend.PointerMove(new Vector2(0.5f, 0.5f));
            backend.PointerMove(PageTouchRouter.OffPage);
            backend.Scroll(new Vector2(0.4f, 0.6f), new Vector2(10f, -20f));
            backend.InsertText("hello");
            backend.Key(BrowserKey.Enter);
            backend.Key(BrowserKey.Backspace);
            backend.Key(BrowserKey.Tab);

            CollectionAssert.AreEqual(new[]
            {
                "down 0.25,0.75",
                "move 0.3,0.7",
                "up 0.3,0.7",
                "hover 0.5,0.5",
                "hoverExit -1,-1",
                "scroll delta=10,-20 at=0.4,0.6",
                "text hello",
                "key 66",
                "key 67",
                "key 61",
            }, fake.Calls);
        }

        [Test]
        public void FeedbackEvents_MapEditableFocusAndSanitizedHoverTargetsWithoutDuplicates()
        {
            var fake = new FakeHeadsetWebView { IsReady = true };
            using var backend = new OpenWebViewBackend(fake);

            var focuses = new List<bool>();
            var hovers = new List<HoverTarget>();
            backend.EditableFocusChanged += focuses.Add;
            backend.HoverTargetChanged += hovers.Add;

            fake.RaiseInputFocusChanged(true);
            fake.RaiseInputFocusChanged(false);
            CollectionAssert.AreEqual(new[] { true, false }, focuses);

            fake.RaiseHoverChanged(WebHoverKind.Link, "https://example.com/a");
            fake.RaiseHoverChanged(WebHoverKind.Link, "https://example.com/a"); // duplicate ignored
            fake.RaiseHoverChanged(WebHoverKind.Link, "javascript:alert(1)"); // unsafe scheme sanitized to null
            fake.RaiseHoverChanged(WebHoverKind.EditableField, null);
            fake.RaiseHoverChanged(WebHoverKind.Control, "https://ignored.example/");
            fake.RaiseHoverChanged(WebHoverKind.Frame, null);
            fake.RaiseHoverChanged(WebHoverKind.None, null); // same HoverTarget.None as Frame -> no duplicate

            Assert.AreEqual(5, hovers.Count);
            Assert.AreEqual(HoverKind.Clickable, hovers[0].Kind);
            Assert.AreEqual("https://example.com/a", hovers[0].Link);
            Assert.AreEqual(HoverKind.Clickable, hovers[1].Kind);
            Assert.IsNull(hovers[1].Link);
            Assert.AreEqual(HoverKind.TextField, hovers[2].Kind);
            Assert.IsNull(hovers[2].Link);
            Assert.AreEqual(HoverKind.Clickable, hovers[3].Kind);
            Assert.IsNull(hovers[3].Link);
            Assert.AreEqual(HoverKind.None, hovers[4].Kind);
            Assert.IsNull(hovers[4].Link);
        }

        [Test]
        public void TextureAndDispose_ExposeTextureAndUnsubscribeEvents()
        {
            var tex = new Texture2D(4, 4);
            try
            {
                var fake = new FakeHeadsetWebView { IsReady = true, Texture = tex };
                var backend = new OpenWebViewBackend(fake);

                int frames = 0;
                int titles = 0;
                backend.FrameUpdated += () => frames++;
                backend.TitleChanged += _ => titles++;

                Assert.AreSame(tex, backend.Texture);
                backend.Pump();
                Assert.AreEqual(1, frames);

                backend.Dispose();
                Assert.IsTrue(fake.Disposed);
                Assert.IsFalse(backend.IsConnected);

                fake.RaiseTitleChanged("After dispose");
                Assert.AreEqual(0, titles, "disposed backend must not forward events");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void RealOpenWebViewHost_Configures250DpiAndDestroysHostOnDispose()
        {
            var parent = new GameObject("PanelHost");
            try
            {
                var backend = new OpenWebViewBackend(parent.transform, new BackendOptions { ViewportWidth = 1024, ViewportHeight = 512 });
                var view = parent.GetComponentInChildren<OpenWebView>();
                Assert.IsNotNull(view);
                Assert.AreEqual(1024, view.Width);
                Assert.AreEqual(512, view.Height);
                Assert.AreEqual(250, view.WebViewDpi);

                backend.Dispose();
                Assert.IsNull(parent.GetComponentInChildren<OpenWebView>());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }
    }
}
