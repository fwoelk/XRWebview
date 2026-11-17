using NUnit.Framework;
using UnityEngine;

namespace XRChromeWebview.Tests
{
    public class PageTouchRouterTests
    {
        RecordingBackend backend;
        double now;
        PageTouchRouter router;

        static readonly Vector2 A = new Vector2(0.25f, 0.5f), B = new Vector2(0.75f, 0.5f);
        static readonly Vector2 OffPage = PageTouchRouter.OffPage;
        static string OffPageMove => $"move {OffPage.x:0.##},{OffPage.y:0.##}";

        [SetUp]
        public void SetUp()
        {
            backend = new RecordingBackend();
            now = 100.0;
            router = new PageTouchRouter(() => backend, () => now, 0.2f, 1200f);
        }

        [Test]
        public void Press_StartsATouchAtTheUvWithTheFrameTimestamp()
        {
            Assert.IsTrue(router.Down(1, A));

            CollectionAssert.AreEqual(new[] { "down 0.25,0.5 @100" }, backend.Calls);
            Assert.IsTrue(router.Touching);
            Assert.AreEqual(1, router.TouchPointer);
        }

        [Test]
        public void MoveAndRelease_OfTheOwner_AreTouchMoveAndTouchEnd_NoMouseMoves()
        {
            router.Down(1, A);
            now = 100.016;
            router.Move(1, B);
            now = 100.032;
            Assert.IsTrue(router.Up(1, B));

            CollectionAssert.AreEqual(new[] { "down 0.25,0.5 @100", "touchmove 0.75,0.5 @100.016", "up 0.75,0.5 @100.032" }, backend.Calls);
            Assert.IsFalse(router.Touching);
        }

        [Test]
        public void MoveWithoutATouch_IsAMouseMoveForHover()
        {
            router.Move(1, A);

            CollectionAssert.AreEqual(new[] { "move 0.25,0.5" }, backend.Calls);
        }

        [Test]
        public void SecondPointerPressing_WhileFirstOwnsTheTouch_IsIgnored()
        {
            router.Down(1, A);
            backend.Calls.Clear();

            Assert.IsFalse(router.Down(2, B));
            router.Move(2, A);
            Assert.IsFalse(router.Up(2, A));

            CollectionAssert.IsEmpty(backend.Calls);
            Assert.AreEqual(1, router.TouchPointer);
        }

        [Test]
        public void TheOwnersTouchSurvivesTheOtherPointersRelease()
        {
            router.Down(1, A);
            router.Down(2, B);
            router.Up(2, B);
            backend.Calls.Clear();

            router.Move(1, B);

            CollectionAssert.AreEqual(new[] { "touchmove 0.75,0.5 @100" }, backend.Calls);
        }

        [Test]
        public void AfterTheOwnerReleases_TheOtherPointerCanPress()
        {
            router.Down(1, A);
            router.Up(1, A);
            backend.Calls.Clear();

            Assert.IsTrue(router.Down(2, B));

            CollectionAssert.AreEqual(new[] { "down 0.75,0.5 @100" }, backend.Calls);
            Assert.AreEqual(2, router.TouchPointer);
        }

        [Test]
        public void HoverFollowsTheMostRecentlyMovedPointer()
        {
            var a2 = new Vector2(0.3f, 0.5f);
            router.Move(1, A);
            router.Move(2, B);
            router.Move(1, a2);

            CollectionAssert.AreEqual(new[] { "move 0.25,0.5", "move 0.75,0.5", "move 0.3,0.5" }, backend.Calls);
            Assert.IsTrue(router.TryGetPointer(out var uv));
            Assert.AreEqual(a2, uv);
        }

        [Test]
        public void AStillPointer_ResendingItsPosition_DoesNotTakeTheHoverBack()
        {
            // XRI sends a move for every pointer every frame, also for a resting hand.
            router.Move(1, A);
            router.Move(2, B);
            backend.Calls.Clear();

            for (int i = 0; i < 3; i++)
            {
                router.Move(1, A + new Vector2(0.0001f, 0f));
                router.Move(2, B);
            }

            CollectionAssert.AreEqual(new[] { "move 0.75,0.5", "move 0.75,0.5", "move 0.75,0.5" }, backend.Calls);
            Assert.IsTrue(router.TryGetPointer(out var uv));
            Assert.AreEqual(B, uv);
        }

