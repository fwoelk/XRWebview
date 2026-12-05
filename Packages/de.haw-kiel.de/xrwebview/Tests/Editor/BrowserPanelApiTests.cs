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

        void PageReportsHover(string kind, string link = null) =>
            server.EmitEvent("Runtime.bindingCalled", new JObject
            {
                ["name"] = HoverHighlight.BindingName,
                ["payload"] = new JObject { ["type"] = "hover", ["kind"] = kind, ["link"] = link }.ToString(),
                ["executionContextId"] = 1,
            });

        [Test]
        public void HoverChanged_IsRaisedWithTheHoverTarget_AndHoverIsPublic()
        {
            Connect();
            var hovers = new List<HoverTarget>();
            panel.HoverChanged += hovers.Add;

            PageReportsHover("clickable", "https://example.com/a");

            WaitPumped(() => hovers.Count == 1);
            Assert.AreEqual(HoverKind.Clickable, hovers[0].Kind);
            Assert.AreEqual("https://example.com/a", hovers[0].Link);
            Assert.AreEqual("https://example.com/a", panel.Hover.Link);
            Assert.IsTrue(typeof(BrowserPanel).GetProperty("Hover").GetGetMethod().IsPublic, "a Host app reads Hover");
        }

        [Test]
        public void HoverChanged_IsNotRaisedAgainForTheSameHoverTarget()
        {
            Connect();
            var hovers = new List<HoverTarget>();
            panel.HoverChanged += hovers.Add;

            PageReportsHover("clickable", "https://example.com/a");
            PageReportsHover("clickable", "https://example.com/a");
            PageReportsHover("textField");

            WaitPumped(() => panel.Hover.Kind == HoverKind.TextField);
            Assert.AreEqual(2, hovers.Count, "the repeated report raised no event");
            Assert.AreEqual(HoverKind.Clickable, hovers[0].Kind);
            Assert.AreEqual(HoverKind.TextField, hovers[1].Kind);
        }

        [Test]
        public void HoverChanged_RaisesNone_WhenTheBackendIsTornDown()
        {
            Connect();
            var hovers = new List<HoverTarget>();
            panel.HoverChanged += hovers.Add;
            PageReportsHover("clickable", "https://example.com/a");
            WaitPumped(() => hovers.Count == 1);

            panel.Disconnect(); // what switching the Backend or disabling the Panel does

            Assert.AreEqual(2, hovers.Count);
            Assert.AreEqual(HoverKind.None, hovers[1].Kind);
            Assert.AreEqual(HoverKind.None, panel.Hover.Kind);
        }

        [Test]
        public void HoverChanged_RaisesNone_WhenTheConnectionIsLost()
        {
            Connect();
            var hovers = new List<HoverTarget>();
            panel.HoverChanged += hovers.Add;
            PageReportsHover("clickable", "https://example.com/a");
            WaitPumped(() => hovers.Count == 1);

            server.DropConnections();

            WaitPumped(() => hovers.Count == 2);
            Assert.AreEqual(HoverKind.None, hovers[1].Kind);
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

        static JObject History(int currentIndex, int entries) => new JObject
        {
            ["currentIndex"] = currentIndex,
            ["entries"] = new JArray(Enumerable.Range(0, entries).Select(i => new JObject { ["id"] = 100 + i })),
        };

        void EmitMainFrameNavigated() => server.EmitEvent("Page.frameNavigated", new JObject
        {
            ["frame"] = new JObject { ["id"] = "main", ["url"] = "https://example.com/" },
        });

        [Test]
        public void Reload_WhenConnected_SendsPageReload()
        {
            Connect();

            panel.Reload();

            server.WaitForMessage("Page.reload");
        }

        [Test]
        public void GoBackAndGoForward_WhenConnected_NavigateToTheNeighbouringHistoryEntry()
        {
            server.SetReply("Page.getNavigationHistory", History(currentIndex: 1, entries: 3));
            Connect();

            panel.GoBack();
            server.WaitForCount("Page.navigateToHistoryEntry", 1);
            panel.GoForward();
            server.WaitForCount("Page.navigateToHistoryEntry", 2);

            var ids = server.MessagesOf("Page.navigateToHistoryEntry").Select(m => (int)m.Params["entryId"]).ToList();
            CollectionAssert.AreEqual(new[] { 100, 102 }, ids);
        }

        [Test]
        public void GoBackAndGoForward_BeforeConnected_DoNothing()
        {
            Assert.DoesNotThrow(() => { panel.GoBack(); panel.GoForward(); panel.Reload(); });
        }

        [Test]
        public void CanGoBackAndCanGoForward_FollowTheHistory_AndNavigationChangedIsRaisedOnChange()
        {
            Assert.IsFalse(panel.CanGoBack);
            Assert.IsFalse(panel.CanGoForward);
            server.SetReply("Page.getNavigationHistory", History(currentIndex: 1, entries: 3));
            Connect();
            int raised = 0;
            panel.NavigationChanged += () => raised++;

            EmitMainFrameNavigated();
            WaitPumped(() => raised == 1);
            Assert.IsTrue(panel.CanGoBack);
            Assert.IsTrue(panel.CanGoForward);

            server.SetReply("Page.getNavigationHistory", History(currentIndex: 0, entries: 3));
            EmitMainFrameNavigated();
            WaitPumped(() => raised == 2);
            Assert.IsFalse(panel.CanGoBack);
            Assert.IsTrue(panel.CanGoForward);
        }

        [Test]
        public void NavigationChanged_IsNotRaisedWhenTheHistoryStateStaysTheSame()
        {
            server.SetReply("Page.getNavigationHistory", History(currentIndex: 1, entries: 2));
            Connect();
            int raised = 0;
            panel.NavigationChanged += () => raised++;

            EmitMainFrameNavigated();
            WaitPumped(() => raised == 1);
            server.EmitEvent("Page.navigatedWithinDocument", new JObject { ["frameId"] = "main", ["url"] = "https://example.com/#a" });
            server.WaitForCount("Page.getNavigationHistory", 2);
            for (int i = 0; i < 20; i++) { Thread.Sleep(10); panel.Pump(); }

            Assert.AreEqual(1, raised);
        }

        [Test]
        public void SetSize_DerivesTheViewportAt1280PixelsPerMeter_WidthFollowingTheAspect()
        {
            Assert.AreEqual(new Vector2Int(1280, 720), panel.Viewport);

            panel.SetSize(0.675f); // 864 px high, same 16:9 aspect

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
        public void SetSize_WidthAndHeight_SetTheViewportIndependentlyAt1280PixelsPerMeter()
        {
            panel.SetSize(new Vector2(1.25f, 0.5625f)); // 1600 x 720 px

            Assert.AreEqual(new Vector2Int(1600, 720), panel.Viewport);
        }

        [Test]
        public void SetSize_WidthAndHeight_ClampToTheViewportLimits()
        {
            panel.SetSize(new Vector2(0.1f, 10f));

            Assert.AreEqual(new Vector2Int(640, 1080), panel.Viewport);
        }

        void SetField(string name, bool value)
        {
            var so = new UnityEditor.SerializedObject(panel);
            so.FindProperty(name).boolValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        [Test]
        public void SetSize_ByDefault_MovesThePanelToKeepTheTopLeftCornerInPlace()
        {
            go.transform.position = new Vector3(1f, 2f, 3f);
            panel.SetSize(0.5f); // the first size is applied in place
            var before = go.transform.position;

            panel.SetSize(0.75f);

            Assert.AreNotEqual(before, go.transform.position);
        }

        [Test]
        public void SetSize_WhenTheHostAppOwnsThePose_NeverMovesThePanel()
        {
            SetField("hostOwnsPose", true);
            go.transform.position = new Vector3(1f, 2f, 3f);
            go.transform.rotation = Quaternion.Euler(0f, 30f, 0f);

            panel.SetSize(0.5f);
            panel.SetSize(0.75f);
            panel.SetSize(new Vector2(0.8f, 0.6f));

            Assert.AreEqual(new Vector3(1f, 2f, 3f), go.transform.position);
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.Euler(0f, 30f, 0f), go.transform.rotation), 1e-3f);
        }

        [Test]
        public void SetSize_WhenConnected_ReLaysOutThePage()
        {
            Connect();
            server.WaitForCount("Emulation.setDeviceMetricsOverride", 1);

            panel.SetSize(0.675f);

            server.WaitForCount("Page.startScreencast", 2);
            var last = server.MessagesOf("Emulation.setDeviceMetricsOverride").Last();
            Assert.AreEqual(1024, (int)last.Params["width"]);
            Assert.AreEqual(576, (int)last.Params["height"]);
            var lastCast = server.MessagesOf("Page.startScreencast").Last();
            Assert.AreEqual(1536, (int)lastCast.Params["maxWidth"]);
            Assert.AreEqual(864, (int)lastCast.Params["maxHeight"]);
        }

        [Test]
        public void Prefab_DocumentScaleMatches1280PixelsPerMeter()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Packages/de.haw-kiel.de.xrwebview/Panel/BrowserPanel.prefab");
            Assert.IsNotNull(prefab);
            var document = prefab.transform.Find("Document");
            Assert.IsNotNull(document);
            float expected = 100f / 1280f;
            Assert.AreEqual(expected, document.localScale.x, 1e-6f);
            Assert.AreEqual(expected, document.localScale.y, 1e-6f);
            Assert.AreEqual(expected, document.localScale.z, 1e-6f);
        }
    }
}
