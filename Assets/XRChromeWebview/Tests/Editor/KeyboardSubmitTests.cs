using System.Linq;
using NUnit.Framework;

namespace XRChromeWebview.Tests
{
    public class KeyboardSubmitTests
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
        public void Submit_OnlyPressesEnter_BecauseTheTextWasTypedKeyByKey()
        {
            KeyboardSubmit.Submit(backend, "hello world");

            server.WaitForCount("Input.dispatchKeyEvent", 2);
            Assert.AreEqual(0, server.MessagesOf("Input.insertText").Count);
            var key = server.MessagesOf("Input.dispatchKeyEvent").First();
            Assert.AreEqual("Enter", (string)key.Params["key"]);
            Assert.AreEqual("keyDown", (string)key.Params["type"]);
        }

        [Test]
        public void Typing_SendsEachChangeAtOnce()
        {
            KeyboardTyping.Send(backend, "", "a");
            KeyboardTyping.Send(backend, "a", "ab");
            KeyboardTyping.Send(backend, "ab", "a");

            server.WaitForCount("Input.dispatchKeyEvent", 2);
            var inserted = server.MessagesOf("Input.insertText").Select(m => (string)m.Params["text"]).ToList();
            CollectionAssert.AreEqual(new[] { "a", "b" }, inserted);
            Assert.AreEqual("Backspace", (string)server.MessagesOf("Input.dispatchKeyEvent").First().Params["key"]);
        }

        [Test]
        public void Submit_WithEmptyText_OnlyPressesEnter()
        {
            KeyboardSubmit.Submit(backend, "");

            server.WaitForCount("Input.dispatchKeyEvent", 2);
            Assert.AreEqual(0, server.MessagesOf("Input.insertText").Count);
        }
    }
}
