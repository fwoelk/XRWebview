using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace XRWebview.Tests
{
    /// <summary>Programmatic scrolling and the scroll state of the Panel, against a fake Headset Browser and a fake CDP server. What the script does to a page: <see cref="PanelScrollRealChromeTests"/>.</summary>
    public class BrowserPanelScrollTests
    {
        GameObject go;
        BrowserPanel panel;
        FakeHeadsetWebView view;

        [SetUp]
        public void SetUp()
        {
            view = new FakeHeadsetWebView { IsReady = true };
            BrowserPanel.HeadsetPlatformOverride = true;
            BrowserPanel.HeadsetWebViewFactory = _ => view;
            go = new GameObject("Panel");
            panel = go.AddComponent<BrowserPanel>();
        }

        [TearDown]
        public void TearDown()
        {
            panel.Disconnect();
            UnityEngine.Object.DestroyImmediate(go);
            BrowserPanel.HeadsetPlatformOverride = null;
            BrowserPanel.HeadsetWebViewFactory = null;
        }

        // The test thread blocks while waiting, so the continuations must not be posted back to the Editor's synchronization context.
        internal static T WithoutContext<T>(Func<T> start)
        {
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try { return start(); }
            finally { SynchronizationContext.SetSynchronizationContext(context); }
        }

        Task<BrowserScrollState?> Query() => WithoutContext(() => panel.GetScrollStateAsync());

        static BrowserScrollState? Result(Task<BrowserScrollState?> query, int timeoutMs = 1000)
        {
            Assert.IsTrue(query.Wait(timeoutMs), "the query did not complete in time");
            return query.Result;
        }

        BrowserScrollState StateFor(string reply)
        {
            panel.StartBackendAsync();
            var query = Query();
            view.PendingScripts.Dequeue()(reply);
            var state = Result(query);
            Assert.IsTrue(state.HasValue);
            return state.Value;
        }

        [Test]
        public void ScrollState_InTheMiddle()
        {
            var s = StateFor("[250,500,1500.5]");

            Assert.AreEqual(250f, s.ScrollOffset);
            Assert.AreEqual(500f, s.VisibleHeight);
            Assert.AreEqual(1500.5f, s.ContentHeight);
            Assert.IsTrue(s.Scrollable);
            Assert.IsFalse(s.AtTop);
            Assert.IsFalse(s.AtBottom);
            Assert.AreEqual(0.25f, s.Progress, 0.001f);
        }

        [TestCase("[0,500,1500]", true, false, 0f)]
        [TestCase("[0.6,500,1500]", true, false, 0f)]
        [TestCase("[1000,500,1500]", false, true, 1f)]
        [TestCase("[999.3,500,1500]", false, true, 1f)]
        [TestCase("[1000.4,500,1500]", false, true, 1f)]
        public void ScrollState_AtTheEnds_AllowsOnePixel(string reply, bool atTop, bool atBottom, float progress)
        {
            var s = StateFor(reply);

            Assert.IsTrue(s.Scrollable);
            Assert.AreEqual(atTop, s.AtTop);
            Assert.AreEqual(atBottom, s.AtBottom);
            Assert.AreEqual(progress, s.Progress, 0.001f);
            Assert.LessOrEqual(s.Progress, 1f);
        }

        [TestCase("[0,500,500]")]
        [TestCase("[0,500,501]")]
        public void ScrollState_NothingToScroll_IsAtBothEnds(string reply)
        {
            var s = StateFor(reply);

            Assert.IsFalse(s.Scrollable);
            Assert.IsTrue(s.AtTop);
            Assert.IsTrue(s.AtBottom);
            Assert.AreEqual(0f, s.Progress);
        }

        [TestCase(null)]
        [TestCase("null")]
        [TestCase("not json")]
        [TestCase("[1,2]")]
        [TestCase("[1,2,\"x\"]")]
        public void ScrollState_UnusableReply_IsNull(string reply)
        {
            panel.StartBackendAsync();
            var query = Query();
            view.PendingScripts.Dequeue()(reply);

            Assert.IsNull(Result(query));
        }

        [Test]
        public void WithoutABackend_TheStateIsNull_AndScrollingDoesNothing()
        {
            Assert.IsNull(Result(Query()));
            Assert.DoesNotThrow(() => { panel.ScrollByVisibleHeight(1f); panel.ScrollToTop(); panel.ScrollToBottom(); });
        }

        [Test]
        public void WhileConnecting_TheStateIsNull_AndScrollingDoesNothing()
        {
            view.IsReady = false;
            panel.StartBackendAsync();

            Assert.IsNull(Result(Query()));
            panel.ScrollByVisibleHeight(1f);
            panel.ScrollToTop();
            panel.ScrollToBottom();

            CollectionAssert.DoesNotContain(view.Calls, "js");
        }

        [Test]
        public void ScrollState_WhenTheBrowserNeverAnswers_IsNullAfterTwoSeconds()
        {
            panel.StartBackendAsync();
            var query = Query();

            Assert.IsFalse(query.Wait(1500), "gave up too early");
            Assert.IsNull(Result(query, 1500));
        }

        [Test]
        public void ScrollState_WhenTheBackendGoesAwayMidQuery_IsNullAtOnce()
        {
            panel.StartBackendAsync();
            var query = Query();
            Assert.IsFalse(query.IsCompleted);

            panel.Disconnect(); // also what disabling the Panel does

            Assert.IsNull(Result(query));
        }

        [Test]
        public void ScrollState_WhenTheBackendIsSwitchedMidQuery_IsNullAtOnce()
        {
            using var server = new FakeCdpServer("page");
            var so = new UnityEditor.SerializedObject(panel);
            so.FindProperty("useEditorChrome").boolValue = false;
            so.FindProperty("endpoint").stringValue = server.Endpoint;
            so.ApplyModifiedPropertiesWithoutUndo();
            panel.StartBackendAsync();
            var query = Query();

            var switching = WithoutContext(() => { panel.RemoteBrowser = true; return panel.PendingStart; });

            Assert.IsNull(Result(query));
            Assert.IsTrue(switching.Wait(5000), "Timed out switching the Backend");
        }

        [Test]
        public void RemoteBrowser_PageNavigatesAwayMidQuery_StateIsNull_AndNoErrorCoversThePage()
        {
            using var server = new FakeCdpServer("page");
            Assert.IsTrue(WithoutContext(() => panel.ConnectAsync(server.Endpoint)).Wait(5000), "Timed out connecting");
            server.SetErrorReply("Runtime.evaluate", "Inspected target navigated or closed");
            int before = server.MessagesOf("Runtime.evaluate").Count;

            panel.ScrollToTop();
            Assert.IsNull(Result(Query()));

            server.WaitForCount("Runtime.evaluate", before + 2);
            panel.Pump();
            Assert.IsNull(panel.Message);
        }

        [Test]
        public void RemoteBrowser_LostConnection_StateIsNull_AndScrollingDoesNothing()
        {
            using var server = new FakeCdpServer("page");
            Assert.IsTrue(WithoutContext(() => panel.ConnectAsync(server.Endpoint)).Wait(5000), "Timed out connecting");
            server.DropConnections();
            var end = DateTime.UtcNow.AddSeconds(5);
            while (panel.Backend.IsConnected)
            {
                if (DateTime.UtcNow > end) Assert.Fail("Timed out: connection loss");
                Thread.Sleep(10);
            }

            Assert.IsNull(Result(Query()));
            Assert.DoesNotThrow(() => { panel.ScrollByVisibleHeight(1f); panel.ScrollToTop(); panel.ScrollToBottom(); });
        }
    }
}
