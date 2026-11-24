using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenWebViewKit;
using UnityEditor;
using UnityEngine;

namespace XRWebview.Tests
{
    public class BrowserPanelBackendSwitchTests
    {
        sealed class FakeHeadsetWebView : IHeadsetWebView
        {
            public readonly List<string> Calls = new List<string>();
            public Texture Texture { get; set; }
            public bool IsReady { get; set; } = true;
            public bool CanGoBack { get; set; }
            public bool CanGoForward { get; set; }
            public int WebViewDpi { get; set; } = OpenWebViewBackend.DefaultDpi;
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
            public void PointerDown(Vector2 uv) { }
            public void PointerMove(Vector2 uv) { }
            public void PointerUp(Vector2 uv) { }
            public void Hover(Vector2 uv) { }
            public void HoverExit(Vector2 uv) { }
            public void Scroll(Vector2 delta, Vector2 atUv) { }
            public void SendText(string text) { }
            public void SendKey(int androidKeyCode) { }
            public void Dispose() => Disposed = true;

            public void RaiseUrlChanged(string url) => OnUrlChanged?.Invoke(url);
        }

        FakeCdpServer server;
        GameObject go;
        BrowserPanel panel;
        List<FakeHeadsetWebView> createdWebViews;

        [SetUp]
        public void SetUp()
        {
            server = new FakeCdpServer("page");
            createdWebViews = new List<FakeHeadsetWebView>();
            BrowserPanel.HeadsetPlatformOverride = null;
            BrowserPanel.HeadsetWebViewFactory = _ =>
            {
                var fake = new FakeHeadsetWebView();
                createdWebViews.Add(fake);
                return fake;
            };

            go = new GameObject("Panel");
            panel = go.AddComponent<BrowserPanel>();
            var so = new SerializedObject(panel);
            so.FindProperty("useEditorChrome").boolValue = false;
            so.FindProperty("endpoint").stringValue = server.Endpoint;
            so.FindProperty("startUrl").stringValue = "https://example.com/start";
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        [TearDown]
        public void TearDown()
        {
            panel.Disconnect();
            UnityEngine.Object.DestroyImmediate(go);
            server.Dispose();
            BrowserPanel.HeadsetPlatformOverride = null;
            BrowserPanel.HeadsetWebViewFactory = null;
        }

        void StartBackend()
        {
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            Task starting;
            try { starting = panel.StartBackendAsync(); }
            finally { SynchronizationContext.SetSynchronizationContext(context); }
            if (!starting.Wait(5000)) Assert.Fail("Timed out starting backend");
        }

        [Test]
        public void Prefab_HasRemoteBrowserFalseByDefault()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/de.haw-kiel.de.xrwebview/Panel/BrowserPanel.prefab");
            Assert.IsNotNull(prefab);
            var prefabPanel = prefab.GetComponent<BrowserPanel>();
            Assert.IsNotNull(prefabPanel);
            Assert.IsFalse(prefabPanel.RemoteBrowser);
            var prop = new SerializedObject(prefabPanel).FindProperty("remoteBrowser");
            Assert.IsNotNull(prop);
            Assert.IsFalse(prop.boolValue);
        }

        [Test]
        public void OnHeadset_DefaultRemoteBrowserFalse_StartsOpenWebViewBackendAtViewportAndStartUrl()
        {
            BrowserPanel.HeadsetPlatformOverride = true;
            Assert.IsFalse(panel.RemoteBrowser);

            StartBackend();

            Assert.IsInstanceOf<OpenWebViewBackend>(panel.Backend);
            Assert.AreEqual(1, createdWebViews.Count);
            CollectionAssert.AreEqual(
                new[] { "resolution 1280x720@250", "load https://example.com/start" },
                createdWebViews[0].Calls);
        }

        [Test]
        public void OnHeadset_RemoteBrowserTrue_StartsCdpBackend()
        {
            BrowserPanel.HeadsetPlatformOverride = true;
            panel.RemoteBrowser = true;

            StartBackend();

            Assert.IsInstanceOf<CdpBackend>(panel.Backend);
            Assert.AreEqual(0, createdWebViews.Count);
            var nav = server.WaitForMessage("Page.navigate");
            Assert.AreEqual("https://example.com/start", (string)nav.Params["url"]);
        }

