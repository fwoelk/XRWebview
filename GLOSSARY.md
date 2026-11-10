# XR Chrome Webview

A browser shown on a world-space surface in a Meta Quest 3 headset (and in the Unity Editor), where the browser itself runs as Chrome on the user's laptop.

## Language

**Panel**:
The world-space surface in the scene that shows the Remote Browser and receives pointing input.
_Avoid_: Screen, window, webview

**Remote Browser**:
The Chrome instance running on the user's laptop that renders the pages.
_Avoid_: Server, host browser

**Session**:
One live connection to a single page of a Remote Browser.
_Avoid_: Connection, tab

**Frame**:
One image of the page's current appearance, delivered by the Remote Browser.
_Avoid_: Screenshot, snapshot

**Viewport**:
The page's own pixel size as the Remote Browser lays it out, independent of the Panel's physical size.
_Avoid_: Resolution, screen size

**Backend**:
Whatever drives a Remote Browser on behalf of a Panel.
_Avoid_: Driver, engine, provider

**Pointer**:
Where a Controller ray (or the mouse in the Editor) hits the Panel, expressed as a position on the Viewport.
_Avoid_: Cursor, touch point

**Controller ray**:
The ray cast from a headset controller toward the Panel; its hit on the Panel produces a Pointer.
_Avoid_: Laser, beam

**Overlay**:
Development-only statistics (decode time, frame rate, click-to-frame latency) drawn on the Panel.
_Avoid_: HUD, debug UI
