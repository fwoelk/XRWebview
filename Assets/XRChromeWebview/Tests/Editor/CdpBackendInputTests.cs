using System;
using System.Linq;
using Newtonsoft.Json.Linq;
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

        static double EpochNow() => (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;

        // A Frame whose capture time says the Remote Browser's clock is <chromeBehindSeconds> behind this device's clock.
        void Frame(int sessionId, double chromeBehindSeconds)
        {
            var t = new Texture2D(8, 8);
            string jpeg;
            try { jpeg = Convert.ToBase64String(t.EncodeToJPG()); }
            finally { UnityEngine.Object.DestroyImmediate(t); }
            server.EmitEvent("Page.screencastFrame", new JObject
            {
                ["data"] = jpeg,
                ["metadata"] = new JObject { ["timestamp"] = EpochNow() - chromeBehindSeconds },
                ["sessionId"] = sessionId,
            });
            server.WaitForCount("Page.screencastFrameAck", sessionId);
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
        public void PointerMove_CarriesNoButtons()
        {
            backend.PointerMove(new Vector2(0.6f, 0.5f));

            var m = server.WaitForMessage("Input.dispatchMouseEvent");
            Assert.AreEqual(0, (int)m.Params["buttons"]);
            Assert.AreEqual("none", (string)m.Params["button"]);
        }

        [Test]
        public void TouchDown_SendsTouchStartWithOnePointAtUvAndTimestamp()
        {
            Frame(1, 0.0);
            backend.TouchDown(new Vector2(0.25f, 0.8f), 1234.5);

            var m = server.WaitForMessage("Input.dispatchTouchEvent");
            Assert.AreEqual("touchStart", (string)m.Params["type"]);
            Assert.That((double)m.Params["timestamp"], Is.InRange(1234.0, 1234.5)); // shifted into the Remote Browser's clock, never ahead of it
            var points = (Newtonsoft.Json.Linq.JArray)m.Params["touchPoints"];
            Assert.AreEqual(1, points.Count);
            Assert.AreEqual(250.0, (double)points[0]["x"], 0.01);
            Assert.AreEqual(100.0, (double)points[0]["y"], 0.01);
        }

        [Test]
        public void TouchMove_SendsTouchMoveWithTheSameTouchId()
        {
            Frame(1, 0.0);
            backend.TouchDown(new Vector2(0.5f, 0.5f), 1000.0);
            backend.TouchMove(new Vector2(0.5f, 0.6f), 1000.016);

            server.WaitForCount("Input.dispatchTouchEvent", 2);
            var events = server.MessagesOf("Input.dispatchTouchEvent");
            Assert.AreEqual("touchMove", (string)events[1].Params["type"]);
            Assert.That((double)events[1].Params["timestamp"], Is.InRange(999.5, 1000.016));
            Assert.AreEqual(200.0, (double)events[1].Params["touchPoints"][0]["y"], 0.01);
            Assert.AreEqual((int)events[0].Params["touchPoints"][0]["id"], (int)events[1].Params["touchPoints"][0]["id"]);
        }

        // A Touch timestamp ahead of the Remote Browser's clock makes Chrome hold input back (#36): the stamps are shifted by the
        // clock difference that the Frames' capture times reveal.
        [Test]
        public void TouchTimestamps_AreShiftedIntoTheRemoteBrowsersClock()
        {
            Frame(1, 5.0);
            double before = EpochNow();
            backend.TouchMove(new Vector2(0.5f, 0.5f), before);
            double after = EpochNow();

            var sent = (double)server.WaitForMessage("Input.dispatchTouchEvent").Params["timestamp"];
            Assert.That(sent, Is.InRange(before - 5.5, before - 5.0 + 1e-3)); // behind the Remote Browser's "now" by at most the Frame's transit
            Assert.Less(after - before, 0.5);
        }

        [Test]
        public void TouchTimestamps_UseTheSmallestClockDifferenceSeen()
        {
            Frame(1, 5.0);
            Frame(2, 5.4); // a slow Frame: its larger difference includes transit and must not move the estimate
            double now = EpochNow();
            backend.TouchMove(new Vector2(0.5f, 0.5f), now);

            var sent = (double)server.WaitForMessage("Input.dispatchTouchEvent").Params["timestamp"];
            Assert.That(sent, Is.InRange(now - 5.2, now - 5.0 + 1e-3));
        }

        [Test]
        public void TouchWithoutAnyFrameYet_SendsNoTimestamp()
        {
            backend.TouchMove(new Vector2(0.5f, 0.5f), EpochNow());

            var m = server.WaitForMessage("Input.dispatchTouchEvent");
            Assert.IsNull(m.Params["timestamp"]); // Chrome then stamps the event itself
        }

        [Test]
        public void TouchUp_SendsTouchEndWithoutPoints()
        {
            backend.TouchDown(new Vector2(0.5f, 0.5f), 1.0);
            backend.TouchUp(new Vector2(0.5f, 0.5f), 1.1);

            server.WaitForCount("Input.dispatchTouchEvent", 2);
            var up = server.MessagesOf("Input.dispatchTouchEvent")[1];
            Assert.AreEqual("touchEnd", (string)up.Params["type"]);
            Assert.AreEqual(0, ((Newtonsoft.Json.Linq.JArray)up.Params["touchPoints"]).Count);
        }

        [Test]
        public void Touch_DoesNotEnableTouchEmulation()
        {
            backend.TouchDown(new Vector2(0.5f, 0.5f), 1.0);
            backend.TouchUp(new Vector2(0.5f, 0.5f), 1.1);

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
            Assert.Throws<System.InvalidOperationException>(() => backend.TouchDown(Vector2.zero, 0));
            Assert.Throws<System.InvalidOperationException>(() => backend.TouchMove(Vector2.zero, 0));
            Assert.Throws<System.InvalidOperationException>(() => backend.TouchUp(Vector2.zero, 0));
            Assert.Throws<System.InvalidOperationException>(() => backend.Scroll(Vector2.zero, Vector2.one));
            Assert.Throws<System.InvalidOperationException>(() => backend.InsertText("x"));
            Assert.Throws<System.InvalidOperationException>(() => backend.Key(BrowserKey.Tab));
        }
    }
}
