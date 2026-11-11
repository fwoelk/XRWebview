using NUnit.Framework;

namespace XRChromeWebview.Tests
{
    public class PointerFeedbackTests
    {
        static readonly HoverTarget None = HoverTarget.None;
        static readonly HoverTarget Clickable = new HoverTarget(HoverKind.Clickable, null);
        static readonly HoverTarget Link = new HoverTarget(HoverKind.Clickable, "https://example.com/a");
        static readonly HoverTarget TextField = new HoverTarget(HoverKind.TextField, null);

        [Test]
        public void Reticle_Idle_FollowsHoverTarget()
        {
            Assert.AreEqual(ReticleShape.Ring, PointerFeedback.Reticle(PointerState.Idle, None));
            Assert.AreEqual(ReticleShape.FilledRing, PointerFeedback.Reticle(PointerState.Idle, Clickable));
            Assert.AreEqual(ReticleShape.FilledRing, PointerFeedback.Reticle(PointerState.Idle, Link));
            Assert.AreEqual(ReticleShape.IBeam, PointerFeedback.Reticle(PointerState.Idle, TextField));
        }

        [TestCase(PointerState.Pressed)]
        [TestCase(PointerState.Dragging)]
        public void Reticle_WhilePressed_IsPressedWhateverIsUnderneath(PointerState state)
        {
            foreach (var hover in new[] { None, Clickable, TextField })
                Assert.AreEqual(ReticleShape.Pressed, PointerFeedback.Reticle(state, hover));
        }

        [Test]
        public void Reticle_WhileGrabbing_IsGrabWhateverIsUnderneath()
        {
            foreach (var hover in new[] { None, Clickable, TextField })
                Assert.AreEqual(ReticleShape.Grab, PointerFeedback.Reticle(PointerState.Grabbing, hover));
        }

        [Test]
        public void StatusLink_ShownOnlyOverALinkWhileNotGrabbing()
        {
            Assert.AreEqual("https://example.com/a", PointerFeedback.StatusLink(PointerState.Idle, Link));
            Assert.AreEqual("https://example.com/a", PointerFeedback.StatusLink(PointerState.Pressed, Link));
            Assert.IsNull(PointerFeedback.StatusLink(PointerState.Grabbing, Link));
            Assert.IsNull(PointerFeedback.StatusLink(PointerState.Idle, Clickable));
            Assert.IsNull(PointerFeedback.StatusLink(PointerState.Idle, None));
            Assert.IsNull(PointerFeedback.StatusLink(PointerState.Idle, TextField));
        }

        [Test]
        public void StatusBarText_ShowsLinkWhileConnected_AndClearsWithout()
        {
            Assert.AreEqual("https://example.com/a", StatusBarText.Format(ConnectionState.Connected, false, "https://example.com/a"));
            Assert.AreEqual("https://example.com/a", StatusBarText.Format(ConnectionState.Connected, true, "https://example.com/a"));
            Assert.AreEqual("Connected", StatusBarText.Format(ConnectionState.Connected, false, null));
            Assert.AreEqual("Connected", StatusBarText.Format(ConnectionState.Connected, false, ""));
        }

        [Test]
        public void StatusBarText_ConnectionProblemsWinOverLink()
        {
            Assert.AreEqual("Connection lost, retrying…", StatusBarText.Format(ConnectionState.Lost, false, "https://example.com/a"));
            Assert.AreEqual("Connecting…", StatusBarText.Format(ConnectionState.Connecting, false, "https://example.com/a"));
        }
    }
}
