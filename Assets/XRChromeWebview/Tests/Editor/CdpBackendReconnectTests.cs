using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using Newtonsoft.Json.Linq;

namespace XRChromeWebview.Tests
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

        void Connect()
        {
            states.Clear(); // NUnit shares one fixture instance across tests
            server = new FakeCdpServer("page");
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
        public void ConnectionLoss_ClearsLoading()
        {
            Connect();
            server.EmitEvent("Page.frameStartedLoading", new JObject { ["frameId"] = "f" });
            WaitPumped(() => backend.IsLoading);

            server.DropConnections();

            WaitPumped(() => states.Count >= 2);
            Assert.IsFalse(backend.IsLoading);
        }
    }
}
