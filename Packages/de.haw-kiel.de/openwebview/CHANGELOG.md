# Changelog

All notable changes to this package are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Changed

- Moved into the XRWebview repo as an embedded package (copy of `openwebview-unity` `v0.1.0`,
  commit `0b9ce8a7ecf7ff1b7e1b139df80b1da81d01c938`; fork of `rwpersson/OpenWebView-Unity`).

### Removed

- The standalone `WebViewPanel` quad/raycaster, its prefab, material and shader, and the `Demo`
  sample. `xrwebview` does not use them. History: the 0.1.0 entries below still describe them.

## [0.1.0] - 2026-11-24

First tagged release.

### Added

- **Tier B — zero-copy GPU capture (default).** The page's composited output is
  imported as a Vulkan `VkImage` and wrapped in a `Texture2D`. Captures
  `<video>` and WebGL and skips the per-frame software copy. Falls back
  automatically to Tier A on devices without Vulkan `AHardwareBuffer` import.
- **Tier A — Vulkan-safe software capture.** The page is hosted in an Android
  `Presentation` on a `VirtualDisplay`, forced to a software layer, and captured
  with `WebView.draw(Canvas)` into a reused `Bitmap`; the pixels are uploaded to
  a `Texture2D` each frame. No GPU/Surface/GL interop, so it works under
  Vulkan + IL2CPP/ARM64. Trade-off: no hardware-accelerated video or WebGL.
- Android libraries: `openwebview.androidlib` (WebView host, touch dispatch and
  the JS bridge) and the native `libopenwebview_native.so` (Tier B Vulkan image
  import).
- `OpenWebView` (MonoBehaviour, `OpenWebViewKit` namespace) C# API:
  `LoadUrl`, `Back`/`Forward`/`Reload`/`StopLoading`, `SetResolution`,
  `PointerDown`/`PointerMove`/`PointerUp`, `Hover`/`HoverExit`, `Scroll`,
  `ScrollTouch`, `SendText`/`SendKey`/`SendEnter`/`SendBackspace`,
  `ZoomBy`/`SetPageZoom`/`ResetZoom`, `ExecuteJavaScript`, `CopyToClipboard`.
- `WebViewPanel` world-space driver: quad + `MeshCollider`, ray → hit UV →
  pointer/scroll mapping, double-sided unlit material.
- JavaScript bridge: `ExecuteJavaScript(js, cb)` and page → C# messaging via
  `OpenWebViewNative.postMessage` (`OnMessage`).
- Hover classification pushed from the page (`OnHoverChanged`, `HoveredKind`,
  `HoveredLinkUrl`) with `WebHoverKind` `Link`, `Control`, `EditableField` and
  `Frame`, for XR haptics, reticle shape and link previews. Changes are
  coalesced per animation frame; embedded frames are reported at their boundary.
- Text extraction helpers: `GetSelectedText`, `GetWordAt`,
  `SelectBetween`/`ClearSelection`, and `OnTextSelected` — no OCR.
- Navigation and lifecycle events: `OnPageStarted`/`OnPageLoaded`, `OnUrlChanged`,
  `OnTitleChanged`, `OnFaviconChanged`, `OnProgressChanged`, `OnNavStateChanged`,
  `OnError`/`OnLoadError`, `OnNewWindowRequested`, `OnDownloadRequested`,
  `OnPermissionRequested`, `OnSslError`, `OnHttpAuthRequest`, `OnFileChooser`,
  `OnRequestBlocked`, `OnNavigationRequest`, `OnScrollChanged`, `OnFindResult`,
  `OnContextMenu`, `OnInputFocusChanged`, `OnFullscreenChanged`, `OnJsDialog`.
- Local content served in-process:
  `RegisterCustomResource(urlSubstring, mime, content)` for strings and bytes.
- Cookie, cache and history management: `GetCookies`, `SetCookie`,
  `ClearCookies`, `ClearCache`, `ClearHistory`, `ClearBrowsingData`.
- Find-in-page: `FindInPage`, `FindNext`, `ClearFindMatches`.
- Per-panel settings: user agent, WebView DPI, text zoom, URL block list and
  media autoplay policy.
- Mipmapped, anisotropically sampled page texture (Tier A), rebuilt from every
  captured frame, so the panel stays sharp when small or seen at a grazing angle.
- `Demo` sample: standalone world-space browser (mouse in the Editor, XR
  controller ray on device).
- EditMode tests for hover payload parsing and state suppression, the panel mip
  chain and upload path, and the capture-tier default.

### Changed

- Tier B is the shipped default capture path; Tier A remains available and is the
  automatic fallback.
