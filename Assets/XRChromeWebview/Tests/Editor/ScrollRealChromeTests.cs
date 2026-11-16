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

        ChromeLauncher launcher;
        CdpBackend backend;
        readonly List<HoverTarget> hovers = new List<HoverTarget>();
        bool loaded;

        [SetUp]
        public void SetUp()
        {
            if (!File.Exists(ChromeLauncher.DefaultChromePath)) Assert.Ignore("Chrome is not installed at " + ChromeLauncher.DefaultChromePath);
            launcher = ChromeLauncher.Launch();
            backend = new CdpBackend(launcher.Endpoint);
            backend.HoverTargetChanged += hovers.Add;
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
    }
}
