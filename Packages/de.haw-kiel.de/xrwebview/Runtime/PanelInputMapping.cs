using System.Text;
using UnityEngine;

namespace XRWebview
{
    /// <summary>Pure mapping helpers between Panel input and Backend input.</summary>
    public static class PanelInputMapping
    {
        /// <summary>Is a point, given in the Panel's local space, on the page view (the page's size, centered on the Panel)?</summary>
        public static bool IsOverPage(Vector3 panelLocal, Vector2 pageSize) =>
            Mathf.Abs(panelLocal.x) <= pageSize.x * 0.5f && Mathf.Abs(panelLocal.y) <= pageSize.y * 0.5f;

        /// <summary>Where a ray, given in the Panel's local space, crosses the page plane (z = 0); false when it points away from it, runs parallel to it or crosses beside the page.</summary>
        public static bool TryHitPage(Vector3 localOrigin, Vector3 localDirection, Vector2 pageSize, out Vector3 localHit)
        {
            localHit = default;
            if (Mathf.Abs(localDirection.z) < 1e-6f) return false;
            float t = -localOrigin.z / localDirection.z;
            if (t < 0f) return false;
            localHit = localOrigin + localDirection * t;
            return IsOverPage(localHit, pageSize);
        }

        /// <summary>Only tracked pointers (ray and poke) drive the Panel. The Simulator's and the Editor's mouse also reach it as <c>mouse</c> pointer events and are ignored.</summary>
        public static bool IsTracked(string pointerType) => pointerType == UnityEngine.UIElements.PointerType.tracked;

        /// <summary>Drops control characters (\r, \b, \t, ...): Enter, Backspace and Tab are sent as Key events instead.</summary>
        public static string FilterText(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
                if (!char.IsControl(c)) sb.Append(c);
            return sb.ToString();
        }

        /// <summary>
        /// Position in the page view (UI Toolkit pixels, origin top left, y down) to texture coordinates (V up), clamped to the page.
        /// XRI releases a press at a far-away reset position when the ray leaves the page; the clamp puts that release at the page edge.
        /// </summary>
        public static Vector2 PageUv(Vector2 local, Vector2 size) =>
            new Vector2(Mathf.Clamp01(local.x / size.x), Mathf.Clamp01(1f - local.y / size.y));

        /// <summary>The raw thumbstick value behind a <c>WheelEvent</c> from XRI, which sends the scroll as minus the stick.</summary>
        public static Vector2 StickFromWheel(Vector2 wheelDelta) => -wheelDelta;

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
