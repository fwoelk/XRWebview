using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using XRChromeWebview.Editor;

namespace XRChromeWebview.Tests
{
    /// <summary>A wheel scroll from the Backend moves a real page: the link under a still Pointer changes. Skipped when Chrome is not installed.</summary>
    public class ScrollRealChromeTests
    {
        const string Page = @"<!doctype html><html><body style='margin:0;height:5000px'>
<a href='https://example.com/top' style='position:absolute;left:100px;top:100px;width:200px;height:50px;display:block'>top</a>
<a href='https://example.com/far' style='position:absolute;left:100px;top:700px;width:200px;height:50px;display:block'>far</a>
</body></html>";

        // The scroll position shows up as the page title.
        const string DragPage = @"<!doctype html><html><body style='margin:0;height:5000px'>
<script>onscroll=function(){document.title='y'+Math.round(scrollY)}</script>
</body></html>";

        ChromeLauncher launcher;
        CdpBackend backend;
        readonly List<HoverTarget> hovers = new List<HoverTarget>();
        readonly List<string> titles = new List<string>();
        bool loaded;

        [SetUp]
        public void SetUp()
        {
            if (!File.Exists(ChromeLauncher.DefaultChromePath)) Assert.Ignore("Chrome is not installed at " + ChromeLauncher.DefaultChromePath);
            launcher = ChromeLauncher.Launch();
            backend = new CdpBackend(launcher.Endpoint);
            backend.HoverTargetChanged += hovers.Add;
            backend.Loaded += () => loaded = true;
            backend.TitleChanged += titles.Add;
            Assert.IsTrue(backend.ConnectAsync().Wait(10000));
            backend.Navigate("data:text/html," + Uri.EscapeDataString(Page));
            WaitPumped(() => loaded);
        }

        [TearDown]
        public void TearDown()
        {
            backend?.Dispose();
            launcher?.Dispose();
        }

        void WaitPumped(Func<bool> condition)
        {
            var end = DateTime.UtcNow.AddSeconds(10);
            while (true)
            {
                backend.Pump();
                if (condition()) return;
                if (DateTime.UtcNow > end) Assert.Fail("Condition not met, hovers: " + hovers.Count);
                Thread.Sleep(10);
            }
        }

        [Test]
        public void WheelScroll_MovesThePageUnderTheStillPointer()
        {
            var uv = new Vector2(200f / 1280f, 1f - 125f / 720f); // on the top link
            backend.PointerMove(uv);
            WaitPumped(() => hovers.Count == 1 && hovers[0].Link == "https://example.com/top");

            backend.Scroll(uv, new Vector2(0f, 600f)); // the far link moves under the Pointer
            WaitPumped(() => hovers.Count >= 2 && hovers[hovers.Count - 1].Link == "https://example.com/far");
        }

        [Test]
        public void TouchDrag_ScrollsThePage_AndLosesOnlyTheTouchSlop()
        {
            const float dragPixels = 600f, stepPixels = 20f;
            const float x = 600f, startY = 650f;
            Vector2 Uv(float y) => new Vector2(x / 1280f, 1f - y / 720f);

            loaded = false;
            backend.Navigate("data:text/html," + Uri.EscapeDataString(DragPage));
            WaitPumped(() => loaded);
            backend.TouchDown(Uv(startY), Timestamp());
            for (float moved = stepPixels; moved <= dragPixels; moved += stepPixels)
            {
                backend.TouchMove(Uv(startY - moved), Timestamp());
                Thread.Sleep(16); // one display frame per move, like the headset
                backend.Pump();
            }
            // The page follows the finger until it stands still: wait for the scroll position to settle.
            bool settled = false;
            var end = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < end && !settled)
            {
                backend.Pump();
                int now = titles.Count;
                Thread.Sleep(300);
                backend.Pump();
                settled = titles.Exists(t => t.StartsWith("y")) && titles.Count == now;
            }
            Assert.IsTrue(settled, "the page never scrolled");
            int scrolled = int.Parse(titles.FindLast(t => t.StartsWith("y")).Substring(1)); // the first titles are the page's address
            float slop = dragPixels - scrolled;
            TestContext.WriteLine($"touch slop: the finger moved {dragPixels} px, the page scrolled {scrolled} px, offset {slop} px");
            backend.TouchUp(Uv(startY - dragPixels), Timestamp());

            Assert.GreaterOrEqual(slop, 0f, "the page scrolled further than the finger");
            Assert.LessOrEqual(slop, 30f, "the page lags the finger by more than the expected touch slop");
        }

        static double Timestamp() => (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
    }
}
