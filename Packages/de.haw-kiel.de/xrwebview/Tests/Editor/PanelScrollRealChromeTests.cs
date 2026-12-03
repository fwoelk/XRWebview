using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using XRWebview.Editor;

namespace XRWebview.Tests
{
    /// <summary>Programmatic scrolling of a Panel moves the Scroll area of real pages, and the scroll state reports it. Skipped when Chrome is not installed.</summary>
    public class PanelScrollRealChromeTests
    {
        // The default Viewport is 1280x720 @ 1.5 dpr = 853x480 CSS pixels.
        const float PageHeight = 480f;

        ChromeLauncher launcher;
        GameObject go;
        BrowserPanel panel;

        [SetUp]
        public void SetUp()
        {
            if (!File.Exists(ChromeLauncher.DefaultChromePath)) Assert.Ignore("Chrome is not installed at " + ChromeLauncher.DefaultChromePath);
            launcher = ChromeLauncher.Launch();
            go = new GameObject("Panel");
            panel = go.AddComponent<BrowserPanel>();
        }

        [TearDown]
        public void TearDown()
        {
            if (panel != null) panel.Disconnect();
            if (go != null) UnityEngine.Object.DestroyImmediate(go);
            launcher?.Dispose();
        }

        static T Wait<T>(Func<T> start, string what) where T : Task
        {
            var task = BrowserPanelScrollTests.WithoutContext(start);
            Assert.IsTrue(task.Wait(10000), "Timed out: " + what);
            return task;
        }

        void Open(string body, string style = "")
        {
            panel.Navigate("data:text/html," + Uri.EscapeDataString(
                "<!doctype html><html><head><style>body{margin:0}" + style + "</style></head><body>" + body + "</body></html>"));
            Wait(() => panel.ConnectAsync(launcher.Endpoint), "Chrome start");
            // Not the Loaded event: it can still be the one of the blank page Chrome starts with.
            var end = DateTime.UtcNow.AddSeconds(10);
            while ((bool?)Wait(() => panel.Backend.EvaluateAsync("location.protocol === 'data:' && document.readyState === 'complete'"), "page state").Result != true)
            {
                if (DateTime.UtcNow > end) Assert.Fail("Timed out: page load");
                Thread.Sleep(10);
            }
        }

        BrowserScrollState State()
        {
            var state = Wait(() => panel.GetScrollStateAsync(), "scroll state").Result;
            Assert.IsTrue(state.HasValue, "no scroll state");
            return state.Value;
        }

        void AssertState(float offset, float visible, float content)
        {
            var s = State();
            Assert.AreEqual(offset, s.ScrollOffset, 1f, "offset");
            Assert.AreEqual(visible, s.VisibleHeight, 1f, "visible height");
            Assert.AreEqual(content, s.ContentHeight, 1f, "content height");
        }

        [Test]
        public void LongPage_ScrollsByFractionsAndToTheEnds_AndAQueryRightAfterSeesIt()
        {
            Open("<div style='height:4800px'></div>");
            AssertState(0f, PageHeight, 4800f);

            panel.ScrollByVisibleHeight(0.5f);
            AssertState(240f, PageHeight, 4800f);

            panel.ScrollByVisibleHeight(1f);
            panel.ScrollByVisibleHeight(-0.25f);
            AssertState(600f, PageHeight, 4800f);

            panel.ScrollToBottom();
            AssertState(4320f, PageHeight, 4800f);

            panel.ScrollToTop();
            AssertState(0f, PageHeight, 4800f);
        }

        [Test]
        public void PageWithSmoothScrolling_StillJumps()
        {
            Open("<div style='height:4800px'></div>", "html{scroll-behavior:smooth}");

            panel.ScrollToBottom();

            AssertState(4320f, PageHeight, 4800f);
        }

