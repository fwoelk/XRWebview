using UnityEngine;

namespace XRWebview
{
    /// <summary>
    /// Vertical scroll position of the page's Scroll area, in CSS pixels. These are not Viewport pixels (both browsers render at about 1.5 times
    /// the density), so compare the values only with each other.
    /// </summary>
    public readonly struct BrowserScrollState
    {
        internal BrowserScrollState(float scrollOffset, float visibleHeight, float contentHeight)
        {
            ScrollOffset = scrollOffset;
            VisibleHeight = visibleHeight;
            ContentHeight = contentHeight;
        }

        /// <summary>Distance scrolled down from the top.</summary>
        public float ScrollOffset { get; }

        /// <summary>Height of the part that is visible at once.</summary>
        public float VisibleHeight { get; }

        /// <summary>Height of the whole content, as far as it is loaded now.</summary>
        public float ContentHeight { get; }

        // Browsers round the heights and report fractional offsets, so the ends are only exact to a pixel.
        const float Tolerance = 1f;

        float MaxOffset => ContentHeight - VisibleHeight;

        /// <summary>There is more content than is visible at once.</summary>
        public bool Scrollable => MaxOffset > Tolerance;

        /// <summary>At the top, or nothing to scroll.</summary>
        public bool AtTop => !Scrollable || ScrollOffset <= Tolerance;

        /// <summary>At the bottom of what is loaded now, or nothing to scroll.</summary>
        public bool AtBottom => !Scrollable || ScrollOffset >= MaxOffset - Tolerance;

        /// <summary>From 0 at the top to 1 at the bottom; 0 when there is nothing to scroll.</summary>
        public float Progress => Scrollable ? Mathf.Clamp01(ScrollOffset / MaxOffset) : 0f;
    }
}
