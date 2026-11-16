using NUnit.Framework;
using UnityEngine;

namespace XRChromeWebview.Tests
{
    public class PanelPointingTests
    {
        sealed class FakeSource : IPanelPointerSource
        {
            public bool HasPoint; public Vector3 Point;
            public bool Select => false;
            public bool BackPressedThisFrame => false;
            public bool TryGetPoint(out Vector3 world) { world = Point; return HasPoint; }
        }

        GameObject panel;

        [SetUp] public void SetUp()
        {
            panel = new GameObject("Panel");
            panel.transform.localScale = new Vector3(2f, 1f, 1f);
        }

        [TearDown] public void TearDown() => Object.DestroyImmediate(panel);

        [Test]
        public void PointOnThePanelPlane_IsGivenInMetersFromTheCenter()
        {
            var source = new FakeSource { HasPoint = true, Point = new Vector3(0.25f, -0.1f, 0f) };
            Assert.IsTrue(PanelPointing.TryLocal(source, panel.transform, out var local));
            Assert.AreEqual(0.25f, local.x, 1e-4f);
            Assert.AreEqual(-0.1f, local.y, 1e-4f);
        }

        [Test]
        public void PointInFrontOfThePanelToolbar_StillCounts()
        {
            var source = new FakeSource { HasPoint = true, Point = new Vector3(0f, 0f, -0.005f) };
            Assert.IsTrue(PanelPointing.TryLocal(source, panel.transform, out _));
        }

        [Test]
        public void PointFarFromThePanelPlane_IsNotOnThePanel()
        {
            var source = new FakeSource { HasPoint = true, Point = new Vector3(0f, 0f, -1f) };
            Assert.IsFalse(PanelPointing.TryLocal(source, panel.transform, out _));
        }

        [Test]
        public void SourcePointingAtNothing_IsNotOnThePanel()
            => Assert.IsFalse(PanelPointing.TryLocal(new FakeSource(), panel.transform, out _));
    }
}
