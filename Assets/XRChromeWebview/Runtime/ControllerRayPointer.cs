using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>What a <see cref="ControllerRayPointer"/> wants sent to the Backend this frame, in the order Move, Down, Up, all at <see cref="Uv"/>.</summary>
    public readonly struct RayPointerStep
    {
        public readonly bool Move, Down, Up;
        public readonly Vector2 Uv;

        public RayPointerStep(bool move, bool down, bool up, Vector2 uv)
        {
            Move = move; Down = down; Up = up; Uv = uv;
        }
    }

    /// <summary>
    /// Turns per-frame Controller ray state (does it hit the Panel, where, is the trigger held) into Pointer events for the left button.
    /// A press only starts while the ray is on the Panel; a held press is released wherever the ray is, at the last Pointer position.
    /// Pure logic, no Unity objects, so it is covered by edit-mode tests.
    /// </summary>
    public sealed class ControllerRayPointer
    {
        Vector2 lastUv;
        bool hasUv;
        bool pressed;
        bool triggerWasHeld;

        public RayPointerStep Step(bool hit, Vector2 uv, bool trigger)
        {
            bool move = false, down = false, up = false;
            if (hit && (!hasUv || uv != lastUv))
            {
                move = true;
                lastUv = uv;
                hasUv = true;
            }
            if (trigger && !triggerWasHeld && hit) { down = true; pressed = true; }
            else if (!trigger && pressed) { up = true; pressed = false; }
            triggerWasHeld = trigger;
            return new RayPointerStep(move, down, up, lastUv);
        }
    }
}