        void ToggleRemoteBrowser(bool value)
        {
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            Task pending;
            try
            {
                panel.RemoteBrowser = value;
                pending = panel.PendingStart;
            }
            finally { SynchronizationContext.SetSynchronizationContext(context); }
            if (pending != null && !pending.Wait(5000)) Assert.Fail("Timed out switching backend");
        }

        void WaitPumped(Func<bool> condition)
        {
            var end = DateTime.UtcNow.AddSeconds(5);
            while (!condition())
            {
                if (DateTime.UtcNow > end) Assert.Fail("Condition not met after Pump");
                Thread.Sleep(10);
                panel.Pump();
            }
        }

        [Test]
        public void InEditor_RemoteBrowserFalse_StillStartsCdpBackend()
        {
            // No HeadsetPlatformOverride -> Editor behavior
            Assert.IsFalse(panel.RemoteBrowser);

            StartBackend();

            Assert.IsInstanceOf<CdpBackend>(panel.Backend);
            Assert.AreEqual(0, createdWebViews.Count);
            var nav = server.WaitForMessage("Page.navigate");
            Assert.AreEqual("https://example.com/start", (string)nav.Params["url"]);
        }

        [Test]
        public void TogglingRemoteBrowser_HeadsetToRemote_TearsDownHeadset_PreservesViewportAndCurrentUrl()
        {
            BrowserPanel.HeadsetPlatformOverride = true;
            StartBackend();
            var headsetView = createdWebViews[0];
            panel.SetSize(new Vector2(1.25f, 0.5625f)); // 1600 x 720
            headsetView.RaiseUrlChanged("https://example.com/article");

            ToggleRemoteBrowser(true);

            Assert.IsTrue(headsetView.Disposed, "previous Headset Browser backend must be disposed");
            Assert.IsInstanceOf<CdpBackend>(panel.Backend);
            var metrics = server.WaitForMessage("Emulation.setDeviceMetricsOverride");
            Assert.AreEqual(1600, (int)metrics.Params["width"]);
            Assert.AreEqual(720, (int)metrics.Params["height"]);
            var nav = server.WaitForMessage("Page.navigate");
            Assert.AreEqual("https://example.com/article", (string)nav.Params["url"]);
        }

        [Test]
        public void TogglingRemoteBrowser_RemoteToHeadset_TearsDownCdp_PreservesViewportAndCurrentUrl()
        {
            BrowserPanel.HeadsetPlatformOverride = true;
            panel.RemoteBrowser = true;
            StartBackend();
            var oldBackend = panel.Backend;
            panel.SetSize(0.675f); // 1536 x 864
            string observedUrl = null;
            panel.UrlChanged += u => observedUrl = u;
            server.EmitEvent("Target.targetInfoChanged", new JObject
            {
                ["targetInfo"] = new JObject { ["title"] = "Remote", ["url"] = "https://example.com/remote-page" },
            });
            WaitPumped(() => observedUrl == "https://example.com/remote-page");

            ToggleRemoteBrowser(false);

            Assert.IsFalse(oldBackend.IsConnected, "previous CdpBackend must be torn down");
            Assert.IsInstanceOf<OpenWebViewBackend>(panel.Backend);
            Assert.AreEqual(1, createdWebViews.Count);
            CollectionAssert.AreEqual(
                new[] { "resolution 1536x864@250", "load https://example.com/remote-page" },
                createdWebViews[0].Calls);
        }

        [Test]
        public void TogglingRemoteBrowser_BeforeAnyPageLoads_FallsBackToStartUrl()
        {
            BrowserPanel.HeadsetPlatformOverride = true;
            StartBackend();

            ToggleRemoteBrowser(true);

            var nav = server.WaitForMessage("Page.navigate");
            Assert.AreEqual("https://example.com/start", (string)nav.Params["url"]);
        }

        [Test]
        public void TogglingRemoteBrowser_InEditorWithoutHeadsetOverride_KeepsCdpBackend()
        {
            StartBackend();
            var initialBackend = panel.Backend;

            ToggleRemoteBrowser(true);

            Assert.AreSame(initialBackend, panel.Backend);
        }
    }
}
