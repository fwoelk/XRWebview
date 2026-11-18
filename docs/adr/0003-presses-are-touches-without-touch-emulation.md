---
status: accepted
---

# Presses reach Chrome as touch events, with touch emulation off

A press of the Controller ray or poke on the Panel is sent to the Remote Browser as a touch (`Input.dispatchTouchEvent`), not as a mouse button. Chrome then decides between tap and pan, and scrolls with its own momentum. That replaces our jitter guard, the grip grab and the hand-made wheel deltas, which never felt right across a Frame of latency. Touch emulation stays off: measured against Chrome 157, touch scrolls, clicks and focuses without it, and emulation only makes pages report a touch device and switch to mobile layouts. Mouse moves are still sent while no touch is active, so pages keep their hover and the Panel keeps its Hover target reports. Touch events carry no timestamp: Chrome stamps them when they arrive. A timestamp from the headset's clock is wrong for Chrome, because that clock differs from the laptop's by seconds and Chrome holds back input stamped ahead of its own clock (see Consequences). See #30.

## Consequences

- There is no text selection. Raw touch events cannot long-press (a held touch comes out as a click); only `Input.synthesizeTapGesture` with a fixed duration can, and that would need a delay before every press.
- `IBrowserBackend` offers touch down, move and up instead of mouse buttons; `PointerMove` stays for hover and `Scroll` for the thumbstick.
- Touches fix how Chrome reads a drag, not how current the picture is. On the Quest a held drag still visibly trails the hand, because the page can only be as current as the last Frame; Chrome's momentum after release works (#31). Reducing that lag is #35.
- The lag in #35 and #36 came from the timestamps, not from the Frame transfer. The headset's clock ran about 1.9 s ahead of the laptop's. Touch events stamped that far ahead made Chrome stall for up to 0.5 s at a time (measured with touch events sent from the laptop: 27 instead of 60 Frames per second, gaps of up to 383 ms; a stamp 0.3 s ahead already showed gaps of 67 ms, a stamp behind Chrome's clock or none showed none). Without timestamps a drag on the Quest ran at 42 to 57 Frames per second with no gap over 100 ms and a move-to-frame p95 of 56 ms. Frame transfer from Chrome's capture to the headset took 5 to 30 ms, also for 140 kB Frames, so the screencast quality stays as it is.
- Without timestamps, `adb` jitter reaches Chrome's fling speed. This was not measured. If a fling feels wrong, the alternative is to stamp events from the Frames' capture times plus a monotonic clock on the headset, never from the headset's wall clock.
- Chrome ignores the first 15 or so Viewport pixels of a drag (the touch slop) before it scrolls, so for the rest of that drag the page stays up to 15 px behind the Reticle: 11 px at 8 px per move, 5 px at 20 px per move, the same upward and downward and at device scale factor 2. The offset does not grow. No Chrome switch to change it was found. Accepted: it is not visible on the Quest (#36). `ScrollRealChromeTests` fails if a 600 px drag scrolls by less than 575 px.

## Considered options

- **Mouse buttons with our own click/drag/grab state machine:** the previous design; drags turned clicks into text selections, and grab scrolling lagged behind the hand.
- **Touch emulation on:** same input behaviour, but sites switch to mobile layouts and lose hover.
- **`Input.emulateTouchFromMouseEvent`:** drags made with it do not scroll.
