using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XRChromeWebview.Tests
{
    public class CdpBackendInputTests
    {
        FakeCdpServer server;
        CdpBackend backend;

        [SetUp]
        public void SetUp()
        {
            server = new FakeCdpServer("page");
            backend = new CdpBackend(server.Endpoint, new BackendOptions { ViewportWidth = 1000, ViewportHeight = 500 });
            if (!backend.ConnectAsync().Wait(5000)) Assert.Fail("Timed out");
        }

        [TearDown]
        public void TearDown()
        {
            backend?.Dispose();
            server?.Dispose();
        }

        [Test]
        public void PointerMove_MapsUvToViewportPixels_WithVFlipped()
        {
            backend.PointerMove(new Vector2(0.25f, 0.8f));

            var m = server.WaitForMessage("Input.dispatchMouseEvent");
            Assert.AreEqual("mouseMoved", (string)m.Params["type"]);
            Assert.AreEqual(250.0, (double)m.Params["x"], 0.01);
            Assert.AreEqual(100.0, (double)m.Params["y"], 0.01);
        }

        [Test]
        public void PointerMove_WhileButtonHeld_CarriesButtonsMask_AndNoneAfterRelease()
        {
            backend.PointerDown(new Vector2(0.5f, 0.5f), PointerButton.Left);
            backend.PointerDown(new Vector2(0.5f, 0.5f), PointerButton.Right);
            backend.PointerMove(new Vector2(0.6f, 0.5f));
            backend.PointerUp(new Vector2(0.6f, 0.5f), PointerButton.Left);
            backend.PointerUp(new Vector2(0.6f, 0.5f), PointerButton.Right);
            backend.PointerMove(new Vector2(0.7f, 0.5f));

            server.WaitForCount("Input.dispatchMouseEvent", 6);
            var moves = server.MessagesOf("Input.dispatchMouseEvent").Where(m => (string)m.Params["type"] == "mouseMoved").ToList();
            Assert.AreEqual(3, (int)moves[0].Params["buttons"]);
            Assert.AreEqual("left", (string)moves[0].Params["button"]);
            Assert.AreEqual(0, (int)moves[1].Params["buttons"]);
            Assert.AreEqual("none", (string)moves[1].Params["button"]);
        }

        [Test]
        public void PointerDown_SendsMousePressedWithButtonAndClickCountOne()
        {
            backend.PointerDown(new Vector2(0.5f, 0.5f), PointerButton.Right);

            var m = server.WaitForMessage("Input.dispatchMouseEvent");
            Assert.AreEqual("mousePressed", (string)m.Params["type"]);
            Assert.AreEqual("right", (string)m.Params["button"]);
            Assert.AreEqual(1, (int)m.Params["clickCount"]);
            Assert.AreEqual(500.0, (double)m.Params["x"], 0.01);
            Assert.AreEqual(250.0, (double)m.Params["y"], 0.01);
        }

        [Test]
        public void SecondPressAtSameSpotInQuickSuccession_HasClickCountTwo_AndReleaseMatches()
        {
            var uv = new Vector2(0.5f, 0.5f);
            backend.PointerDown(uv, PointerButton.Left);
            backend.PointerUp(uv, PointerButton.Left);
            backend.PointerDown(uv, PointerButton.Left);
            backend.PointerUp(uv, PointerButton.Left);

            server.WaitForCount("Input.dispatchMouseEvent", 4);
            var counts = server.MessagesOf("Input.dispatchMouseEvent").Select(m => (int)m.Params["clickCount"]).ToArray();
            CollectionAssert.AreEqual(new[] { 1, 1, 2, 2 }, counts);
            var up = server.MessagesOf("Input.dispatchMouseEvent")[3];
            Assert.AreEqual("mouseReleased", (string)up.Params["type"]);
            Assert.AreEqual("left", (string)up.Params["button"]);
        }

        [Test]
        public void PressAtADifferentSpot_ResetsClickCountToOne()
        {
            backend.PointerDown(new Vector2(0.1f, 0.1f), PointerButton.Left);
            backend.PointerUp(new Vector2(0.1f, 0.1f), PointerButton.Left);
            backend.PointerDown(new Vector2(0.9f, 0.9f), PointerButton.Left);

            server.WaitForCount("Input.dispatchMouseEvent", 3);
            Assert.AreEqual(1, (int)server.MessagesOf("Input.dispatchMouseEvent")[2].Params["clickCount"]);
        }

        [Test]
        public void Scroll_SendsMouseWheelAtPositionWithDeltas()
        {
            backend.Scroll(new Vector2(0.5f, 1f), new Vector2(10f, -120f));

            var m = server.WaitForMessage("Input.dispatchMouseEvent");
            Assert.AreEqual("mouseWheel", (string)m.Params["type"]);
            Assert.AreEqual(500.0, (double)m.Params["x"], 0.01);
            Assert.AreEqual(0.0, (double)m.Params["y"], 0.01);
            Assert.AreEqual(10.0, (double)m.Params["deltaX"], 0.01);
            Assert.AreEqual(-120.0, (double)m.Params["deltaY"], 0.01);
        }

        [Test]
        public void InsertText_SendsInputInsertText()
        {
            backend.InsertText("héllo wörld");

            var m = server.WaitForMessage("Input.insertText");
            Assert.AreEqual("héllo wörld", (string)m.Params["text"]);
        }

        [TestCase(BrowserKey.Enter, "Enter", 13, "keyDown", "\r")]
        [TestCase(BrowserKey.Backspace, "Backspace", 8, "rawKeyDown", null)]
        [TestCase(BrowserKey.Tab, "Tab", 9, "rawKeyDown", null)]
        public void Key_SendsKeyDownThenKeyUp(BrowserKey key, string name, int vk, string downType, string text)
        {
            backend.Key(key);

            server.WaitForCount("Input.dispatchKeyEvent", 2);
            var events = server.MessagesOf("Input.dispatchKeyEvent");
            Assert.AreEqual(downType, (string)events[0].Params["type"]);
            Assert.AreEqual("keyUp", (string)events[1].Params["type"]);
            foreach (var e in events)
            {
                Assert.AreEqual(name, (string)e.Params["key"]);
                Assert.AreEqual(name, (string)e.Params["code"]);
                Assert.AreEqual(vk, (int)e.Params["windowsVirtualKeyCode"]);
            }
            Assert.AreEqual(text, (string)events[0].Params["text"]);
            Assert.IsNull(events[1].Params["text"]);
        }

        [Test]
        public void Commands_AfterDisconnect_Throw()
        {
            server.DropConnections();
            var end = System.DateTime.UtcNow.AddSeconds(5);
            while (backend.IsConnected && System.DateTime.UtcNow < end) System.Threading.Thread.Sleep(10);

            Assert.Throws<System.InvalidOperationException>(() => backend.PointerMove(Vector2.zero));
            Assert.Throws<System.InvalidOperationException>(() => backend.PointerDown(Vector2.zero, PointerButton.Left));
            Assert.Throws<System.InvalidOperationException>(() => backend.PointerUp(Vector2.zero, PointerButton.Left));
            Assert.Throws<System.InvalidOperationException>(() => backend.Scroll(Vector2.zero, Vector2.one));
            Assert.Throws<System.InvalidOperationException>(() => backend.InsertText("x"));
            Assert.Throws<System.InvalidOperationException>(() => backend.Key(BrowserKey.Tab));
        }
    }
}
