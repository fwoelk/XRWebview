using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>
    /// What a <see cref="ControllerRayPointer"/> wants sent to the Backend this frame: Down (at <see cref="PressUv"/>), then
    /// Move and Up (at <see cref="Uv"/>), and <see cref="Drag"/>, how far the grabbed page moved with the ray (or slid on
    /// by momentum), in Panel texture coordinates.
    /// </summary>
    public readonly struct RayPointerStep
    {
        public readonly bool Move, Down, Up;
        public readonly Vector2 Uv, PressUv;
        public readonly Vector2 Drag;

        public RayPointerStep(bool move, bool down, bool up, Vector2 uv, Vector2 pressUv, Vector2 drag)
        {
            Move = move; Down = down; Up = up; Uv = uv; PressUv = pressUv; Drag = drag;
        }
    }

    /// <summary>
    /// Turns per-frame Controller ray state (does it hit the Panel, where, are trigger and grip held) into Pointer events.
    /// Trigger press and release without moving the ray further than the jitter guard is a left click at the press point.
    /// Moving further while the trigger is held is a mouse drag: press at the press point, moves with the button held,
    /// release. Only the grip grabs the page and scrolls it; releasing the grip while moving lets the page slide on with
    /// exponential decay until a new grip or trigger press. A press only starts while the ray is on the Panel.
    /// Pure logic, no Unity objects, so it is covered by edit-mode tests.
    /// </summary>
    public sealed class ControllerRayPointer
    {
        enum State { Idle, Pending, Ignored, MouseDrag, Grab }

        readonly float dragThreshold;
        readonly float momentumDecayPerSecond;
        readonly float minMomentumSpeed;
        State state;
        Vector2 pressUv;
        Vector2 dragFrom;
        bool hasDragFrom;
        Vector2 lastUv;
        bool hasUv;
        bool triggerWasHeld, gripWasHeld;
        Vector2 velocity; // Panel texture coordinates per second

        /// <param name="dragThreshold">How far, in Panel texture coordinates, the ray may wander during a trigger press and still click.</param>
        /// <param name="momentumDecayPerSecond">Exponential decay rate of the sliding page after a grip release.</param>
        /// <param name="minMomentumSpeed">Speed (texture coordinates per second) below which a release does not slide and a slide stops.</param>
        public ControllerRayPointer(float dragThreshold = 0.02f, float momentumDecayPerSecond = 4f, float minMomentumSpeed = 0.02f)
        {
            this.dragThreshold = dragThreshold;
            this.momentumDecayPerSecond = momentumDecayPerSecond;
            this.minMomentumSpeed = minMomentumSpeed;
        }

        /// <summary>True while the trigger or grip holds the page or a click.</summary>
        public bool Pressed => state == State.Pending || state == State.MouseDrag || state == State.Grab;

        /// <summary>The Pointer state as the feedback module sees it.</summary>
        public PointerState Current => state == State.Pending ? PointerState.Pressed
            : state == State.MouseDrag ? PointerState.Dragging
            : state == State.Grab ? PointerState.Grabbing : PointerState.Idle;

        /// <summary>True while the grip holds the page.</summary>
        public bool Grabbing => state == State.Grab;

        public RayPointerStep Step(bool hit, Vector2 uv, bool trigger, bool grip, float deltaTime = 1f / 60f)
        {
            bool move = false, down = false, up = false;
            Vector2 drag = default;

            bool triggerPressed = trigger && !triggerWasHeld;
            bool gripPressed = grip && !gripWasHeld;
            if (triggerPressed || gripPressed) velocity = default; // a new press catches a sliding page

            switch (state)
            {
                case State.Idle:
                    if (hit && gripPressed) StartGrab(uv);
                    else if (hit && triggerPressed) { state = State.Pending; move = !hasUv || uv != lastUv; pressUv = lastUv = uv; hasUv = true; }
                    else drag = Slide(deltaTime);
                    break;
                case State.Pending:
                    if (!hit) state = State.Ignored; // left the Panel: no click
                    else if (!trigger) { down = up = true; state = State.Idle; }
                    else if ((uv - pressUv).magnitude > dragThreshold) { state = State.MouseDrag; down = true; }
                    break;
                case State.Ignored:
                    if (!trigger) state = State.Idle;
                    break;
                case State.MouseDrag:
                    if (!trigger) { up = true; state = State.Idle; }
                    break;
                case State.Grab:
                    if (!grip)
                    {
                        state = State.Idle;
                        if (velocity.magnitude < minMomentumSpeed) velocity = default;
                        drag = Slide(deltaTime);
                    }
                    else if (!hit) { hasDragFrom = false; velocity = default; } // off the Panel: no scroll, and no jump on return
                    else
                    {
                        if (hasDragFrom && deltaTime > 0f)
                        {
                            drag = uv - dragFrom;
                            velocity = Vector2.Lerp(velocity, drag / deltaTime, 0.5f);
                        }
                        dragFrom = uv;
                        hasDragFrom = true;
                    }
                    break;
            }

            // While a click is pending, and for the click itself, the Pointer stays at the press point, so ray jitter
            // neither moves the hover nor shifts the click. A mouse drag releases at the last point on the Panel.
            if ((state != State.Pending && state != State.Ignored || down) && !(down && up) && hit && (!hasUv || uv != lastUv))
            {
                move = true;
                lastUv = uv;
                hasUv = true;
            }

            triggerWasHeld = trigger;
            gripWasHeld = grip;
            return new RayPointerStep(move, down, up, lastUv, pressUv, drag);
        }

        Vector2 Slide(float deltaTime)
        {
            if (velocity == default) return default;
            var drag = velocity * deltaTime;
            velocity *= Mathf.Exp(-momentumDecayPerSecond * deltaTime);
            if (velocity.magnitude < minMomentumSpeed) velocity = default;
            return drag;
        }

        void StartGrab(Vector2 uv)
        {
            state = State.Grab;
            dragFrom = uv;
            hasDragFrom = true;
            velocity = default;
        }
    }
}
