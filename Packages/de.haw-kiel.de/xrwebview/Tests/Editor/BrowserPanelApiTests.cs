using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XRWebview.Tests
{
    /// <summary>The Panel's public API for a Host app (Navigate, SetSize, TitleChanged, UrlChanged, StateChanged), against a fake CDP server.</summary>
    public class BrowserPanelApiTests
    {
        FakeCdpServer server;
        GameObject go;
        BrowserPanel panel;

        [SetUp]
        public void SetUp()
        {
            server = new FakeCdpServer("page");
            go = new GameObject("Panel");
            panel = go.AddComponent<BrowserPanel>(); // OnEnable does not run in edit mode; the test connects explicitly
        }

        [TearDown]
        public void TearDown()
        {
            panel.Disconnect();
            UnityEngine.Object.DestroyImmediate(go);
            server.Dispose();
        }

        void Connect()
        {
            // The test thread blocks while waiting, so the continuations must not be posted back to the Editor's synchronization context.
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            System.Threading.Tasks.Task connecting;
            try { connecting = panel.ConnectAsync(server.Endpoint); }
            finally { SynchronizationContext.SetSynchronizationContext(context); }
            if (!connecting.Wait(5000)) Assert.Fail("Timed out");
        }

        void WaitPumped(Func<bool> condition)
        {
            var end = DateTime.UtcNow.AddSeconds(5);
            while (!condition())
            {
                if (DateTime.UtcNow > end) Assert.Fail("Condition not met after Pump");
                Thread.Sleep(10);
                panel.Pump();
            }
        }

        [Test]
        public void Navigate_BeforeConnected_LoadsThatUrlInsteadOfTheStartUrl()
        {
            panel.Navigate("https://example.com/first");
            Connect();

            var nav = server.WaitForMessage("Page.navigate");
            Assert.AreEqual("https://example.com/first", (string)nav.Params["url"]);
            Assert.AreEqual(1, server.MessagesOf("Page.navigate").Count);
        }

        [Test]
        public void Navigate_WhenConnected_SendsPageNavigate()
        {
            Connect();
            server.WaitForMessage("Page.navigate"); // the start URL

            panel.Navigate("https://example.com/next");

            server.WaitForCount("Page.navigate", 2);
            Assert.AreEqual("https://example.com/next", (string)server.MessagesOf("Page.navigate").Last().Params["url"]);
        }

        [Test]
        public void TitleChangedAndUrlChanged_AreRaisedWhenThePageReportsThem()
        {
            Connect();
            var titles = new List<string>();
            var urls = new List<string>();
            panel.TitleChanged += titles.Add;
            panel.UrlChanged += urls.Add;

            server.EmitEvent("Target.targetInfoChanged", new JObject
            {
                ["targetInfo"] = new JObject { ["title"] = "Example", ["url"] = "https://example.com/" },
            });

            WaitPumped(() => titles.Count == 1 && urls.Count == 1);
            Assert.AreEqual("Example", titles[0]);
            Assert.AreEqual("https://example.com/", urls[0]);
        }

        [Test]
        public void StateChanged_ReportsConnectedAfterConnecting()
        {
            var states = new List<ConnectionState>();
            panel.StateChanged += states.Add;

            Connect();

            WaitPumped(() => states.Count >= 1);
            Assert.AreEqual(ConnectionState.Connected, states[0]);
        }

        [Test]
        public void StateChanged_ReportsLostWhenTheRemoteBrowserDrops()
        {
            Connect();
            var states = new List<ConnectionState>();
            panel.StateChanged += states.Add;
            WaitPumped(() => states.Count >= 1);

            server.DropConnections();

            WaitPumped(() => states.Contains(ConnectionState.Lost));
        }

        [Test]
        public void SetSize_DerivesTheViewportAt720PixelsPerMeter_WidthFollowingTheAspect()
        {
            Assert.AreEqual(new Vector2Int(1280, 720), panel.Viewport);

            panel.SetSize(1.2f); // 864 px high, same 16:9 aspect

            Assert.AreEqual(new Vector2Int(1536, 864), panel.Viewport);
        }

        [Test]
        public void SetSize_ClampsToTheViewportLimits()
        {
            panel.SetSize(0.1f);
            Assert.AreEqual(new Vector2Int(640, 360), panel.Viewport);

            panel.SetSize(10f);
            Assert.AreEqual(new Vector2Int(1920, 1080), panel.Viewport);
        }

        [Test]
        public void SetSize_WidthAndHeight_SetTheViewportIndependentlyAt720PixelsPerMeter()
        {
            panel.SetSize(new Vector2(1.5f, 1f)); // 1080 x 720 px

            Assert.AreEqual(new Vector2Int(1080, 720), panel.Viewport);
        }

        [Test]
        public void SetSize_WidthAndHeight_ClampToTheViewportLimits()
        {
            panel.SetSize(new Vector2(0.1f, 10f));

            Assert.AreEqual(new Vector2Int(640, 1080), panel.Viewport);
        }

        [Test]
        public void SetSize_WhenConnected_ReLaysOutThePage()
        {
            Connect();
            server.WaitForCount("Emulation.setDeviceMetricsOverride", 1);

            panel.SetSize(1.2f);

            server.WaitForCount("Emulation.setDeviceMetricsOverride", 2);
            var last = server.MessagesOf("Emulation.setDeviceMetricsOverride").Last();
            Assert.AreEqual(1536, (int)last.Params["width"]);
            Assert.AreEqual(864, (int)last.Params["height"]);
        }
    }
}
