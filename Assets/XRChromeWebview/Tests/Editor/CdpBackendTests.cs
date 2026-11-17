using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace XRChromeWebview.Tests
{
    public class CdpBackendTests
    {
        FakeCdpServer server;
        CdpBackend backend;

        [TearDown]
        public void TearDown()
        {
            backend?.Dispose();
            server?.Dispose();
        }

        void Connect(params string[] targetTypes) => Connect(null, targetTypes);

        void Connect(BackendOptions options, params string[] targetTypes)
        {
            server = new FakeCdpServer(targetTypes);
            backend = new CdpBackend(server.Endpoint, options);
            Wait(backend.ConnectAsync());
        }

        static string Jpeg(int w, int h)
        {
            var t = new Texture2D(w, h);
            try { return Convert.ToBase64String(t.EncodeToJPG()); }
            finally { UnityEngine.Object.DestroyImmediate(t); }
        }

        void EmitFrame(int sessionId, int w, int h) =>
            server.EmitEvent("Page.screencastFrame", new JObject
            {
                ["data"] = Jpeg(w, h),
                ["metadata"] = new JObject(),
                ["sessionId"] = sessionId,
            });

        static void Wait(Task t)
        {
            if (!t.Wait(5000)) Assert.Fail("Timed out");
        }

        [Test]
        public void Connect_AttachesToFirstPageTarget_NotOtherTargets()
        {
            Connect("service_worker", "page", "page");

            var enable = server.WaitForMessage("Page.enable");
            Assert.AreEqual(server.PageWebSocketPath("page-1"), enable.Path);
            Assert.IsTrue(server.Messages.All(m => m.Path == enable.Path));
        }

        [Test]
        public void Connect_WithNoPage_CreatesOneAndAttachesToIt()
        {
            Connect("service_worker");

            var create = server.WaitForMessage("Target.createTarget");
            Assert.AreEqual("/devtools/browser/fake", create.Path);
            var enable = server.WaitForMessage("Page.enable");
            Assert.AreEqual(server.PageWebSocketPath("created-1"), enable.Path);
            Assert.AreEqual(1, server.Messages.Count(m => m.Method == "Target.createTarget"));
            Assert.IsTrue(server.Messages.All(m => m.Method == "Target.createTarget" || m.Path == enable.Path));
        }

        [Test]
        public void Navigate_SendsPageNavigateToTheAttachedPage()
        {
            Connect("page");

            backend.Navigate("https://example.com/");

            var nav = server.WaitForMessage("Page.navigate");
            Assert.AreEqual(server.PageWebSocketPath("page-0"), nav.Path);
            Assert.AreEqual("https://example.com/", (string)nav.Params["url"]);
        }

        [Test]
        public void Connect_InjectsHoverHighlightIntoNewDocumentsAndTheCurrentOne()
        {
            Connect("page");

            var add = server.WaitForMessage("Page.addScriptToEvaluateOnNewDocument");
            StringAssert.Contains("__xrHoverHighlight", (string)add.Params["source"]);
            var eval = server.WaitForMessage("Runtime.evaluate");
            StringAssert.Contains("__xrHoverHighlight", (string)eval.Params["expression"]);
        }

        [Test]
        public void Connect_SetsDefaultViewportAndStartsScreencast()
        {
            Connect("page");

            var vp = server.WaitForMessage("Emulation.setDeviceMetricsOverride");
            Assert.AreEqual(1280, (int)vp.Params["width"]);
            Assert.AreEqual(720, (int)vp.Params["height"]);
            Assert.AreEqual(1, (int)vp.Params["deviceScaleFactor"]);
            var sc = server.WaitForMessage("Page.startScreencast");
            Assert.AreEqual("jpeg", (string)sc.Params["format"]);
            Assert.AreEqual(70, (int)sc.Params["quality"]);
            Assert.AreEqual(1, (int)sc.Params["everyNthFrame"]);
            Assert.AreEqual(1280, (int)sc.Params["maxWidth"]);
            Assert.AreEqual(720, (int)sc.Params["maxHeight"]);
        }

        [Test]
        public void Connect_UsesConfiguredViewportAndQuality()
        {
            Connect(new BackendOptions { ViewportWidth = 800, ViewportHeight = 600, JpegQuality = 40 }, "page");

            var vp = server.WaitForMessage("Emulation.setDeviceMetricsOverride");
            Assert.AreEqual(800, (int)vp.Params["width"]);
            Assert.AreEqual(600, (int)vp.Params["height"]);
            var sc = server.WaitForMessage("Page.startScreencast");
            Assert.AreEqual(40, (int)sc.Params["quality"]);
            Assert.AreEqual(800, (int)sc.Params["maxWidth"]);
            Assert.AreEqual(600, (int)sc.Params["maxHeight"]);
        }

        [Test]
        public void Frame_UpdatesTextureOnPump()
        {
            Connect("page");

            EmitFrame(1, 64, 32);
            server.WaitForCount("Page.screencastFrameAck", 1);
            backend.Pump();

            Assert.AreEqual(64, backend.Texture.width);
            Assert.AreEqual(32, backend.Texture.height);
        }

        [Test]
        public void Frames_AreAckedWithOwnSessionId_AndOnlyNewestIsDecoded()
        {
            Connect("page");

            EmitFrame(7, 16, 16);
            EmitFrame(8, 32, 16);
            EmitFrame(9, 48, 24);
            server.WaitForCount("Page.screencastFrameAck", 3);
            backend.Pump();

            var acked = server.MessagesOf("Page.screencastFrameAck").Select(m => (int)m.Params["sessionId"]).ToList();
            CollectionAssert.AreEqual(new[] { 7, 8, 9 }, acked);
            Assert.AreEqual(48, backend.Texture.width);
            Assert.AreEqual(24, backend.Texture.height);
        }

        [Test]
        public void Reload_SendsPageReload()
        {
            Connect("page");

            backend.Reload();

            server.WaitForCount("Page.reload", 1);
        }

        void SetHistory(int currentIndex, params int[] entryIds) =>
            server.SetReply("Page.getNavigationHistory", new JObject
            {
                ["currentIndex"] = currentIndex,
                ["entries"] = new JArray(entryIds.Select(id => new JObject { ["id"] = id })),
            });

        [Test]
        public void Back_NavigatesToThePreviousHistoryEntry()
        {
            Connect("page");
            SetHistory(1, 10, 11, 12);

            backend.Back();

            server.WaitForCount("Page.navigateToHistoryEntry", 1);
            Assert.AreEqual(10, (int)server.MessagesOf("Page.navigateToHistoryEntry")[0].Params["entryId"]);
        }

        [Test]
        public void Forward_NavigatesToTheNextHistoryEntry()
        {
            Connect("page");
            SetHistory(1, 10, 11, 12);

            backend.Forward();

            server.WaitForCount("Page.navigateToHistoryEntry", 1);
            Assert.AreEqual(12, (int)server.MessagesOf("Page.navigateToHistoryEntry")[0].Params["entryId"]);
        }

        [Test]
        public void BackAtFirstEntry_AndForwardAtLastEntry_DoNothing()
        {
            Connect("page");
            SetHistory(0, 10);

            backend.Back();
            backend.Forward();

            server.WaitForCount("Page.getNavigationHistory", 2);
            Thread.Sleep(200);
            Assert.AreEqual(0, server.MessagesOf("Page.navigateToHistoryEntry").Count);
        }

        [Test]
        public void FrameStartedLoading_RaisesLoadingStartedOnPump_NotBefore()
        {
            Connect("page");
            int raised = 0;
            backend.LoadingStarted += () => raised++;

            server.EmitEvent("Page.frameStartedLoading", new JObject { ["frameId"] = "f" });
            Thread.Sleep(200);
            Assert.AreEqual(0, raised);
            WaitForPumped(() => raised == 1);
        }

        void WaitForPumped(Func<bool> condition)
        {
            var end = DateTime.UtcNow.AddSeconds(5);
            while (!condition())
            {
                if (DateTime.UtcNow > end) Assert.Fail("Condition not met after Pump");
                Thread.Sleep(10);
                backend.Pump();
            }
        }

        [Test]
        public void LoadEventFired_RaisesLoaded()
        {
            Connect("page");
            int raised = 0;
            backend.Loaded += () => raised++;

            server.EmitEvent("Page.loadEventFired", new JObject { ["timestamp"] = 1.0 });

            WaitForPumped(() => raised == 1);
        }

        [Test]
        public void TargetInfoChanged_RaisesTitleChangedAndUrlChanged()
        {
            Connect("page");
            var titles = new System.Collections.Generic.List<string>();
            var urls = new System.Collections.Generic.List<string>();
            backend.TitleChanged += titles.Add;
            backend.UrlChanged += urls.Add;

            server.EmitEvent("Target.targetInfoChanged", new JObject
            {
                ["targetInfo"] = new JObject { ["title"] = "Example", ["url"] = "https://example.com/" },
            });

            WaitForPumped(() => titles.Count == 1 && urls.Count == 1);
            Assert.AreEqual("Example", titles[0]);
            Assert.AreEqual("https://example.com/", urls[0]);
        }

        [Test]
        public void MainFrameNavigated_RaisesUrlChanged_SubframesDoNot()
        {
            Connect("page");
            var urls = new System.Collections.Generic.List<string>();
            backend.UrlChanged += urls.Add;

            server.EmitEvent("Page.frameNavigated", new JObject
            {
                ["frame"] = new JObject { ["id"] = "child", ["parentId"] = "main", ["url"] = "https://ads.example/" },
            });
            server.EmitEvent("Page.frameNavigated", new JObject
            {
                ["frame"] = new JObject { ["id"] = "main", ["url"] = "https://example.com/next" },
            });

            WaitForPumped(() => urls.Count >= 1);
            Thread.Sleep(100);
            backend.Pump();
            CollectionAssert.AreEqual(new[] { "https://example.com/next" }, urls);
        }

        [Test]
        public void DroppedSocket_RaisesErrorOnPump_AndDisconnects()
        {
            Connect("page");
            var errors = new System.Collections.Generic.List<string>();
            backend.Error += errors.Add;
            Assert.IsTrue(backend.IsConnected);

            server.DropConnections();

            WaitForPumped(() => errors.Count >= 1);
            Thread.Sleep(100);
            backend.Pump();
            Assert.AreEqual(1, errors.Count);
            Assert.IsNotEmpty(errors[0]);
            Assert.IsFalse(backend.IsConnected);
        }

        [Test]
        public void AfterDisconnect_CommandsFailFast()
        {
            Connect("page");
            server.DropConnections();
            WaitForPumped(() => !backend.IsConnected);

            Assert.Throws<InvalidOperationException>(() => backend.Navigate("https://example.com/"));
            Assert.Throws<InvalidOperationException>(() => backend.Reload());
            Assert.Throws<InvalidOperationException>(() => backend.Back());
            Assert.Throws<InvalidOperationException>(() => backend.Forward());
        }

        [Test]
        public void ThrowingEventHandler_DoesNotKillTheConnection_AndIsReported()
        {
            Connect("page");
            var errors = new System.Collections.Generic.List<string>();
            backend.Error += errors.Add;

            server.EmitEvent("Page.screencastFrame", new JObject { ["data"] = "!!not base64!!", ["sessionId"] = 1 });
            EmitFrame(2, 16, 16);

            server.WaitForCount("Page.screencastFrameAck", 1);
            WaitForPumped(() => errors.Count >= 1);
            Assert.IsTrue(backend.IsConnected);
            Assert.AreEqual(2, (int)server.MessagesOf("Page.screencastFrameAck")[0].Params["sessionId"]);
        }

        [Test]
        public void CdpErrorReply_RaisesErrorOnPump()
        {
            Connect("page");
            server.SetErrorReply("Page.reload", "boom");
            var errors = new System.Collections.Generic.List<string>();
            backend.Error += errors.Add;

            backend.Reload();

            WaitForPumped(() => errors.Count >= 1);
            StringAssert.Contains("boom", errors[0]);
        }

        [Test]
        public void NavigateErrorText_RaisesErrorOnPump()
        {
            Connect("page");
            server.SetReply("Page.navigate", new JObject { ["errorText"] = "net::ERR_NAME_NOT_RESOLVED" });
            var errors = new System.Collections.Generic.List<string>();
            backend.Error += errors.Add;

            backend.Navigate("https://nope.invalid/");

            WaitForPumped(() => errors.Count >= 1);
            StringAssert.Contains("ERR_NAME_NOT_RESOLVED", errors[0]);
        }

        [Test]
        public void SendAfterConnectionEnded_FailsInsteadOfHanging()
        {
            Connect("page");
            var client = new XRChromeWebview.Cdp.CdpClient();
            var closed = new ManualResetEventSlim();
            client.Closed += _ => closed.Set();
            Wait(client.ConnectAsync(new Uri(server.Endpoint.Replace("http://", "ws://") + server.PageWebSocketPath("page-0"))));
            server.DropConnections();
            Assert.IsTrue(closed.Wait(5000));

            var send = client.SendAsync("Page.enable");

            Assert.Throws<AggregateException>(() => send.Wait(2000)); // a hang would time out and return false instead
            client.Dispose();
        }

        [Test]
        public void Dispose_DoesNotRaiseError()
        {
            Connect("page");
            int errors = 0;
            backend.Error += _ => errors++;

            backend.Dispose();
            Thread.Sleep(200);
            backend.Pump();

            Assert.AreEqual(0, errors);
        }
    }
}
