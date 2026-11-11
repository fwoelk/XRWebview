using NUnit.Framework;
using UnityEngine;

namespace XRChromeWebview.Tests
{
    public class ControllerRayPointerTests
    {
        static readonly Vector2 A = new Vector2(0.25f, 0.75f);
        static readonly Vector2 B = new Vector2(0.5f, 0.5f);
        static readonly Vector2 Jitter = new Vector2(0.255f, 0.745f); // within the default drag threshold of A

        const float Dt = 0.016f;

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
        public void TriggerHeldAndMoved_IsAMouseDragFromThePressPoint()
        {
            var p = new ControllerRayPointer();
            p.Step(true, A, true, false);
            var first = p.Step(true, B, true, false);
            Assert.IsTrue(first.Down); Assert.AreEqual(A, first.PressUv);
            Assert.IsTrue(first.Move); Assert.AreEqual(B, first.Uv);
            Assert.AreEqual(Vector2.zero, first.Drag); // trigger never scrolls
            Assert.IsFalse(p.Grabbing); Assert.IsTrue(p.Pressed);
            var next = new Vector2(0.5f, 0.4f);
            var held = p.Step(true, next, true, false);
            Assert.IsTrue(held.Move && !held.Down && !held.Up); Assert.AreEqual(next, held.Uv);
            Assert.AreEqual(Vector2.zero, held.Drag);
            var release = p.Step(true, next, false, false);
            Assert.IsTrue(release.Up); Assert.IsFalse(release.Down); Assert.AreEqual(next, release.Uv);
            Assert.IsFalse(p.Pressed);
        }

        [Test]
        public void TriggerDragOffThePanel_StopsMovingAndReleasesAtTheLastPanelPoint()
        {
            var p = new ControllerRayPointer();
            p.Step(true, A, true, false);
            p.Step(true, B, true, false);
            Assert.IsFalse(p.Step(false, default, true, false).Move);
            var release = p.Step(false, default, false, false);
            Assert.IsTrue(release.Up); Assert.AreEqual(B, release.Uv);
        }

        [Test]
        public void GripRelease_WhileMoving_KeepsSlidingAndSlowsDown()
        {
            var p = new ControllerRayPointer();
            var uv = A;
            p.Step(true, uv, false, true, Dt);
            for (int i = 0; i < 5; i++) { uv += new Vector2(0, -0.01f); p.Step(true, uv, false, true, Dt); }
            Assert.IsTrue(p.Grabbing);
            var first = p.Step(true, uv, false, false, Dt);
            Assert.IsFalse(p.Pressed); Assert.IsFalse(first.Down || first.Up);
            Assert.Less(first.Drag.y, 0f);
            var second = p.Step(true, uv, false, false, Dt);
            Assert.Less(second.Drag.y, 0f);
            Assert.Less(Mathf.Abs(second.Drag.y), Mathf.Abs(first.Drag.y));
            Vector2 last = second.Drag;
            for (int i = 0; i < 600 && last != Vector2.zero; i++) last = p.Step(true, uv, false, false, Dt).Drag;
            Assert.AreEqual(Vector2.zero, last); // it comes to rest
        }

        [Test]
        public void GripRelease_WhileStill_DoesNotSlide()
        {
            var p = new ControllerRayPointer();
            p.Step(true, A, false, true, Dt);
            p.Step(true, B, false, true, Dt);
            for (int i = 0; i < 30; i++) p.Step(true, B, false, true, Dt);
            Assert.AreEqual(Vector2.zero, p.Step(true, B, false, false, Dt).Drag);
        }

        [Test]
        public void Momentum_StopsOnNewGripOrTriggerPress()
        {
            foreach (bool byGrip in new[] { true, false })
            {
                var p = new ControllerRayPointer();
                var uv = A;
                p.Step(true, uv, false, true, Dt);
                for (int i = 0; i < 5; i++) { uv += new Vector2(0, -0.01f); p.Step(true, uv, false, true, Dt); }
                p.Step(true, uv, false, false, Dt);
                Assert.Less(p.Step(true, uv, false, false, Dt).Drag.y, 0f);
                var stop = p.Step(true, uv, !byGrip, byGrip, Dt);
                Assert.AreEqual(Vector2.zero, stop.Drag);
                Assert.AreEqual(Vector2.zero, p.Step(true, uv, !byGrip, byGrip, Dt).Drag);
                p.Step(true, uv, false, false, Dt);
                Assert.AreEqual(Vector2.zero, p.Step(true, uv, false, false, Dt).Drag);
            }
        }

        [Test]
        public void Grip_GrabsThePageRightAwayAndNeverClicks()
        {
            var p = new ControllerRayPointer();
            var press = p.Step(true, A, false, true);
            Assert.IsTrue(p.Pressed); Assert.IsTrue(p.Grabbing); Assert.AreEqual(Vector2.zero, press.Drag);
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

        [Test]
        public void Current_ReportsIdlePressedDraggingAndGrabbing()
        {
            var p = new ControllerRayPointer();
            Assert.AreEqual(PointerState.Idle, p.Current);
            p.Step(true, A, true, false);
            Assert.AreEqual(PointerState.Pressed, p.Current);
            p.Step(true, B, true, false);
            Assert.AreEqual(PointerState.Dragging, p.Current);
            p.Step(true, B, false, false);
            Assert.AreEqual(PointerState.Idle, p.Current);
            p.Step(true, B, false, true);
            Assert.AreEqual(PointerState.Grabbing, p.Current);
        }
    }
}
