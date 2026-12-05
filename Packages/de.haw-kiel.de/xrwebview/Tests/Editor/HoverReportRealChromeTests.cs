using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using XRWebview.Editor;

namespace XRWebview.Tests
{
    /// <summary>Runs the injected page script in the real Editor Chrome against a small test page. Skipped when Chrome is not installed.</summary>
    public class HoverReportRealChromeTests
    {
        const string Page = @"<!doctype html><html><body style='margin:0;font:20px sans-serif'>
<a href='https://example.com/target' style='position:absolute;left:100px;top:100px;width:200px;height:50px;display:block'>link</a>
<button style='position:absolute;left:100px;top:200px;width:200px;height:50px'>button</button>
<input type='text' style='position:absolute;left:100px;top:300px;width:200px;height:50px;box-sizing:border-box'>
<div style='position:absolute;left:100px;top:400px;width:200px;height:50px'>plain text</div>
</body></html>";

        ChromeLauncher launcher;
        CdpBackend backend;
        readonly List<HoverTarget> hovers = new List<HoverTarget>();
        readonly List<bool> focuses = new List<bool>();
        bool loaded;

        [SetUp]
        public void SetUp()
        {
            if (!File.Exists(ChromeLauncher.DefaultChromePath)) Assert.Ignore("Chrome is not installed at " + ChromeLauncher.DefaultChromePath);
            hovers.Clear();
            focuses.Clear();
            loaded = false;
            launcher = ChromeLauncher.Launch();
            backend = new CdpBackend(launcher.Endpoint);
            backend.HoverTargetChanged += hovers.Add;
            backend.EditableFocusChanged += focuses.Add;
            backend.Loaded += () => loaded = true;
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
                if (DateTime.UtcNow > end) Assert.Fail("Condition not met");
                Thread.Sleep(10);
            }
        }

        // Centre of a CSS-pixel box starting at (x, y) in the default 1280x720 @ 1.5 dpr (853x480 CSS px) Viewport, as Panel texture coordinates.
        static Vector2 Uv(float x, float y) => new Vector2((x + 100f) / 853f, 1f - (y + 25f) / 480f);

        // A tap as the Panel sends it: touch events.
        void Tap(Vector2 uv)
        {
            backend.TouchDown(uv);
            backend.TouchUp(uv);
        }

        [Test]
        public void PageReports_HoverTargetAndFocus_ForLinkButtonTextFieldAndPlainText()
        {
            backend.PointerMove(Uv(100, 100));
            WaitPumped(() => hovers.Count == 1);
            Assert.AreEqual(HoverKind.Clickable, hovers[0].Kind);
            Assert.AreEqual("https://example.com/target", hovers[0].Link);

            backend.PointerMove(Uv(100, 200));
            WaitPumped(() => hovers.Count == 2);
            Assert.AreEqual(HoverKind.Clickable, hovers[1].Kind);
            Assert.IsNull(hovers[1].Link);

            backend.PointerMove(Uv(100, 300));
            WaitPumped(() => hovers.Count == 3);
            Assert.AreEqual(HoverKind.TextField, hovers[2].Kind);

            Tap(Uv(100, 300));
            WaitPumped(() => focuses.Count == 1);
            Assert.IsTrue(focuses[0]);

            backend.PointerMove(Uv(100, 400));
            WaitPumped(() => hovers.Count == 4);
            Assert.AreEqual(HoverKind.None, hovers[3].Kind);

            Tap(Uv(100, 400));
            WaitPumped(() => focuses.Count == 2);
            Assert.IsFalse(focuses[1]);

            // Reports are sent on change only: moving within the same Hover target adds nothing.
            backend.PointerMove(Uv(110, 400));
            Thread.Sleep(300);
            backend.Pump();
            Assert.AreEqual(4, hovers.Count);
        }

        [Test]
        public void MovingWithinATextField_ReportsTextFieldOnce_WithoutFlicker()
        {
            backend.PointerMove(Uv(100, 300));
            WaitPumped(() => hovers.Count == 1);
            Assert.AreEqual(HoverKind.TextField, hovers[0].Kind);

            // XRI sends a move every frame, also while the ray is still and while it drifts inside the field.
            for (int i = 0; i < 60; i++)
            {
                backend.PointerMove(Uv(100 + i % 7, 300 + i % 5));
                Thread.Sleep(8);
                backend.Pump();
            }
            Thread.Sleep(300);
            backend.Pump();

            Assert.AreEqual(1, hovers.Count, "the Hover target changed while the Pointer stayed in the text field");
        }

        [Test]
        public void MovingWithinAFocusedTextField_ReportsTextFieldOnce_WithoutFlicker()
        {
            backend.PointerMove(Uv(100, 300));
            WaitPumped(() => hovers.Count == 1);
            Tap(Uv(100, 300));
            WaitPumped(() => focuses.Count == 1);
            int before = hovers.Count;

            for (int i = 0; i < 60; i++)
            {
                backend.PointerMove(Uv(100 + i % 7, 300 + i % 5));
                Thread.Sleep(8);
                backend.Pump();
            }
            Thread.Sleep(300);
            backend.Pump();

            CollectionAssert.AreEqual(new[] { HoverKind.TextField }, hovers.GetRange(before - 1, hovers.Count - before + 1).ConvertAll(h => h.Kind));
        }

        [Test]
        public void HoveringATextField_DoesNotAddAnyElementToThePage()
        {
            int before = (int)backend.EvaluateAsync("document.documentElement.getElementsByTagName('*').length").Result;

            backend.PointerMove(Uv(100, 300));
            WaitPumped(() => hovers.Count == 1);
            Assert.AreEqual(HoverKind.TextField, hovers[0].Kind);

            int after = (int)backend.EvaluateAsync("document.documentElement.getElementsByTagName('*').length").Result;
            Assert.AreEqual(before, after, "the page script injected an element (outline) into the page");
        }

        [Test]
        public void MovingThePointerOffThePage_ClearsTheHoverTarget()
        {
            backend.PointerMove(Uv(100, 100));
            WaitPumped(() => hovers.Count == 1);
            Assert.AreEqual(HoverKind.Clickable, hovers[0].Kind);

            backend.PointerMove(PageTouchRouter.OffPage);

            WaitPumped(() => hovers.Count == 2);
            Assert.AreEqual(HoverKind.None, hovers[1].Kind);
        }
    }
}
