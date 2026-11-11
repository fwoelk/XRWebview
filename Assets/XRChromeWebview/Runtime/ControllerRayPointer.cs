using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>
    /// What a <see cref="ControllerRayPointer"/> wants sent to the Backend this frame: Move, Down, Up (all at <see cref="Uv"/>),
    /// and <see cref="Drag"/>, how far the grabbed page moved with the ray, in Panel texture coordinates.
    /// </summary>
    public readonly struct RayPointerStep
    {
        public readonly bool Move, Down, Up;
        public readonly Vector2 Uv;
        public readonly Vector2 Drag;

        public RayPointerStep(bool move, bool down, bool up, Vector2 uv, Vector2 drag)
        {
            Move = move; Down = down; Up = up; Uv = uv; Drag = drag;
        }
    }

    /// <summary>
    /// Turns per-frame Controller ray state (does it hit the Panel, where, are trigger and grip held) into Pointer events.
    /// Trigger press and release without moving the ray is a left click at the press point. Moving the ray further than
    /// the drag threshold while the trigger is held grabs the page instead and scrolls it, without clicking. The grip
    /// always grabs. A press only starts while the ray is on the Panel.
    /// Pure logic, no Unity objects, so it is covered by edit-mode tests.
    /// </summary>
    public sealed class ControllerRayPointer
    {
        enum State { Idle, Pending, Dragging }

        readonly float dragThreshold;
        State state;
        bool dragByGrip;
        Vector2 pressUv;
        Vector2 dragFrom;
        bool hasDragFrom;
        Vector2 lastUv;
        bool hasUv;
        bool triggerWasHeld, gripWasHeld;

        /// <param name="dragThreshold">How far, in Panel texture coordinates, the ray may wander during a trigger press and still click.</param>
        public ControllerRayPointer(float dragThreshold = 0.02f)
        {
            this.dragThreshold = dragThreshold;
        }

        /// <summary>True while the trigger or grip holds the page or a click.</summary>
        public bool Pressed => state != State.Idle;

        public RayPointerStep Step(bool hit, Vector2 uv, bool trigger, bool grip)
        {
            bool move = false, down = false, up = false;
            Vector2 drag = default;

            bool triggerPressed = trigger && !triggerWasHeld;
            bool gripPressed = grip && !gripWasHeld;
            switch (state)
            {
                case State.Idle:
                    if (hit && gripPressed) StartDrag(true, uv);
                    else if (hit && triggerPressed) { state = State.Pending; move = !hasUv || uv != lastUv; pressUv = lastUv = uv; hasUv = true; }
                    break;
                case State.Pending:
                    if (!hit) { StartDrag(false, uv); hasDragFrom = false; } // left the Panel: no click
                    else if (!trigger) { down = up = true; state = State.Idle; }
                    else if ((uv - pressUv).magnitude > dragThreshold) { StartDrag(false, uv); drag = uv - pressUv; }
                    break;
                case State.Dragging:
                    if (!(dragByGrip ? grip : trigger)) state = State.Idle;
                    else if (!hit) hasDragFrom = false; // off the Panel: no scroll, and no jump on return
                    else
                    {
                        if (hasDragFrom) drag = uv - dragFrom;
                        dragFrom = uv;
                        hasDragFrom = true;
                    }
                    break;
            }

            // While a click is pending, and for the click itself, the Pointer stays at the press point, so ray jitter
            // neither moves the hover nor shifts the click.
            if (state != State.Pending && !down && hit && (!hasUv || uv != lastUv))
            {
                move = true;
                lastUv = uv;
                hasUv = true;
            }

            triggerWasHeld = trigger;
            gripWasHeld = grip;
            return new RayPointerStep(move, down, up, lastUv, drag);
        }

        void StartDrag(bool byGrip, Vector2 uv)
        {
            state = State.Dragging;
            dragByGrip = byGrip;
            dragFrom = uv;
            hasDragFrom = true;
        }
    }
}
