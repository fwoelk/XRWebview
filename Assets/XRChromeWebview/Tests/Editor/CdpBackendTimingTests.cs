using System;
using System.Collections.Generic;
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
        public void PointerDown_ThenNextFrame_ReportsLatencyOnce()
        {
            var latencies = new List<double>();
            backend.PointerToFrameLatency += latencies.Add;

            backend.PointerDown(new Vector2(0.5f, 0.5f), PointerButton.Left);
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
        public void FrameWithoutPriorPointerDown_ReportsNoLatency()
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
