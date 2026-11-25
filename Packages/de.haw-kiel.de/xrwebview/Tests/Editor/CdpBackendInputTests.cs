using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XRWebview.Tests
{
    public class CdpBackendInputTests
    {
        FakeCdpServer server;
        CdpBackend backend;

        [SetUp]
        public void SetUp()
        {
            server = new FakeCdpServer("page");
            backend = new CdpBackend(server.Endpoint, new BackendOptions { ViewportWidth = 1000, ViewportHeight = 500, DeviceScaleFactor = 1f });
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
        public void PointerAndTouch_WithDeviceScaleFactor_MapUvToCssViewportPixels()
        {
            using var scaledServer = new FakeCdpServer("page");
            using var scaledBackend = new CdpBackend(scaledServer.Endpoint, new BackendOptions { ViewportWidth = 1200, ViewportHeight = 600, DeviceScaleFactor = 1.5f });
            if (!scaledBackend.ConnectAsync().Wait(5000)) Assert.Fail("Timed out");

            scaledBackend.PointerMove(new Vector2(0.25f, 0.8f));
            var move = scaledServer.WaitForMessage("Input.dispatchMouseEvent");
            Assert.AreEqual(200.0, (double)move.Params["x"], 0.01);
            Assert.AreEqual(80.0, (double)move.Params["y"], 0.01);

            scaledBackend.TouchDown(new Vector2(0.25f, 0.8f));
            var touch = scaledServer.WaitForMessage("Input.dispatchTouchEvent");
            var point = ((JArray)touch.Params["touchPoints"])[0];
            Assert.AreEqual(200.0, (double)point["x"], 0.01);
            Assert.AreEqual(80.0, (double)point["y"], 0.01);
        }

        [Test]
        public void PointerMove_CarriesNoButtons()
        {
            backend.PointerMove(new Vector2(0.6f, 0.5f));

            var m = server.WaitForMessage("Input.dispatchMouseEvent");
            Assert.AreEqual(0, (int)m.Params["buttons"]);
            Assert.AreEqual("none", (string)m.Params["button"]);
        }

        [Test]
        public void TouchDown_SendsTouchStartWithOnePointAtUv()
        {
            backend.TouchDown(new Vector2(0.25f, 0.8f));

            var m = server.WaitForMessage("Input.dispatchTouchEvent");
            Assert.AreEqual("touchStart", (string)m.Params["type"]);
            var points = (Newtonsoft.Json.Linq.JArray)m.Params["touchPoints"];
            Assert.AreEqual(1, points.Count);
            Assert.AreEqual(250.0, (double)points[0]["x"], 0.01);
            Assert.AreEqual(100.0, (double)points[0]["y"], 0.01);
        }

        [Test]
        public void TouchMove_SendsTouchMoveWithTheSameTouchId()
        {
            backend.TouchDown(new Vector2(0.5f, 0.5f));
            backend.TouchMove(new Vector2(0.5f, 0.6f));

            server.WaitForCount("Input.dispatchTouchEvent", 2);
            var events = server.MessagesOf("Input.dispatchTouchEvent");
            Assert.AreEqual("touchMove", (string)events[1].Params["type"]);
            Assert.AreEqual(200.0, (double)events[1].Params["touchPoints"][0]["y"], 0.01);
            Assert.AreEqual((int)events[0].Params["touchPoints"][0]["id"], (int)events[1].Params["touchPoints"][0]["id"]);
        }

        // Chrome holds back touch input stamped ahead of its own clock, and this device's clock differs from the Remote Browser's (#36):
        // the events carry no timestamp and Chrome stamps them on arrival.
        [Test]
        public void TouchEvents_CarryNoTimestamp_EvenAfterFramesWithCaptureTimes()
        {
            server.EmitEvent("Page.screencastFrame", new JObject { ["data"] = FakeCdpServer.Jpeg(8, 8), ["metadata"] = new JObject { ["timestamp"] = 1700000000.0 }, ["sessionId"] = 1 });
            server.WaitForCount("Page.screencastFrameAck", 1);

            backend.TouchDown(new Vector2(0.5f, 0.5f));
            backend.TouchMove(new Vector2(0.5f, 0.6f));
            backend.TouchUp(new Vector2(0.5f, 0.6f));

            server.WaitForCount("Input.dispatchTouchEvent", 3);
            foreach (var m in server.MessagesOf("Input.dispatchTouchEvent")) Assert.IsNull(m.Params["timestamp"]);
        }

        [Test]
        public void TouchUp_SendsTouchEndWithoutPoints()
        {
            backend.TouchDown(new Vector2(0.5f, 0.5f));
            backend.TouchUp(new Vector2(0.5f, 0.5f));

            server.WaitForCount("Input.dispatchTouchEvent", 2);
            var up = server.MessagesOf("Input.dispatchTouchEvent")[1];
            Assert.AreEqual("touchEnd", (string)up.Params["type"]);
            Assert.AreEqual(0, ((Newtonsoft.Json.Linq.JArray)up.Params["touchPoints"]).Count);
        }

        [Test]
        public void Touch_DoesNotEnableTouchEmulation()
        {
            backend.TouchDown(new Vector2(0.5f, 0.5f));
            backend.TouchUp(new Vector2(0.5f, 0.5f));

            server.WaitForCount("Input.dispatchTouchEvent", 2);
            Assert.IsEmpty(server.MessagesOf("Emulation.setTouchEmulationEnabled"));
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
            Assert.Throws<System.InvalidOperationException>(() => backend.TouchDown(Vector2.zero));
            Assert.Throws<System.InvalidOperationException>(() => backend.TouchMove(Vector2.zero));
            Assert.Throws<System.InvalidOperationException>(() => backend.TouchUp(Vector2.zero));
            Assert.Throws<System.InvalidOperationException>(() => backend.Scroll(Vector2.zero, Vector2.one));
            Assert.Throws<System.InvalidOperationException>(() => backend.InsertText("x"));
            Assert.Throws<System.InvalidOperationException>(() => backend.Key(BrowserKey.Tab));
        }
    }
}
