using System;
using System.Linq;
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
    }
}
