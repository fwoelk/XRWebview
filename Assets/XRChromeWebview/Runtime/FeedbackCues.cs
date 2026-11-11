namespace XRChromeWebview
{
    public enum HapticCue { None, Tick, Click, Grab }

    public enum SoundCue { None, Click, Grab, Release }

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
    /// transitions: hover-enter on a clickable (tick, no sound), press (click pulse and sound), grab start (pulse and sound)
    /// and grab end (sound only). Nothing continuous, so scrolling is silent.
    /// </summary>
    public sealed class FeedbackCueTracker
    {
        PointerState previous = PointerState.Idle;
        bool wasOverClickable;

        public FeedbackCues Step(bool overPanel, PointerState state, HoverTarget hover)
        {
            bool overClickable = overPanel && hover.Kind == HoverKind.Clickable;
            bool pressing = state == PointerState.Pressed || state == PointerState.Dragging;
            bool wasPressing = previous == PointerState.Pressed || previous == PointerState.Dragging;
            var cues = new FeedbackCues(HapticCue.None, SoundCue.None);

            if (state == PointerState.Grabbing && previous != PointerState.Grabbing)
                cues = new FeedbackCues(HapticCue.Grab, SoundCue.Grab);
            else if (previous == PointerState.Grabbing && state != PointerState.Grabbing)
                cues = new FeedbackCues(HapticCue.None, SoundCue.Release);
            else if (pressing && !wasPressing)
                cues = new FeedbackCues(HapticCue.Click, SoundCue.Click);
            else if (state == PointerState.Idle && overClickable && !wasOverClickable)
                cues = new FeedbackCues(HapticCue.Tick, SoundCue.None);

            previous = state;
            wasOverClickable = overClickable;
            return cues;
        }
    }
}
