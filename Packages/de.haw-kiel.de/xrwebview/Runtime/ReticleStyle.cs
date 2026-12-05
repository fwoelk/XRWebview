using System;
using UnityEngine;

namespace XRWebview
{
    /// <summary>
    /// How the Reticle is drawn: colors, size, distance from the page and transition time. The defaults are the look the Reticle had before
    /// it could be styled. A Host app sets it on the Panel (<c>reticleStyle</c> in the Inspector, <c>BrowserPanel.ReticleStyle</c> in code).
    /// </summary>
    [Serializable]
    public sealed class ReticleStyle
    {
        [Tooltip("Ring while the Pointer is on the page and nothing is under it.")]
        public Color idleColor = new Color(1f, 1f, 0.878f);
        [Tooltip("Filled ring over something clickable, I-beam over a text field.")]
        public Color hoverColor = new Color(1f, 1f, 0.878f);
        [Tooltip("While the Touch is pressed.")]
        public Color pressedColor = new Color(1f, 0.55f, 0.1f);
        [Tooltip("Rim behind the shape, so it reads on light and dark pages alike.")]
        public Color outlineColor = Color.black;
        [Tooltip("Size of the ring in meters; the other shapes are scaled from it.")]
        public float diameter = 0.0046875f;
        [Tooltip("Distance in front of the page in meters.")]
        public float zOffset = 0.02f;
        [Tooltip("Seconds colors and size take to follow a change. 0 snaps.")]
        public float transitionSeconds = 0f;
    }

    /// <summary>Pure rules turning a <see cref="ReticleStyle"/> and a <see cref="ReticleShape"/> into what is drawn. <see cref="PanelReticle"/> only applies the result.</summary>
    internal static class ReticleLook
    {
        /// <summary>The size of a shape relative to <see cref="ReticleStyle.diameter"/>: the filled ring grows, the pressed dot shrinks.</summary>
        public static float ShapeScale(ReticleShape shape)
        {
            switch (shape)
            {
                case ReticleShape.FilledRing: return 1.4f;
                case ReticleShape.Pressed: return 0.7f;
                case ReticleShape.IBeam: return 1.3f;
                default: return 1f;
            }
        }

        public static float SizeMeters(ReticleStyle style, ReticleShape shape) => style.diameter * ShapeScale(shape);

        /// <summary>
        /// One frame of easing from <paramref name="current"/> towards <paramref name="target"/>: within 1% of the way after <paramref name="seconds"/>,
        /// whatever the frame rate. 0 seconds snaps.
        /// </summary>
        public static float Follow(float current, float target, float deltaTime, float seconds)
        {
            if (seconds <= 0f) return target;
            float step = 1f - Mathf.Exp(-4.6f * Mathf.Max(deltaTime, 0f) / seconds);
            return current + (target - current) * step;
        }

        public static Color Follow(Color current, Color target, float deltaTime, float seconds) =>
            new Color(Follow(current.r, target.r, deltaTime, seconds), Follow(current.g, target.g, deltaTime, seconds),
                      Follow(current.b, target.b, deltaTime, seconds), Follow(current.a, target.a, deltaTime, seconds));

        public static Color AccentColor(ReticleStyle style, ReticleShape shape)
        {
            switch (shape)
            {
                case ReticleShape.Pressed: return style.pressedColor;
                case ReticleShape.FilledRing:
                case ReticleShape.IBeam: return style.hoverColor;
                default: return style.idleColor;
            }
        }
    }
}
