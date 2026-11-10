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
        public void Submit_InsertsTextThenPressesEnter()
        {
            KeyboardSubmit.Submit(backend, "hello world");

            server.WaitForCount("Input.dispatchKeyEvent", 2);
            var input = server.Messages.Where(m => m.Method == "Input.insertText" || m.Method == "Input.dispatchKeyEvent").ToList();
            Assert.AreEqual("Input.insertText", input[0].Method);
            Assert.AreEqual("hello world", (string)input[0].Params["text"]);
            Assert.AreEqual("Enter", (string)input[1].Params["key"]);
            Assert.AreEqual("keyDown", (string)input[1].Params["type"]);
        }

        [Test]
        public void Submit_StripsControlCharacters_ButStillPressesEnter()
        {
            KeyboardSubmit.Submit(backend, "a\tb\r\n");

            server.WaitForCount("Input.dispatchKeyEvent", 2);
            Assert.AreEqual("ab", (string)server.MessagesOf("Input.insertText").Single().Params["text"]);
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
