using NUnit.Framework;
using UnityEngine;

namespace XRChromeWebview.Tests
{
    public class ControllerRayPointerTests
    {
        static readonly Vector2 A = new Vector2(0.25f, 0.75f);
        static readonly Vector2 B = new Vector2(0.5f, 0.5f);

        [Test]
        public void Hover_MovesPointerOnlyWhenTheHitChanges()
        {
            var p = new ControllerRayPointer();
            var s = p.Step(true, A, false);
            Assert.IsTrue(s.Move); Assert.AreEqual(A, s.Uv); Assert.IsFalse(s.Down); Assert.IsFalse(s.Up);
            Assert.IsFalse(p.Step(true, A, false).Move);
            Assert.IsTrue(p.Step(true, B, false).Move);
        }

        [Test]
        public void NoHit_ProducesNothing()
        {
            var p = new ControllerRayPointer();
            var s = p.Step(false, default, false);
            Assert.IsFalse(s.Move || s.Down || s.Up);
        }

        [Test]
        public void TriggerPressOnPanel_MovesThenPressesAtTheHit()
        {
            var p = new ControllerRayPointer();
            p.Step(true, A, false);
            var s = p.Step(true, B, true);
            Assert.IsTrue(s.Move); Assert.IsTrue(s.Down); Assert.AreEqual(B, s.Uv);
        }

        [Test]
        public void ClickWithoutMoving_IsDownThenUpAtTheSamePoint()
        {
            var p = new ControllerRayPointer();
            p.Step(true, A, false);
            var down = p.Step(true, A, true);
            Assert.IsTrue(down.Down); Assert.IsFalse(down.Move);
            Assert.IsFalse(p.Step(true, A, true).Down); // held: no repeated press
            var up = p.Step(true, A, false);
            Assert.IsTrue(up.Up); Assert.AreEqual(A, up.Uv);
        }

        [Test]
        public void HoldAndMove_IsADrag()
        {
            var p = new ControllerRayPointer();
            p.Step(true, A, true);
            var s = p.Step(true, B, true);
            Assert.IsTrue(s.Move); Assert.AreEqual(B, s.Uv); Assert.IsFalse(s.Down); Assert.IsFalse(s.Up);
        }

        [Test]
        public void ReleaseOffThePanel_StillReleasesAtTheLastPoint()
        {
            var p = new ControllerRayPointer();
            p.Step(true, A, true);
            p.Step(true, B, true);
            Assert.IsFalse(p.Step(false, default, true).Move); // dragging off the Panel: pointer stays put
            var up = p.Step(false, default, false);
            Assert.IsTrue(up.Up); Assert.AreEqual(B, up.Uv);
            Assert.IsFalse(p.Step(false, default, false).Up);
        }

        [Test]
        public void TriggerHeldWhileSlidingOntoThePanel_DoesNotPress()
        {
            var p = new ControllerRayPointer();
            p.Step(false, default, true);
            var s = p.Step(true, A, true);
            Assert.IsFalse(s.Down);
            Assert.IsFalse(p.Step(true, B, false).Up);
        }
    }
}
