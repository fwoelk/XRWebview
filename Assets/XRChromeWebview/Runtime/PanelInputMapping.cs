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

        const float PanelSurfaceTolerance = 0.05f;

        /// <summary>Point in the Panel's local (Quad mesh) space to texture coordinates; false when the point is not on the Panel's surface.</summary>
        public static bool TryPanelUv(Vector3 local, out Vector2 uv)
        {
            uv = new Vector2(local.x + 0.5f, local.y + 0.5f);
            return Mathf.Abs(local.z) <= PanelSurfaceTolerance && uv.x >= 0f && uv.x <= 1f && uv.y >= 0f && uv.y <= 1f;
        }

        /// <summary>Input System scroll (wheel up = positive y, right = positive x) to CDP wheel delta in page pixels (positive y = page down).</summary>
        public static Vector2 ScrollDelta(Vector2 inputScroll, float pixelsPerUnit) =>
            new Vector2(inputScroll.x, -inputScroll.y) * pixelsPerUnit;

        /// <summary>
        /// Grabbed-page motion in Panel texture coordinates (V up) to CDP wheel delta in page pixels, so the page follows
        /// the ray: moving the ray up scrolls the page down (positive y), moving it right scrolls left (negative x).
        /// </summary>
        public static Vector2 DragScroll(Vector2 dragUv, Vector2 pagePixels) =>
            new Vector2(-dragUv.x * pagePixels.x, dragUv.y * pagePixels.y);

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
