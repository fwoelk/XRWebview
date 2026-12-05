using NUnit.Framework;
using UnityEngine;

namespace XRWebview.Tests
{
    /// <summary>Which controller gets a hover or click haptic. The impulse itself is only felt on the headset.</summary>
    public class HapticHandTests
    {
        static readonly Vector3 LeftHit = new Vector3(-0.3f, 1.4f, 1.5f), RightHit = new Vector3(0.3f, 1.4f, 1.5f);

        [Test]
        public void Choose_PicksTheHandWhoseRayHitIsNearestTheCue()
        {
            var pointing = new[] { new PointingHand(HapticHand.Left, LeftHit), new PointingHand(HapticHand.Right, RightHit) };

            Assert.AreEqual(HapticHand.Left, HapticHandRule.Choose(pointing, LeftHit + Vector3.up * 0.01f));
            Assert.AreEqual(HapticHand.Right, HapticHandRule.Choose(pointing, RightHit + Vector3.up * 0.01f));
        }

        [Test]
        public void Choose_WithoutAnyPointingHand_KeepsTheRightHand()
        {
            Assert.AreEqual(HapticHand.Right, HapticHandRule.Choose(new PointingHand[0], LeftHit));
        }

        [Test]
        public void Choose_IgnoresPointersWithoutAHand()
        {
            var onlyUnknown = new[] { new PointingHand(HapticHand.None, LeftHit) };
            Assert.AreEqual(HapticHand.Right, HapticHandRule.Choose(onlyUnknown, LeftHit), "a mouse is not a hand: the right hand, as before");

            var mixed = new[] { new PointingHand(HapticHand.None, LeftHit), new PointingHand(HapticHand.Left, RightHit) };
            Assert.AreEqual(HapticHand.Left, HapticHandRule.Choose(mixed, LeftHit), "the nearest pointer with a hand wins, not the nearest pointer");
        }

        static readonly Vector2 PageSize = new Vector2(1.28f, 0.72f);

        [Test]
        public void TryHitPage_RayAtThePage_HitsWhereItCrossesThePagePlane()
        {
            // Panel space: the page lies in z = 0, the viewer is on the negative z side.
            bool hit = PanelInputMapping.TryHitPage(new Vector3(0.1f, 0.2f, -1f), new Vector3(0f, 0f, 1f), PageSize, out var local);

            Assert.IsTrue(hit);
            Assert.AreEqual(0.1f, local.x, 1e-5f);
            Assert.AreEqual(0.2f, local.y, 1e-5f);
            Assert.AreEqual(0f, local.z, 1e-5f);
        }

        [Test]
        public void TryHitPage_MissesBehindOutsideAndParallel()
        {
            Assert.IsFalse(PanelInputMapping.TryHitPage(new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, -1f), PageSize, out _), "pointing away from the page");
            Assert.IsFalse(PanelInputMapping.TryHitPage(new Vector3(2f, 0f, -1f), new Vector3(0f, 0f, 1f), PageSize, out _), "crosses the plane beside the page");
            Assert.IsFalse(PanelInputMapping.TryHitPage(new Vector3(0f, 0f, -1f), new Vector3(1f, 0f, 0f), PageSize, out _), "parallel to the page");
        }
    }
}
