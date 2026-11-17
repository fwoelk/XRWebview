namespace XRChromeWebview
{
    public enum HapticCue { None, Tick, Click }

    public enum SoundCue { None, Click }

    public readonly struct FeedbackCues
    {
        public readonly HapticCue Haptic;
        public readonly SoundCue Sound;

        public FeedbackCues(HapticCue haptic, SoundCue sound)
        {
            Haptic = haptic;
            Sound = sound;
        }
    }

    /// <summary>
    /// Decides which haptic and sound cues to fire from the Pointer state and Hover target seen each frame. Cues fire only on
    /// transitions: hover-enter on a clickable (tick, no sound) and the start of a Touch (click pulse and sound). Nothing
    /// continuous, so scrolling is silent.
    /// </summary>
    public sealed class FeedbackCueTracker
    {
        PointerState previous = PointerState.Idle;
        bool wasOverClickable;

        public FeedbackCues Step(bool overPanel, PointerState state, HoverTarget hover)
        {
            bool overClickable = overPanel && hover.Kind == HoverKind.Clickable;
            bool touching = state == PointerState.Touching;
            var cues = new FeedbackCues(HapticCue.None, SoundCue.None);

            if (touching && previous != PointerState.Touching)
                cues = new FeedbackCues(HapticCue.Click, SoundCue.Click);
            else if (state == PointerState.Idle && overClickable && !wasOverClickable)
                cues = new FeedbackCues(HapticCue.Tick, SoundCue.None);

            previous = state;
            wasOverClickable = overClickable;
            return cues;
        }
    }
}
