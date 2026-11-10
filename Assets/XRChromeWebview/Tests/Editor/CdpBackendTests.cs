using System;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;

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

        void Connect(params string[] targetTypes)
        {
            server = new FakeCdpServer(targetTypes);
            backend = new CdpBackend(server.Endpoint);
            Wait(backend.ConnectAsync());
        }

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
    }
}
