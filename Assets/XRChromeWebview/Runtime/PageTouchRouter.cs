using System;
using System.Collections.Generic;
using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>
    /// Turns the tracked pointers (Controller ray and poke) over the page view into Backend input. Pointers are told apart by
    /// their pointer id; positions are Panel texture coordinates (see <see cref="PanelInputMapping.PageUv"/>).
    /// The first pointer to press owns the Touch until it releases (decision 6 in #30); moves go to the Touch only for the owner and
    /// to the page's mouse (hover) only while no Touch is active, from the most recently moved pointer. Pure logic, no UI Toolkit
    /// types, so it is covered by edit-mode tests; <see cref="PageView"/> feeds it.
    /// </summary>
    public sealed class PageTouchRouter
    {
        /// <summary>Texture coordinates well outside the page: moving the mouse there clears the page's hover.</summary>
        public static readonly Vector2 OffPage = new Vector2(-1f, -1f);

        const int None = -1;

        readonly Func<IBrowserBackend> backend;
        readonly Func<double> clock;
        readonly float scrollDeadzone, scrollPixelsPerSecond;
        readonly HashSet<int> over = new HashSet<int>();
        readonly Dictionary<int, Vector2> lastClaim = new Dictionary<int, Vector2>();
        int owner = None, hover = None;
        Vector2 touchUv, hoverUv;

        /// <summary>Texture-coordinate distance a pointer must move to take the hover from another pointer (about 2.5 page pixels).</summary>
        const float ClaimDistance = 0.002f;

        /// <param name="backend">The connected Backend, or null while there is none; input is dropped then.</param>
        /// <param name="clock">Seconds since the Unix epoch at the Unity frame, for the touch timestamps.</param>
        /// <param name="scrollDeadzone">Thumbstick radial deadzone.</param>
        /// <param name="scrollPixelsPerSecond">Page pixels per second at full thumbstick deflection.</param>
        public PageTouchRouter(Func<IBrowserBackend> backend, Func<double> clock, float scrollDeadzone = 0.2f, float scrollPixelsPerSecond = 1200f)
        {
            this.backend = backend;
            this.clock = clock;
            this.scrollDeadzone = scrollDeadzone;
            this.scrollPixelsPerSecond = scrollPixelsPerSecond;
        }

        public bool Touching => owner != None;

        /// <summary>Pointer id that owns the Touch, or -1.</summary>
        public int TouchPointer => owner;

        /// <summary>Where the Reticle goes: the Touch owner while touching, else the most recently moved pointer that is over the page.</summary>
        public bool TryGetPointer(out Vector2 uv)
        {
            if (owner != None) { uv = touchUv; return true; }
            if (hover != None && over.Contains(hover)) { uv = hoverUv; return true; }
            uv = default;
            return false;
        }

        /// <summary>A pointer pressed. True when it now owns the Touch (the caller then captures the pointer).</summary>
        public bool Down(int pointer, Vector2 uv)
        {
            var b = backend();
            if (b == null) return false;
            over.Add(pointer);
            if (owner != None) return false;
            owner = pointer;
            touchUv = uv;
            hover = pointer;
            hoverUv = uv;
            b.TouchDown(uv, clock());
            return true;
        }

        public void Move(int pointer, Vector2 uv)
        {
            var b = backend();
            if (b == null) return;
            over.Add(pointer);
            if (pointer == owner)
            {
                touchUv = uv;
                b.TouchMove(uv, clock());
                return;
            }
            // XRI moves every pointer every frame, also a resting hand: only a pointer that really moved takes the hover over.
            if (pointer != hover && lastClaim.TryGetValue(pointer, out var claimed) && (uv - claimed).sqrMagnitude < ClaimDistance * ClaimDistance) return;
            lastClaim[pointer] = uv;
            hover = pointer;
            hoverUv = uv;
            if (owner == None) b.PointerMove(uv);
        }

        /// <summary>A pointer released. True when that ended the Touch (the caller then releases the pointer capture).</summary>
        public bool Up(int pointer, Vector2 uv)
        {
            if (pointer != owner) return false;
            var b = backend();
            owner = None;
            if (b == null) return true;
            b.TouchUp(uv, clock());
            // XRI released because the ray left the page: the hover has not been cleared yet.
            if (!over.Contains(pointer) && hover == pointer) ClearHover(b);
            return true;
        }

        /// <summary>The pointer's press was cancelled: ends the Touch where it was. True when that ended the Touch.</summary>
        public bool Cancel(int pointer) => Up(pointer, touchUv);

        /// <summary>The pointer left the page. The Touch owner's Touch ends with XRI's release instead.</summary>
        public void Leave(int pointer)
        {
            over.Remove(pointer);
            lastClaim.Remove(pointer);
            if (pointer == owner || pointer != hover) return;
            if (owner != None) { hover = None; return; }
            var b = backend();
            if (b != null) ClearHover(b);
            else hover = None;
        }

        void ClearHover(IBrowserBackend b)
        {
            hover = None;
            b.PointerMove(OffPage);
        }

        /// <summary>
        /// The thumbstick's <c>WheelEvent</c> delta for one frame. Scrolls at the pointer in page pixels per second;
        /// nothing inside the deadzone or without a pointer on the page.
        /// </summary>
        public void Wheel(Vector2 wheelDelta, float deltaTime)
        {
            var b = backend();
            if (b == null || !TryGetPointer(out var uv)) return;
            var delta = PanelInputMapping.ThumbstickScroll(PanelInputMapping.StickFromWheel(wheelDelta), scrollDeadzone, scrollPixelsPerSecond, deltaTime);
            if (delta != Vector2.zero) b.Scroll(uv, delta);
        }
    }
}
