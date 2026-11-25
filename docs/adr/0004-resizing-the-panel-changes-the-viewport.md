---
status: accepted
---

# Resizing the Panel changes the Viewport at a fixed pixel density

When the Host app (or this repo's demo scene) sets the Panel's size, width and height change independently, and the Viewport follows at a fixed density of 1280 pixels per meter (1280×720 on a 1.0×0.5625 m Panel; raised from 720 pixels per meter in #52 so a 1 m Panel at 1 m viewing distance delivers ~24.1 pixels per degree, matching the Quest 3 display's ~23 pixels per degree). Text and controls keep their physical size and the page lays out into more or fewer pixels, as when resizing a desktop browser window. The requested Viewport is the single source of truth: the Backend re-applies it on every (re)connect and the Panel size follows it. See #27, #38 and #52.

Amended for #29: the Panel no longer has a Resize handle of its own. Moving and sizing belong to the Host app (for XR Claw, a Workspace item with its own Title bar and Grab handle), which sets the size from code.

Amended for #51: the Panel's transform always sits at the center of the page, whichever of the Toolbar and Status Bar are shown. A bar that is left out only shrinks the surface: a one-sided bar shifts the UI document (and its collider) away from the transform, never the transform away from the page. A Host app that owns the pose (`hostOwnsPose`) gets no `PanelPlacement`, and resizing never moves the transform.

Amended for #49: the Remote Browser renders at `deviceScaleFactor = 1.5` (and JPEG quality 90), dividing the CSS layout size by 1.5 (853×480 CSS pixels for a 1280×720 Frame) while keeping Frame and texture dimensions at 1280 pixels per meter — matching the Headset Browser's 250 dpi (`dpr = 1.5625`, ADR 0005) so text renders at consistent physical size and glyph sharpness on both Backends.

## Consequences

- A resize needs a new `Emulation.setDeviceMetricsOverride`, a screencast restart and a texture reallocation, so it is too heavy to repeat many times per second.
- Frame size, and with it the JPEG decode time on the Quest (about 10 ms at 1280×720, #17), now depends on how large the Host app makes the Panel. The Viewport is therefore limited, by default to 640×360 up to 1920×1080 (Inspector fields), and not by meters.
- The page view and Panel scaling no longer assume a fixed 1280×720 Viewport (`BrowserPanel.uxml`, `BrowserPanel.cs`).
- The glossary no longer calls the Viewport independent of the Panel's physical size.
- The Panel's transform sits at the center of the page, so keeping the top-left corner fixed during a resize moves the transform.

## Considered options

- **Scale only the physical size:** one scale change, no Chrome round trip, but enlarging blurs the page and text grows with the Panel, so a bigger Panel shows no more content.
- **A Resize handle on the Panel itself:** dropped (#29), because the Host app already owns moving and sizing its windows and two sets of window controls would compete.
