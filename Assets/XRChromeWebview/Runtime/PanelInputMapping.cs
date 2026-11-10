using System.Text;
using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>Pure mapping helpers between Editor mouse/keyboard input and Backend input.</summary>
    public static class PanelInputMapping
    {
        /// <summary>Drops control characters (\r, \b, \t, ...): Enter, Backspace and Tab are sent as Key events instead.</summary>
        public static string FilterText(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
                if (!char.IsControl(c)) sb.Append(c);
            return sb.ToString();
        }

        /// <summary>Input System scroll (wheel up = positive y, right = positive x) to CDP wheel delta in page pixels (positive y = page down).</summary>
        public static Vector2 ScrollDelta(Vector2 inputScroll, float pixelsPerUnit) =>
            new Vector2(inputScroll.x, -inputScroll.y) * pixelsPerUnit;

        /// <summary>
        /// Thumbstick deflection held for <paramref name="deltaTime"/> to CDP wheel delta in page pixels. Push up scrolls the page up,
        /// like a wheel up. Radial deadzone; speed ramps from zero at the deadzone edge to <paramref name="pixelsPerSecond"/> at full deflection.
        /// </summary>
        public static Vector2 ThumbstickScroll(Vector2 stick, float deadzone, float pixelsPerSecond, float deltaTime)
        {
            float mag = stick.magnitude;
            if (mag <= deadzone) return Vector2.zero;
            float speed = (Mathf.Min(mag, 1f) - deadzone) / (1f - deadzone);
            return ScrollDelta(stick / mag * speed, pixelsPerSecond * deltaTime);
        }
    }
}
