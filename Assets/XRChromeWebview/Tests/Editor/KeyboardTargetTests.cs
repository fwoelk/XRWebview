using System.Linq;
using NUnit.Framework;

namespace XRChromeWebview.Tests
{
    public class KeyboardTargetTests
    {
        FakeCdpServer server;
        CdpBackend backend;

        [SetUp]
        public void SetUp()
        {
            server = new FakeCdpServer("page");
            backend = new CdpBackend(server.Endpoint, new BackendOptions());
            if (!backend.ConnectAsync().Wait(5000)) Assert.Fail("Timed out");
        }

        [TearDown]
        public void TearDown()
        {
            backend?.Dispose();
            server?.Dispose();
        }

        [Test]
        public void SubmitToAddress_NavigatesAndSendsNothingToThePage()
        {
            KeyboardSubmit.Submit(backend, "example.com", KeyboardTarget.Address);

            server.WaitForCount("Page.navigate", 1);
            Assert.AreEqual("https://example.com", (string)server.MessagesOf("Page.navigate").Single().Params["url"]);
            Assert.AreEqual(0, server.MessagesOf("Input.insertText").Count);
            Assert.AreEqual(0, server.MessagesOf("Input.dispatchKeyEvent").Count);
        }

        [Test]
        public void SubmitToAddress_WithPlainText_Searches()
        {
            KeyboardSubmit.Submit(backend, "unity xr", KeyboardTarget.Address);

            server.WaitForCount("Page.navigate", 1);
            Assert.AreEqual("https://duckduckgo.com/?q=unity%20xr", (string)server.MessagesOf("Page.navigate").Single().Params["url"]);
        }

        [Test]
        public void SubmitToAddress_WithEmptyText_DoesNothing()
        {
            KeyboardSubmit.Submit(backend, "  ", KeyboardTarget.Address);
            KeyboardSubmit.Submit(backend, "x", KeyboardTarget.Page); // barrier: earlier call is already processed by then

            server.WaitForCount("Input.dispatchKeyEvent", 2);
            Assert.AreEqual(0, server.MessagesOf("Page.navigate").Count);
        }

        [Test]
        public void Tracker_StartsOnThePage_GoesToAddressOnRequest_AndBackWhenLeaving()
        {
            var tracker = new KeyboardTargetTracker();
            Assert.AreEqual(KeyboardTarget.Page, tracker.Target);

            tracker.AddressRequested();
            Assert.AreEqual(KeyboardTarget.Address, tracker.Target);

            tracker.LeftAddress();
            Assert.AreEqual(KeyboardTarget.Page, tracker.Target);
        }
    }
}