        [Test]
        public void WhileTouching_TheReticleStaysWithTheOwner()
        {
            router.Down(1, A);
            router.Move(2, B);

            Assert.IsTrue(router.TryGetPointer(out var uv));
            Assert.AreEqual(A, uv);
        }

        [Test]
        public void Leaving_ClearsTheHoverByMovingThePointerOffThePage()
        {
            router.Move(1, A);
            backend.Calls.Clear();

            router.Leave(1);

            CollectionAssert.AreEqual(new[] { OffPageMove }, backend.Calls);
            Assert.IsFalse(router.TryGetPointer(out _));
        }

        [Test]
        public void Leaving_OfAPointerThatIsNotTheHoverPointer_ChangesNothing()
        {
            router.Move(1, A);
            router.Move(2, B);
            backend.Calls.Clear();

            router.Leave(1);

            CollectionAssert.IsEmpty(backend.Calls);
            Assert.IsTrue(router.TryGetPointer(out var uv));
            Assert.AreEqual(B, uv);
        }

        [Test]
        public void Leaving_WhileAnotherPointerTouches_DoesNotMoveTheMouse()
        {
            router.Move(1, A);
            router.Down(2, B);
            backend.Calls.Clear();

            router.Leave(1);

            CollectionAssert.IsEmpty(backend.Calls);
        }

        [Test]
        public void TheOwnerLeaving_KeepsTheTouchUntilXrisRelease_ThenClearsHover()
        {
            router.Down(1, A);
            backend.Calls.Clear();

            router.Leave(1);
            CollectionAssert.IsEmpty(backend.Calls);
            Assert.IsTrue(router.Touching);

            router.Up(1, new Vector2(1f, 0f)); // clamped to the page edge by the caller

            CollectionAssert.AreEqual(new[] { "up 1,0 @100", OffPageMove }, backend.Calls);
            Assert.IsFalse(router.Touching);
        }

        [Test]
        public void ReleaseOnThePage_KeepsThePointerOnThePage()
        {
            router.Down(1, A);
            router.Up(1, A);

            CollectionAssert.AreEqual(new[] { "down 0.25,0.5 @100", "up 0.25,0.5 @100" }, backend.Calls);
            Assert.IsTrue(router.TryGetPointer(out _));
        }

        [Test]
        public void WithoutAConnectedBackend_NothingIsAccepted()
        {
            backend = null;

            Assert.IsFalse(router.Down(1, A));
            router.Move(1, A);
            Assert.IsFalse(router.Up(1, A));
            Assert.IsFalse(router.Touching);
        }

        [Test]
        public void Cancel_EndsTheTouchAtItsLastPosition()
        {
            router.Down(1, A);
            router.Move(1, B);
            backend.Calls.Clear();

            Assert.IsTrue(router.Cancel(1));

            CollectionAssert.AreEqual(new[] { "up 0.75,0.5 @100" }, backend.Calls);
            Assert.IsFalse(router.Touching);
        }

        [Test]
        public void ThumbstickWheel_ScrollsAtThePointerInPagePixelsPerSecond()
        {
            router.Move(1, A);
            backend.Calls.Clear();

            router.Wheel(new Vector2(0f, -1f), 0.5f); // XRI sends minus the stick: stick up is wheel -y

            CollectionAssert.AreEqual(new[] { "scroll 0.25,0.5 0,-600" }, backend.Calls);
        }

        [Test]
        public void ThumbstickWheel_InsideTheDeadzone_OrWithoutAPointer_SendsNothing()
        {
            router.Wheel(new Vector2(0f, -1f), 0.5f);
            router.Move(1, A);
            backend.Calls.Clear();
            router.Wheel(new Vector2(0f, -0.1f), 0.5f);

            CollectionAssert.IsEmpty(backend.Calls);
        }
    }
}
