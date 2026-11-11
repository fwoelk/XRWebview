using NUnit.Framework;
using UnityEngine;

namespace XRChromeWebview.Tests
{
    public class ControllerRayPointerTests
    {
        static readonly Vector2 A = new Vector2(0.25f, 0.75f);
        static readonly Vector2 B = new Vector2(0.5f, 0.5f);
        static readonly Vector2 Jitter = new Vector2(0.255f, 0.745f); // within the default drag threshold of A

        [Test]
        public void Hover_MovesPointerOnlyWhenTheHitChanges()
        {
            var p = new ControllerRayPointer();
            var s = p.Step(true, A, false, false);
            Assert.IsTrue(s.Move); Assert.AreEqual(A, s.Uv); Assert.IsFalse(s.Down); Assert.IsFalse(s.Up);
            Assert.IsFalse(p.Step(true, A, false, false).Move);
            Assert.IsTrue(p.Step(true, B, false, false).Move);
        }

        [Test]
        public void NoHit_ProducesNothing()
        {
            var p = new ControllerRayPointer();
            var s = p.Step(false, default, false, false);
            Assert.IsFalse(s.Move || s.Down || s.Up);
            Assert.AreEqual(Vector2.zero, s.Drag);
        }

        [Test]
        public void TriggerPressAndRelease_ClicksAtThePressPointOnRelease()
        {
            var p = new ControllerRayPointer();
            p.Step(true, A, false, false);
            var press = p.Step(true, A, true, false);
            Assert.IsFalse(press.Down); Assert.IsTrue(p.Pressed);
            var release = p.Step(true, A, false, false);
            Assert.IsTrue(release.Down); Assert.IsTrue(release.Up); Assert.AreEqual(A, release.Uv);
            Assert.IsFalse(p.Pressed);
        }

        [Test]
        public void RayJitterDuringAClick_StillClicksAtThePressPoint()
        {
            var p = new ControllerRayPointer();
            p.Step(true, A, true, false);
            var held = p.Step(true, Jitter, true, false);
            Assert.IsFalse(held.Move); Assert.AreEqual(Vector2.zero, held.Drag);
            var release = p.Step(true, Jitter, false, false);
            Assert.IsTrue(release.Down && release.Up); Assert.AreEqual(A, release.Uv);
        }

        [Test]
        public void TriggerHeldAndMoved_GrabsThePageWithoutClicking()
        {
            var p = new ControllerRayPointer();
            p.Step(true, A, true, false);
            var first = p.Step(true, B, true, false);
            Assert.AreEqual(B - A, first.Drag);
            Assert.IsTrue(first.Move); Assert.IsFalse(first.Down);
            var next = new Vector2(0.5f, 0.4f);
            Assert.AreEqual(next - B, p.Step(true, next, true, false).Drag);
            var release = p.Step(true, next, false, false);
            Assert.IsFalse(release.Down || release.Up); Assert.AreEqual(Vector2.zero, release.Drag);
            Assert.IsFalse(p.Pressed);
        }

        [Test]
        public void Grip_GrabsThePageRightAwayAndNeverClicks()
        {
            var p = new ControllerRayPointer();
            var press = p.Step(true, A, false, true);
            Assert.IsTrue(p.Pressed); Assert.AreEqual(Vector2.zero, press.Drag);
            Assert.AreEqual(Jitter - A, p.Step(true, Jitter, false, true).Drag); // no threshold for the grip
            var release = p.Step(true, Jitter, false, false);
            Assert.IsFalse(release.Down || release.Up);
        }

        [Test]
        public void DragOffThePanelAndBack_DoesNotJump()
        {
            var p = new ControllerRayPointer();
            p.Step(true, A, false, true);
            Assert.AreEqual(Vector2.zero, p.Step(false, default, false, true).Drag);
            Assert.AreEqual(Vector2.zero, p.Step(true, B, false, true).Drag);
            var next = new Vector2(0.5f, 0.6f);
            Assert.AreEqual(next - B, p.Step(true, next, false, true).Drag);
        }

        [Test]
        public void ReleasingAfterLeavingThePanel_DoesNotClick()
        {
            var p = new ControllerRayPointer();
            p.Step(true, A, true, false);
            p.Step(false, default, true, false);
            var release = p.Step(true, A, false, false);
            Assert.IsFalse(release.Down || release.Up);
        }

        [Test]
        public void ButtonHeldWhileSlidingOntoThePanel_DoesNotPressOrGrab()
        {
            var p = new ControllerRayPointer();
            p.Step(false, default, true, true);
            var s = p.Step(true, A, true, true);
            Assert.IsFalse(s.Down); Assert.IsFalse(p.Pressed);
            Assert.AreEqual(Vector2.zero, p.Step(true, B, true, true).Drag);
            Assert.IsFalse(p.Step(true, B, false, false).Up);
        }
    }
}
