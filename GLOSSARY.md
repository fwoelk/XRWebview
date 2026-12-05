# XR Webview

A browser shown on a world-space surface in a Meta Quest 3 headset (and in the Unity Editor), rendered either by Chrome on the user's laptop (the Remote Browser) or by an Android system WebView on the headset itself (the Headset Browser).

## Language

**Panel**:
The world-space surface in the scene that shows the browser (Remote Browser or Headset Browser) and receives pointing input.
_Avoid_: Screen, window, webview

**Remote Browser**:
The Chrome instance running on the user's laptop that renders the pages.
_Avoid_: Server, host browser

**Headset Browser**:
The Android system WebView running on the headset itself (the `openwebview` package) that renders the pages when the Panel is switched off the Remote Browser.
_Avoid_: Local browser, native webview, in-headset browser

**Session**:
One live connection to a single page of a Remote Browser.
_Avoid_: Connection, tab

**Frame**:
One image of the page's current appearance, delivered by the Remote Browser or captured from the Headset Browser.
_Avoid_: Screenshot, snapshot

**Viewport**:
The page's own pixel size as the browser lays it out. One Viewport pixel always has the same physical size on the Panel, so resizing the Panel changes the Viewport.
_Avoid_: Resolution, screen size

**Scroll area**:
The part of the page that moves when the Host app scrolls it: the whole page if it can scroll, otherwise the largest visible part that can.
_Avoid_: Scroller, scroll container, viewport

**Backend**:
Whatever drives a Remote Browser or a Headset Browser on behalf of a Panel.
_Avoid_: Driver, engine, provider

**Pointer**:
Where a Controller ray or a controller poke hits the Panel, expressed as a position on the Viewport.
_Avoid_: Cursor, touch point

**Controller ray**:
The ray cast from a headset controller toward the Panel; its hit on the Panel produces a Pointer.
_Avoid_: Laser, beam

**Reticle**:
The shape drawn on the Panel at the Pointer; its shape shows what a press would do there.
_Avoid_: Cursor, crosshair

**Reticle style**:
The colors, size, distance from the page and transition time the Reticle is drawn with. The Host app sets it on the Panel, and can also hide the Reticle.
_Avoid_: Reticle theme, cursor skin

**Hover target**:
What the page reports is under the Pointer: something clickable, a text field, or nothing, plus a link's address. The address is checked before it is passed on: only http, https and file addresses, shortened when long.
_Avoid_: Hovered element, target

**Touch**:
A press of the Controller ray or poke on the Panel, sent to the browser as a touch: a tap clicks, a drag scrolls. It ends on release or when the Pointer leaves the page.
_Avoid_: Click, grab, drag scroll

**Toolbar**:
The strip above the page with Back, Forward, Reload and the page address. The Host app can leave it out.
_Avoid_: Address bar, nav bar

**Status Bar**:
The strip below the page showing the connection state, page loading and a hovered link's address. The Host app can leave it out.
_Avoid_: Footer, info bar

**Host app**:
An existing XR app that embeds the Panel, such as XR Claw. It decides where the Panel sits, how big it is and how it is moved, and it can drive the page's navigation itself, with or without the Panel's own Toolbar and Status Bar.
_Avoid_: Host project, client app, consumer

**Overlay**:
Development-only statistics (decode time, frame rate, click-to-frame latency) drawn on the Panel.
_Avoid_: HUD, debug UI