        [Test]
        public void PageWithInnerScrollers_ScrollsTheOneWithTheLargestVisibleArea()
        {
            // The off-screen drawer and the tall box clipped to a strip are larger than the main pane, but hardly or not visible.
            Open(@"<div style='position:absolute;left:0;top:0;width:200px;height:480px;overflow:auto'><div style='height:2000px'></div></div>
<div style='position:absolute;left:200px;top:0;width:600px;height:400px;overflow-y:auto'><div style='height:3000px'></div></div>
<div style='position:fixed;left:-900px;top:0;width:850px;height:480px;overflow:auto'><div style='height:5000px'></div></div>
<div style='position:absolute;left:0;top:400px;width:800px;height:50px;overflow:hidden'><div style='height:480px;overflow:auto'><div style='height:6000px'></div></div></div>",
                "html,body{height:100%;overflow:hidden}");
            AssertState(0f, 400f, 3000f);

            panel.ScrollByVisibleHeight(0.5f);
            AssertState(200f, 400f, 3000f);

            panel.ScrollToBottom();
            AssertState(2600f, 400f, 3000f);
        }

        [Test]
        public void ScrollablePage_IsTheScrollArea_EvenWithAnInnerScroller()
        {
            Open("<div style='height:470px;overflow:auto'><div style='height:3000px'></div></div><div style='height:1000px'></div>");

            AssertState(0f, PageHeight, 1470f);
        }

        [Test]
        public void ScrollerInAFixedDialog_OutsideItsParentsBox_IsFound()
        {
            Open("<div style='height:0;overflow:hidden'><div style='position:fixed;left:0;top:0;width:400px;height:300px;overflow:auto'><div style='height:900px'></div></div></div>",
                "body{overflow:hidden}");

            AssertState(0f, 300f, 900f);
        }

        [Test]
        public void AbsoluteScroller_OutsideAParentThatDoesNotContainIt_IsFound()
        {
            Open("<div style='height:0;overflow:hidden'><div style='position:absolute;left:0;top:0;width:400px;height:300px;overflow:auto'><div style='height:900px'></div></div></div>",
                "body{overflow:hidden}");

            AssertState(0f, 300f, 900f);
        }

        [Test]
        public void ReversedScroller_LikeAChat_HasItsTopAtTheOldestEntry()
        {
            Open("<div style='display:flex;flex-direction:column-reverse;height:300px;overflow:auto'><div style='height:900px;flex:none'></div></div>");
            AssertState(600f, 300f, 900f); // starts at the bottom
            Assert.IsTrue(State().AtBottom);

            panel.ScrollToTop();
            AssertState(0f, 300f, 900f);

            panel.ScrollByVisibleHeight(0.5f);
            AssertState(150f, 300f, 900f);

            panel.ScrollToBottom();
            AssertState(600f, 300f, 900f);
        }

        [Test]
        public void HiddenIframe_IsIgnored()
        {
            Open(@"<div style='width:300px;height:200px;overflow:auto'><div style='height:700px'></div></div>
<iframe style='visibility:hidden;display:block;border:0;width:700px;height:250px' srcdoc='<!doctype html><body style=""margin:0""><div style=""height:900px""></div>'></iframe>");

            AssertState(0f, 200f, 700f);
        }

        [Test]
        public void ScrollerInAShadowRoot_IsFound()
        {
            Open(@"<div id='host'></div><script>
document.getElementById('host').attachShadow({mode:'open'}).innerHTML = '<div style=""height:300px;overflow:auto""><div style=""height:900px""></div></div>';
</script>");

            panel.ScrollToBottom();

            AssertState(600f, 300f, 900f);
        }

        [Test]
        public void SameOriginIframe_IsFound_ButACrossOriginOneIsNot()
        {
            Open(@"<iframe style='display:block;border:0;width:400px;height:200px' srcdoc='<!doctype html><body style=""margin:0""><div style=""height:900px""></div>'></iframe>
<iframe style='display:block;border:0;width:800px;height:250px' src='data:text/html,<!doctype html><body style=""margin:0""><div style=""height:2000px""></div>'></iframe>");

            panel.ScrollToBottom();

            AssertState(700f, 200f, 900f);
        }

        [Test]
        public void ShortPage_IsNotScrollable()
        {
            Open("<p>short</p>");

            panel.ScrollByVisibleHeight(1f);

            AssertState(0f, PageHeight, PageHeight);
            Assert.IsFalse(State().Scrollable);
        }

        [Test]
        public void PageThatHidesItsOverflow_IsNotScrollable_AndStays()
        {
            Open("<div style='height:4800px'></div>", "body{overflow:hidden}");

            panel.ScrollToBottom();

            AssertState(0f, PageHeight, PageHeight);
        }
    }
}
