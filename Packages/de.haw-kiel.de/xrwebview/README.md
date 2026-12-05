# XR Webview

A world-space browser Panel for XR. On a Meta Quest 3 headset it runs the Headset Browser (Android WebView via `com.reidpersson.openwebview`) by default, with a `remoteBrowser` switch to mirror a desktop Chrome over the Chrome DevTools Protocol (CDP). In Unity Editor Play Mode on macOS it always uses the Remote Browser.

## Prerequisites

- Unity 6000.6 with URP
- OpenXR (Meta Quest feature group for a headset build)
- An XR Interaction Toolkit 3.x rig in the scene (not added by this package)
- Host app `Packages/manifest.json`: add `com.reidpersson.openwebview` by git URL (UPM does not resolve transitive git URLs):
  ```json
  "com.reidpersson.openwebview": "https://github.com/fwoelk/OpenWebView-Unity.git?path=OpenWebView/Packages/com.reidpersson.openwebview#v0.1.0"
  ```
- Remote Browser in Cable mode (optional, when `remoteBrowser` is ticked on the headset): Chrome runs on the laptop, the headset reaches it through `adb reverse` over USB

## Steps

1. Add both `com.reidpersson.openwebview` (see Prerequisites) and this package by git URL in the Package Manager, pinned to a commit: `<repo-url>?path=/Packages/de.haw-kiel.de/xrwebview#<commit>`.
2. Drop the prefab `BrowserPanel` (in the package under `Panel/`) into the scene.
3. Run the menu command `Tools > XR Webview > Set Up Scene`. It adds an EventSystem, the XR UI Toolkit Manager and the Panel Input Configuration when missing; running it again adds nothing.
4. Configure the Panel:
   - `remoteBrowser` (Inspector, default off) / `RemoteBrowser` (code): on the headset, `false` runs the Headset Browser and `true` runs the Remote Browser (CDP). In the Unity Editor, Play Mode always uses the Remote Browser regardless of this flag (launching its own headless Chrome unless `useEditorChrome` is unticked). Toggling `RemoteBrowser` while running tears down the active Backend, starts the other at the current Viewport, and navigates to the current page address (or `startUrl` if no page has loaded yet).
   - `endpoint` (default `http://127.0.0.1:9222`): HTTP debug endpoint used by the Remote Browser.
   - From code, the Panel's public API is `Navigate(url)`, `GoBack()`, `GoForward()`, `Reload()`, `CanGoBack`, `CanGoForward`, `RemoteBrowser`, `SetSize(heightMeters)` or `SetSize(Vector2 sizeMeters)` (the Viewport follows at 1280 px/m), `ScrollByVisibleHeight(fraction)` (positive is down), `ScrollToTop()`, `ScrollToBottom()`, `GetScrollStateAsync()`, `Hover` (a `HoverTarget`: `Kind` None, Clickable or TextField, and `Link`, the link's address already checked: http, https or file only, at most 300 characters) and the events `TitleChanged`, `UrlChanged`, `StateChanged`, `NavigationChanged` (raised when `CanGoBack` or `CanGoForward` changes, to grey a Host app's own buttons) and `HoverChanged` (the Hover target changed, also back to None when the Pointer leaves the page, the Backend is switched or the connection is lost; use it for your own link preview).
   - The Reticle (the shape at the Pointer): `showReticle` (default on) hides it for a Host app that draws its own from `Hover`; the haptics and sounds stay. `reticleStyle` (a `ReticleStyle`, also `BrowserPanel.ReticleStyle`) sets `idleColor` (ring), `hoverColor` (filled ring over something clickable, I-beam over a text field), `pressedColor`, `outlineColor`, `diameter` in meters (0.0047), `zOffset` in meters in front of the page (0.02) and `transitionSeconds` (0 snaps; colors and size ease over that time). The defaults are a small light yellow ring with a black rim, orange while pressed. Both can be changed while running.
   - Hover and click haptics go to the controller whose ray is on the page, so a left-handed user feels them too; with two controllers on the page, the one nearest the cue. If no controller can be told (for example a mouse in the Editor), the right controller gets them, as before.
   - Scrolling from code jumps without animation and moves the whole page if it can scroll, otherwise its largest visible part that can (not inside a cross-origin iframe). `GetScrollStateAsync()` returns a `BrowserScrollState` in CSS pixels (`ScrollOffset`, `VisibleHeight`, `ContentHeight`, `Scrollable`, `AtTop`, `AtBottom`, `Progress` 0 to 1) that includes every scroll requested before it, or null when the page gives no answer within 2 seconds or the browser is not connected. Both act on whatever page is live, also while it is still loading.
   - A Host app that draws its own header and owns the pose sets, on the Panel (Inspector or prefab): `showToolbar` and `showStatusBar` (both default on; with both off the Panel is exactly the page, the Viewport at 1280 px/m) and `hostOwnsPose` (default off; no placement in front of the head, and resizing leaves the transform alone). They are read when the Panel starts. The Panel's transform stays at the center of the page whichever bars are shown. `StateChanged` still reports a lost connection when the Status Bar is hidden.
5. For the Remote Browser on a headset (`remoteBrowser = true`), run the start script in Cable mode with the headset attached: `start-remote-browser.sh` (override `ADB` if needed). In a Host app it is at `Library/PackageCache/de.haw-kiel.de.xrwebview@*/Scripts~/start-remote-browser.sh`; for an embedded or local package, under `Scripts~/` in the package folder.

## Optional: Spatial Keyboard

To type into page fields, import XRI's "Spatial Keyboard" sample first (Package Manager > XR Interaction Toolkit > Samples), then this package's "Keyboard" sample (Package Manager > XR Webview > Samples). See `Samples~/Keyboard/README.md`.
