---
status: accepted
---

# The Panel runs the Headset Browser by default on the headset, with a switch to the Remote Browser

On a Meta Quest 3 headset, the Panel defaults (`remoteBrowser = false`) to the Headset Browser: an Android system WebView hosted in an off-screen `Presentation` on a `VirtualDisplay` and captured into a texture (`com.reidpersson.openwebview`, now embedded in this repo, ADR 0006; wrapped in an `IBrowserBackend` without using its standalone 3D quad/raycaster). By default it takes the zero-copy GPU path (Tier B: `ImageReader` `AHardwareBuffer` imported as a Vulkan `VkImage` external texture, with automatic fallback to Tier A software capture) at a virtual-display density of 250 dpi (`devicePixelRatio = 1.5625`, ~819 CSS pixels across a 1280-pixel / 1 m Panel) for crisp glyph rendering at 1 m viewing distance. Ticking `remoteBrowser` (or setting `BrowserPanel.RemoteBrowser = true` at runtime) switches the Panel to the Remote Browser (`CdpBackend`, desktop Chrome on the laptop over CDP). In the Unity Editor on macOS, Android's native WebView bridge is absent, so Play Mode always uses `CdpBackend` regardless of `remoteBrowser`. See #52.

## Consequences

- _Superseded by ADR 0006: `com.reidpersson.openwebview` is now an embedded package in this repo._ `com.reidpersson.openwebview` was referenced as a UPM git dependency (`https://github.com/fwoelk/OpenWebView-Unity.git?path=OpenWebView/Packages/com.reidpersson.openwebview#v0.1.0`) in `Packages/manifest.json` (and in a Host app's `Packages/manifest.json`, because UPM does not resolve transitive git URLs), and `XRWebview.asmdef` references `OpenWebView`. Updating `openwebview-unity` is a tag/commit bump in `Packages/manifest.json`.
- Android's `Bitmap` and `AHardwareBuffer` textures have row 0 at the top, whereas Unity textures and `CdpBackend`'s decoded JPEGs have row 0 at the bottom. Rather than flipping `page-view` (which would also flip UI Toolkit's `PointerEvent.localPosition.y`), the texture is drawn on a `picking-mode="Ignore"` child element (`page-image`) inside `page-view` whose vertical scale is `-1` when the Backend's texture is top-down and `+1` for `CdpBackend`.
- Hover classification on the Headset Browser comes from `OpenWebView.OnHoverChanged` (event-driven `mouseover`/`mouseout` in the page without injecting a highlight `<div>`), mapped to `IBrowserBackend.HoverTargetChanged` so Reticle shapes, haptics, sound cues and Status Bar link addresses work on both Backends.
- Toggling `BrowserPanel.RemoteBrowser` while the Panel is running tears down the active Backend, creates the other at the current Viewport, and navigates to the current page address (or `startUrl`).
- The Overlay statistics (JPEG decode time, CDP frame ack) apply only to the Remote Browser and are hidden while the Headset Browser is active.
