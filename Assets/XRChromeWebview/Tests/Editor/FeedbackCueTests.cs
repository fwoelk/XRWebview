using NUnit.Framework;

namespace XRChromeWebview.Tests
{
    public class FeedbackCueTests
    {
        static readonly HoverTarget None = HoverTarget.None;
        static readonly HoverTarget Clickable = new HoverTarget(HoverKind.Clickable, null);
        static readonly HoverTarget Link = new HoverTarget(HoverKind.Clickable, "https://example.com/a");
        static readonly HoverTarget TextField = new HoverTarget(HoverKind.TextField, null);

        static void Expect(FeedbackCues cues, HapticCue haptic, SoundCue sound)
        {
            Assert.AreEqual(haptic, cues.Haptic);
            Assert.AreEqual(sound, cues.Sound);
        }

        [Test]
        public void HoverEnterOnClickable_TicksOnce_WithoutSound()
        {
            var t = new FeedbackCueTracker();
            Expect(t.Step(true, PointerState.Idle, None), HapticCue.None, SoundCue.None);
            Expect(t.Step(true, PointerState.Idle, Clickable), HapticCue.Tick, SoundCue.None);
            Expect(t.Step(true, PointerState.Idle, Clickable), HapticCue.None, SoundCue.None);
            Expect(t.Step(true, PointerState.Idle, Link), HapticCue.None, SoundCue.None);
        }

        [Test]
        public void HoverOverTextFieldOrNothing_NeverTicks()
        {
            var t = new FeedbackCueTracker();
            Expect(t.Step(true, PointerState.Idle, TextField), HapticCue.None, SoundCue.None);
            Expect(t.Step(true, PointerState.Idle, None), HapticCue.None, SoundCue.None);
        }

        [Test]
        public void LeavingAndReenteringAClickable_TicksAgain()
        {
            var t = new FeedbackCueTracker();
            t.Step(true, PointerState.Idle, Clickable);
            Expect(t.Step(true, PointerState.Idle, None), HapticCue.None, SoundCue.None);
            Expect(t.Step(true, PointerState.Idle, Clickable), HapticCue.Tick, SoundCue.None);
            t.Step(false, PointerState.Idle, None);
            Expect(t.Step(true, PointerState.Idle, Clickable), HapticCue.Tick, SoundCue.None);
        }

        [Test]
        public void Click_PulsesAndSoundsOnPressOnly()
        {
            var t = new FeedbackCueTracker();
            t.Step(true, PointerState.Idle, Clickable);
            Expect(t.Step(true, PointerState.Pressed, Clickable), HapticCue.Click, SoundCue.Click);
            Expect(t.Step(true, PointerState.Pressed, Clickable), HapticCue.None, SoundCue.None);
            Expect(t.Step(true, PointerState.Dragging, Clickable), HapticCue.None, SoundCue.None);
            // Releasing back onto the same clickable is not a new hover-enter.
            Expect(t.Step(true, PointerState.Idle, Clickable), HapticCue.None, SoundCue.None);
        }

        [Test]
        public void Click_OnPlainContent_StillConfirms()
        {
            var t = new FeedbackCueTracker();
            Expect(t.Step(true, PointerState.Pressed, None), HapticCue.Click, SoundCue.Click);
        }

        [Test]
        public void HoveringOntoAClickableWhilePressed_DoesNotTick()
        {
            var t = new FeedbackCueTracker();
            t.Step(true, PointerState.Pressed, None);
            Expect(t.Step(true, PointerState.Dragging, Clickable), HapticCue.None, SoundCue.None);
            Expect(t.Step(true, PointerState.Idle, Clickable), HapticCue.None, SoundCue.None);
        }

        [Test]
        public void Grab_StartPulsesWithSound_EndSoundsOnly_NothingWhileScrolling()
        {
            var t = new FeedbackCueTracker();
            Expect(t.Step(true, PointerState.Grabbing, None), HapticCue.Grab, SoundCue.Grab);
            for (int i = 0; i < 5; i++)
                Expect(t.Step(true, PointerState.Grabbing, Clickable), HapticCue.None, SoundCue.None);
            Expect(t.Step(true, PointerState.Idle, Clickable), HapticCue.None, SoundCue.Release);
            Expect(t.Step(true, PointerState.Idle, Clickable), HapticCue.None, SoundCue.None);
        }

        [Test]
        public void GrabEnd_AfterLeavingPanel_StillReleases()
        {
            var t = new FeedbackCueTracker();
            t.Step(true, PointerState.Grabbing, None);
            Expect(t.Step(false, PointerState.Idle, None), HapticCue.None, SoundCue.Release);
        }

        [Test]
        public void NotOverPanel_NoHoverTick()
        {
            var t = new FeedbackCueTracker();
            Expect(t.Step(false, PointerState.Idle, Clickable), HapticCue.None, SoundCue.None);
        }
    }
}
