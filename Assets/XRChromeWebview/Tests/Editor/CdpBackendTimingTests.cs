using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace XRChromeWebview.Tests
{
    public class CdpBackendTimingTests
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

        static string Jpeg(int w, int h)
        {
            var t = new Texture2D(w, h);
            try { return Convert.ToBase64String(t.EncodeToJPG()); }
            finally { UnityEngine.Object.DestroyImmediate(t); }
        }

        void EmitFrame(int sessionId) =>
            server.EmitEvent("Page.screencastFrame", new JObject { ["data"] = Jpeg(32, 16), ["metadata"] = new JObject(), ["sessionId"] = sessionId });

        [Test]
        public void DecodedFrame_ReportsReceiveAndDecodeTiming_OncePerPump()
        {
            var timings = new List<FrameTiming>();
            backend.FrameDecoded += timings.Add;

            EmitFrame(1);
            EmitFrame(2);
            server.WaitForCount("Page.screencastFrameAck", 2);
            backend.Pump();

            Assert.AreEqual(1, timings.Count); // only the newest Frame is decoded
            Assert.GreaterOrEqual(timings[0].DecodeMs, 0.0);
            Assert.GreaterOrEqual(timings[0].DecodedAtSeconds, timings[0].ReceivedAtSeconds);
            Assert.Greater(timings[0].ReceivedAtSeconds, 0.0);
        }

        [Test]
        public void TouchDown_ThenNextFrame_ReportsLatencyOnce()
        {
            var latencies = new List<double>();
            backend.PointerToFrameLatency += latencies.Add;

            backend.TouchDown(new Vector2(0.5f, 0.5f), 1.0);
            Thread.Sleep(60);
            EmitFrame(1);
            server.WaitForCount("Page.screencastFrameAck", 1);
            backend.Pump();
            EmitFrame(2);
            server.WaitForCount("Page.screencastFrameAck", 2);
            backend.Pump();

            Assert.AreEqual(1, latencies.Count);
            Assert.GreaterOrEqual(latencies[0], 55.0);
            Assert.Less(latencies[0], 5000.0);
        }

        [Test]
        public void TouchMove_ThenNextDecodedFrame_ReportsMoveToFrameLatencyOnce()
        {
            var latencies = new List<double>();
            backend.MoveToFrameLatency += latencies.Add;

            backend.TouchMove(new Vector2(0.5f, 0.5f), 1.0);
            Thread.Sleep(60);
            EmitFrame(1);
            server.WaitForCount("Page.screencastFrameAck", 1);
            Assert.IsEmpty(latencies); // not displayed before the main-thread decode
            backend.Pump();
            EmitFrame(2);
            server.WaitForCount("Page.screencastFrameAck", 2);
            backend.Pump();

            Assert.AreEqual(1, latencies.Count);
            Assert.GreaterOrEqual(latencies[0], 55.0);
            Assert.Less(latencies[0], 5000.0);
        }

        [Test]
        public void TwoMovesBeforeAFrame_MeasureFromTheOldestUnansweredMove()
        {
            var latencies = new List<double>();
            backend.MoveToFrameLatency += latencies.Add;

            backend.TouchMove(new Vector2(0.5f, 0.5f), 1.0);
            Thread.Sleep(60);
            backend.TouchMove(new Vector2(0.5f, 0.6f), 1.1);
            EmitFrame(1);
            server.WaitForCount("Page.screencastFrameAck", 1);
            backend.Pump();

            Assert.AreEqual(1, latencies.Count);
            Assert.GreaterOrEqual(latencies[0], 55.0);
        }

        [Test]
        public void FrameAck_ReportsReceiveToAckTime()
        {
            var acks = new List<double>();
            backend.FrameAcked += acks.Add;

            EmitFrame(1);
            server.WaitForCount("Page.screencastFrameAck", 1);
            var end = DateTime.UtcNow.AddSeconds(5);
            while (acks.Count == 0 && DateTime.UtcNow < end) { backend.Pump(); Thread.Sleep(5); }

            Assert.AreEqual(1, acks.Count);
            Assert.GreaterOrEqual(acks[0], 0.0);
            Assert.Less(acks[0], 5000.0);
        }

        [Test]
        public void Touch_LowersTheScreencastQuality_AndRestoresItShortlyAfterRelease()
        {
            backend.Dispose();
            backend = new CdpBackend(server.Endpoint, new BackendOptions
            {
                ViewportWidth = 1000, ViewportHeight = 500, JpegQuality = 70, TouchJpegQuality = 40, TouchScale = 0.5f, TouchRestoreDelayMs = 150,
            });
            if (!backend.ConnectAsync().Wait(5000)) Assert.Fail("Timed out");
            Assert.AreEqual(70, (int)server.MessagesOf("Page.startScreencast").Last().Params["quality"]);
            int baseline = server.MessagesOf("Page.startScreencast").Count; // the SetUp backend started one too

            backend.TouchDown(new Vector2(0.5f, 0.5f), 1.0);
            server.WaitForCount("Page.startScreencast", baseline + 1);
            // Chrome refuses a second start while the screencast is active: it is stopped first.
            Assert.AreEqual(1, server.MessagesOf("Page.stopScreencast").Count);
            var order = server.Messages.Select(m => m.Method).Where(m => m == "Page.stopScreencast" || m == "Page.startScreencast").ToList();
            Assert.AreEqual("Page.stopScreencast", order[order.Count - 2]);
            Assert.AreEqual("Page.startScreencast", order[order.Count - 1]);
            var lowered = server.MessagesOf("Page.startScreencast").Last().Params;
            Assert.AreEqual(40, (int)lowered["quality"]);
            Assert.AreEqual(500, (int)lowered["maxWidth"]);
            Assert.AreEqual(250, (int)lowered["maxHeight"]);

            backend.TouchMove(new Vector2(0.5f, 0.6f), 1.1);
            backend.TouchUp(new Vector2(0.5f, 0.6f), 1.2);
            backend.Pump();
            Assert.AreEqual(baseline + 1, server.MessagesOf("Page.startScreencast").Count); // not restored right at release

            Thread.Sleep(200);
            backend.Pump();
            server.WaitForCount("Page.startScreencast", baseline + 2);
            var restored = server.MessagesOf("Page.startScreencast").Last().Params;
            Assert.AreEqual(70, (int)restored["quality"]);
            Assert.AreEqual(1000, (int)restored["maxWidth"]);
            Assert.AreEqual(500, (int)restored["maxHeight"]);
        }

        [Test]
        public void TouchAgainBeforeTheRestore_KeepsTheLoweredScreencast()
        {
            backend.Dispose();
            backend = new CdpBackend(server.Endpoint, new BackendOptions { ViewportWidth = 1000, ViewportHeight = 500, TouchRestoreDelayMs = 150 });
            if (!backend.ConnectAsync().Wait(5000)) Assert.Fail("Timed out");
            int baseline = server.MessagesOf("Page.startScreencast").Count;

            backend.TouchDown(new Vector2(0.5f, 0.5f), 1.0);
            backend.TouchUp(new Vector2(0.5f, 0.5f), 1.1);
            backend.TouchDown(new Vector2(0.5f, 0.5f), 1.2);
            Thread.Sleep(250);
            backend.Pump();
            Thread.Sleep(100);

            Assert.AreEqual(baseline + 1, server.MessagesOf("Page.startScreencast").Count); // one lowering, no restore while touching
        }

        [Test]
        public void FrameWithoutPriorTouchDown_ReportsNoLatency()
        {
            var latencies = new List<double>();
            backend.PointerToFrameLatency += latencies.Add;

            backend.PointerMove(new Vector2(0.5f, 0.5f));
            EmitFrame(1);
            server.WaitForCount("Page.screencastFrameAck", 1);
            backend.Pump();

            Assert.IsEmpty(latencies);
        }
    }
}
