---
status: accepted
---

# Presses reach Chrome as touch events, with touch emulation off

A press of the Controller ray or poke on the Panel is sent to the Remote Browser as a touch (`Input.dispatchTouchEvent`), not as a mouse button. Chrome then decides between tap and pan, and scrolls with its own momentum. That replaces our jitter guard, the grip grab and the hand-made wheel deltas, which never felt right across a Frame of latency. Touch emulation stays off: measured against Chrome 157, touch scrolls, clicks and focuses without it, and emulation only makes pages report a touch device and switch to mobile layouts. Mouse moves are still sent while no touch is active, so pages keep their hover and the Panel keeps its Hover target reports. Touch events carry timestamps from the Unity frame time, so the momentum follows the hand and not `adb` jitter. See #30.

## Consequences

- There is no text selection. Raw touch events cannot long-press (a held touch comes out as a click); only `Input.synthesizeTapGesture` with a fixed duration can, and that would need a delay before every press.
- `IBrowserBackend` offers touch down, move and up instead of mouse buttons; `PointerMove` stays for hover and `Scroll` for the thumbstick.
- Touches fix how Chrome reads a drag, not how current the picture is. On the Quest a held drag still visibly trails the hand, because the page can only be as current as the last Frame; Chrome's momentum after release works (#31). Reducing that lag is #35.

## Considered options

- **Mouse buttons with our own click/drag/grab state machine:** the previous design; drags turned clicks into text selections, and grab scrolling lagged behind the hand.
- **Touch emulation on:** same input behaviour, but sites switch to mobile layouts and lose hover.
- **`Input.emulateTouchFromMouseEvent`:** drags made with it do not scroll.
