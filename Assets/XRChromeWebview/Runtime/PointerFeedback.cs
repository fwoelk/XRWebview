namespace XRChromeWebview
{
    public enum HoverKind { None, Clickable, TextField }

    /// <summary>What the page reports under the Pointer: its kind, and the address when it is (inside) a link.</summary>
    public readonly struct HoverTarget
    {
        public readonly HoverKind Kind;
        public readonly string Link;

        public HoverTarget(HoverKind kind, string link)
        {
            Kind = kind;
            Link = string.IsNullOrEmpty(link) ? null : link;
        }

        public static HoverTarget None => default;
    }

    public enum PointerState { Idle, Pressed, Dragging, Grabbing }

    public enum ReticleShape { Ring, FilledRing, IBeam, Pressed, Grab }

    /// <summary>Pure rules turning Pointer state and Hover target into what the user sees. Unity components only apply the result.</summary>
    public static class PointerFeedback
    {
        public static ReticleShape Reticle(PointerState state, HoverTarget hover)
        {
            switch (state)
            {
                case PointerState.Grabbing: return ReticleShape.Grab;
                case PointerState.Pressed:
                case PointerState.Dragging: return ReticleShape.Pressed;
            }
            switch (hover.Kind)
            {
                case HoverKind.Clickable: return ReticleShape.FilledRing;
                case HoverKind.TextField: return ReticleShape.IBeam;
                default: return ReticleShape.Ring;
            }
        }

        /// <summary>The link address for the Status Bar, or null when the Pointer is not over a link (or the page is being grabbed).</summary>
        public static string StatusLink(PointerState state, HoverTarget hover) =>
            state == PointerState.Grabbing ? null : hover.Link;
    }
}
