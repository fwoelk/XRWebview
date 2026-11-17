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

        [Test]
        public void Reticle_WhileTouching_IsPressedWhateverIsUnderneath()
        {
            foreach (var hover in new[] { None, Clickable, TextField })
                Assert.AreEqual(ReticleShape.Pressed, PointerFeedback.Reticle(PointerState.Touching, hover));
        }

        [Test]
        public void StatusLink_ShownOnlyOverALink()
        {
            Assert.AreEqual("https://example.com/a", PointerFeedback.StatusLink(Link));
            Assert.IsNull(PointerFeedback.StatusLink(Clickable));
            Assert.IsNull(PointerFeedback.StatusLink(None));
            Assert.IsNull(PointerFeedback.StatusLink(TextField));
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
