using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using XRWebview.Editor;

namespace XRWebview.Tests
{
    /// <summary>A wheel scroll from the Backend moves a real page: the link under a still Pointer changes. Skipped when Chrome is not installed.</summary>
    public class ScrollRealChromeTests
    {
        const string Page = @"<!doctype html><html><body style='margin:0;height:5000px'>
<a href='https://example.com/top' style='position:absolute;left:100px;top:100px;width:200px;height:50px;display:block'>top</a>
<a href='https://example.com/far' style='position:absolute;left:100px;top:700px;width:200px;height:50px;display:block'>far</a>
</body></html>";

        ChromeLauncher launcher;
        CdpBackend backend;
        readonly List<HoverTarget> hovers = new List<HoverTarget>();
        bool loaded;

        [SetUp]
        public void SetUp()
        {
            if (!File.Exists(ChromeLauncher.DefaultChromePath)) Assert.Ignore("Chrome is not installed at " + ChromeLauncher.DefaultChromePath);
            hovers.Clear(); // the fixture instance is shared by all tests: reports of an earlier test's page must not count
            loaded = false;
            launcher = ChromeLauncher.Launch();
            backend = new CdpBackend(launcher.Endpoint);
            backend.HoverTargetChanged += hovers.Add;
            backend.Loaded += () => loaded = true;
            Assert.IsTrue(backend.ConnectAsync().Wait(10000));
            backend.Navigate("data:text/html," + Uri.EscapeDataString(Page));
            WaitPumped(() => loaded, "page load");
        }

        [TearDown]
        public void TearDown()
        {
            backend?.Dispose();
            launcher?.Dispose();
        }

        void WaitPumped(Func<bool> condition, string what)
        {
            var end = DateTime.UtcNow.AddSeconds(10);
            while (true)
            {
                backend.Pump();
                if (condition()) return;
                if (DateTime.UtcNow > end) Assert.Fail(what + " not seen within 10 s; hover reports: [" + string.Join(", ", hovers.ConvertAll(h => h.Kind + " " + h.Link)) + "]");
                Thread.Sleep(10);
            }
        }

        void WaitFor(double seconds)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < end) { backend.Pump(); Thread.Sleep(10); }
        }

        // Default Viewport is 1280x720 @ 1.5 dpr = 853x480 CSS pixels.
        static Vector2 Uv(float cssX, float cssY) => new Vector2(cssX / 853f, 1f - cssY / 480f);

        [Test]
        public void WheelScroll_MovesThePageUnderTheStillPointer()
        {
            var uv = Uv(200f, 125f); // on the top link
            backend.PointerMove(uv);
            WaitPumped(() => hovers.Count == 1 && hovers[0].Link == "https://example.com/top", "hover on the top link");

            backend.Scroll(uv, new Vector2(0f, 600f)); // the far link moves under the Pointer
            WaitPumped(() => hovers.Count >= 2 && hovers[hovers.Count - 1].Link == "https://example.com/far", "hover on the far link after the wheel scroll");
        }

        const string TapPage = @"<!doctype html><html><body style='margin:0;height:5000px'>
<input type='text' style='position:absolute;left:100px;top:450px;width:300px;height:40px;box-sizing:border-box'>
</body></html>";

        // A touch drag scrolls the page by the finger distance minus Chrome's touch slop (about 15 px, measured with scripts outside the
        // Editor: #36). After a 350 CSS px drag the text field at page y 450 to 490 is at screen y 100 to 140 minus the slop: a tap at y 125
        // focuses it when the scroll was 325 to 365 px.
        [Test]
        public void TouchDrag_ScrollsThePage_ByTheFingerDistanceMinusTheTouchSlop()
        {
            const float dragPixels = 350f, stepPixels = 14f, x = 400f, startY = 440f;
            bool focused = false;
            backend.EditableFocusChanged += editable => focused |= editable;
            loaded = false;
            backend.Navigate("data:text/html," + Uri.EscapeDataString(TapPage));
            WaitPumped(() => loaded, "page load");
            WaitFor(0.8); // Chrome takes touch input only after its first committed frame

            backend.TouchDown(Uv(x, startY));
            for (float moved = stepPixels; moved <= dragPixels; moved += stepPixels)
            {
                backend.TouchMove(Uv(x, startY - moved));
                Thread.Sleep(16); // one display frame per move, like the headset
                backend.Pump();
            }
            WaitFor(0.4); // the finger rests, so there is no fling after the release
            backend.TouchUp(Uv(x, startY - dragPixels));
            WaitFor(0.3);

            var tap = Uv(250f, 125f);
            backend.TouchDown(tap);
            backend.TouchUp(tap);
            WaitPumped(() => focused, "editable focus after the tap");
        }
    }
}
