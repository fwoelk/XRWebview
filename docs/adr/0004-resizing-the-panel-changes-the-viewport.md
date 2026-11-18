---
status: accepted
---

# Resizing the Panel changes the Viewport at a fixed pixel density

Dragging the Resize handle changes the Panel's width and height independently, and the Viewport follows at a fixed density of 720 pixels per meter (1280×720 on a 1.78×1 m Panel). Text and controls keep their physical size and the page lays out into more or fewer pixels, as when resizing a desktop browser window. The Viewport is applied when the handle is released, not on every drag step: until then the Panel stretches the last Frame. The requested Viewport is the single source of truth: the Backend re-applies it on every (re)connect and the Panel size follows it. See #27.

## Consequences

- A resize needs a new `Emulation.setDeviceMetricsOverride`, a screencast restart and a texture reallocation, so it is too heavy to repeat on every drag step.
- Frame size, and with it the JPEG decode time on the Quest (about 10 ms at 1280×720, #17), now depends on how large the user makes the Panel. The Viewport is therefore limited, by default to 640×360 up to 1920×1080 (Inspector fields), and not by meters.
- The page view and Panel scaling no longer assume a fixed 1280×720 Viewport (`BrowserPanel.uxml`, `BrowserPanel.cs`).
- The glossary no longer calls the Viewport independent of the Panel's physical size.
- The Panel's transform sits at the center of the page, so keeping the top-left corner fixed during a resize moves the transform.

## Considered options

- **Scale only the physical size:** one scale change, no Chrome round trip, but enlarging blurs the page and text grows with the Panel, so a bigger Panel shows no more content.
- **Apply the Viewport live during the drag:** the page would reflow under the hand, but every step costs a screencast restart and the Frames in between are stale.
