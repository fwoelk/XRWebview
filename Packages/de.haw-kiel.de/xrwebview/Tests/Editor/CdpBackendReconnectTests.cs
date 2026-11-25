using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using Newtonsoft.Json.Linq;

namespace XRWebview.Tests
{
    public class CdpBackendReconnectTests
    {
        FakeCdpServer server;
        CdpBackend backend;
        readonly List<ConnectionState> states = new List<ConnectionState>();

        [TearDown]
        public void TearDown()
        {
            backend?.Dispose();
            server?.Dispose();
        }

        void Connect(string mainFrameId = null)
        {
            states.Clear(); // NUnit shares one fixture instance across tests
            server = new FakeCdpServer("page");
            if (mainFrameId != null)
                server.SetReply("Page.getFrameTree", new JObject { ["frameTree"] = new JObject { ["frame"] = new JObject { ["id"] = mainFrameId } } });
            backend = new CdpBackend(server.Endpoint, new BackendOptions { ReconnectIntervalMs = 50 });
            backend.StateChanged += states.Add;
            Assert.AreEqual(ConnectionState.Connecting, backend.State);
            Assert.IsTrue(backend.ConnectAsync().Wait(5000));
            WaitPumped(() => states.Count >= 1);
        }

        void WaitPumped(Func<bool> condition)
        {
            var end = DateTime.UtcNow.AddSeconds(5);
            while (true)
            {
                backend.Pump();
                if (condition()) return;
                if (DateTime.UtcNow > end) Assert.Fail("Condition not met");
                Thread.Sleep(10);
            }
        }

        [Test]
        public void InitialConnect_ReportsConnected()
        {
            Connect();
            Assert.AreEqual(ConnectionState.Connected, backend.State);
            CollectionAssert.AreEqual(new[] { ConnectionState.Connected }, states);
        }

        [Test]
        public void ConnectionLoss_ReportsLostThenReconnectsOnItsOwn()
        {
            Connect();

            server.DropConnections();

            WaitPumped(() => states.Count >= 3);
            CollectionAssert.AreEqual(new[] { ConnectionState.Connected, ConnectionState.Lost, ConnectionState.Connected }, states);
            Assert.IsTrue(backend.IsConnected);
            backend.Navigate("https://example.com/");
            server.WaitForMessage("Page.navigate");
        }

        [Test]
        public void SecondLoss_ReconnectsAgain()
        {
            Connect();
            server.DropConnections();
            WaitPumped(() => states.Count >= 3);

            server.DropConnections();

            WaitPumped(() => states.Count >= 5);
            Assert.AreEqual(ConnectionState.Connected, backend.State);
        }

        [Test]
        public void Reconnect_ToABlankPage_NavigatesBackToTheLastUrl()
        {
            Connect();
            string url = null;
            backend.UrlChanged += u => url = u;
            server.EmitEvent("Page.frameNavigated", new JObject { ["frame"] = new JObject { ["url"] = "https://example.com/a" } });
            WaitPumped(() => url != null);

            server.DropConnections();
            WaitPumped(() => states.Count >= 3);

            var nav = server.WaitForMessage("Page.navigate");
            Assert.AreEqual("https://example.com/a", (string)nav.Params["url"]);
        }

        [Test]
        public void IsLoading_FollowsLoadingStartedAndLoaded()
        {
            Connect();
            Assert.IsFalse(backend.IsLoading);

            server.EmitEvent("Page.frameStartedLoading", new JObject { ["frameId"] = "f" });
            WaitPumped(() => backend.IsLoading);

            server.EmitEvent("Page.loadEventFired", new JObject { ["timestamp"] = 1.0 });
            WaitPumped(() => !backend.IsLoading);
        }

        [Test]
        public void IsLoading_EndsWhenTheMainFrameStopsLoading_EvenWithoutLoadEvent()
        {
            Connect("main");

            server.EmitEvent("Page.frameStartedLoading", new JObject { ["frameId"] = "main" });
            WaitPumped(() => backend.IsLoading);
            server.EmitEvent("Page.frameStoppedLoading", new JObject { ["frameId"] = "ad-iframe" });
            server.EmitEvent("Page.frameStartedLoading", new JObject { ["frameId"] = "ad-iframe" }); // barrier: processed in order
            server.EmitEvent("Page.frameStoppedLoading", new JObject { ["frameId"] = "main" });
            WaitPumped(() => !backend.IsLoading);
        }

        [Test]
        public void IsLoading_IgnoresSubFramesOfTheMainFrame()
        {
            Connect("main");

            server.EmitEvent("Page.frameStartedLoading", new JObject { ["frameId"] = "ad-iframe" });
            server.EmitEvent("Page.frameStartedLoading", new JObject { ["frameId"] = "main" }); // barrier: processed in order
            WaitPumped(() => backend.IsLoading);
            server.EmitEvent("Page.loadEventFired", new JObject { ["timestamp"] = 1.0 });
            WaitPumped(() => !backend.IsLoading);

            string url = null;
            backend.UrlChanged += u => url = u;
            server.EmitEvent("Page.frameStartedLoading", new JObject { ["frameId"] = "ad-iframe" });
            server.EmitEvent("Page.frameNavigated", new JObject { ["frame"] = new JObject { ["id"] = "main", ["url"] = "https://example.com/" } }); // barrier
            WaitPumped(() => url != null);
            Assert.IsFalse(backend.IsLoading, "a sub-frame starting to load must not show Loading");
        }

        [Test]
        public void ConnectionLoss_ResetsTheHoverTarget()
        {
            Connect();
            var hovers = new List<HoverTarget>();
            backend.HoverTargetChanged += hovers.Add;

            server.DropConnections();

            WaitPumped(() => hovers.Count >= 1);
            Assert.AreEqual(HoverKind.None, hovers[0].Kind);
        }

        [Test]
        public void Reconnect_AsksThePageToReportTheHoverTargetAgain()
        {
            Connect();
            server.DropConnections();
            WaitPumped(() => states.Count >= 3);

            Assert.AreEqual(2, server.MessagesOf("Runtime.evaluate").Count);
            StringAssert.Contains("__xrRehover", (string)server.MessagesOf("Runtime.evaluate")[1].Params["expression"]);
        }

        [Test]
        public void ConnectionLoss_ClearsLoading()
        {
            Connect();
            server.EmitEvent("Page.frameStartedLoading", new JObject { ["frameId"] = "f" });
            WaitPumped(() => backend.IsLoading);

            server.DropConnections();

            WaitPumped(() => states.Count >= 2);
            Assert.IsFalse(backend.IsLoading);
        }

        [Test]
        public void SetViewport_SendsNewMetricsAndRestartsTheScreencast()
        {
            Connect();
            server.WaitForCount("Page.startScreencast", 1);

            backend.SetViewport(1600, 900);

            server.WaitForCount("Emulation.setDeviceMetricsOverride", 2);
            server.WaitForCount("Page.startScreencast", 2);
            var vp = server.MessagesOf("Emulation.setDeviceMetricsOverride")[1].Params;
            Assert.AreEqual(1067, (int)vp["width"]);
            Assert.AreEqual(600, (int)vp["height"]);
            var sc = server.MessagesOf("Page.startScreencast")[1].Params;
            Assert.AreEqual(1600, (int)sc["maxWidth"]);
            Assert.AreEqual(900, (int)sc["maxHeight"]);
            var methods = server.Messages.Select(m => m.Method).ToList();
            int stop = methods.LastIndexOf("Page.stopScreencast");
            Assert.Greater(stop, methods.IndexOf("Page.startScreencast"), "the running screencast is stopped first");
            Assert.Less(stop, methods.LastIndexOf("Page.startScreencast"));
        }

        [Test]
        public void SetViewport_MapsPointerPositionsToTheNewSize()
        {
            Connect();

            backend.SetViewport(1000, 500);
            backend.PointerMove(new UnityEngine.Vector2(0.5f, 0.5f));

            var move = server.WaitForMessage("Input.dispatchMouseEvent");
            Assert.AreEqual(333.5, (double)move.Params["x"], 1e-6);
            Assert.AreEqual(166.5, (double)move.Params["y"], 1e-6);
        }

        [Test]
        public void Reconnect_ReappliesTheLastRequestedViewport()
        {
            Connect();
            backend.SetViewport(1600, 900);
            server.WaitForCount("Page.startScreencast", 2);

            server.DropConnections();
            WaitPumped(() => states.Count >= 3);

            var metrics = server.MessagesOf("Emulation.setDeviceMetricsOverride");
            Assert.AreEqual(1067, (int)metrics[metrics.Count - 1].Params["width"]);
            Assert.AreEqual(600, (int)metrics[metrics.Count - 1].Params["height"]);
            var casts = server.MessagesOf("Page.startScreencast");
            Assert.AreEqual(1600, (int)casts[casts.Count - 1].Params["maxWidth"]);
        }

        [Test]
        public void SetViewport_WhileLost_IsAppliedOnReconnect()
        {
            Connect();
            server.DropConnections();
            WaitPumped(() => states.Count >= 2);

            backend.SetViewport(800, 450);
            WaitPumped(() => states.Count >= 3);

            var metrics = server.MessagesOf("Emulation.setDeviceMetricsOverride");
            Assert.AreEqual(533, (int)metrics[metrics.Count - 1].Params["width"]);
        }
    }
}
