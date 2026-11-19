# XR Webview

A remote Chrome (via the Chrome DevTools Protocol) mirrored into a world-space Panel for XR.

## Prerequisites

- Unity 6000.6 with URP
- OpenXR (Meta Quest feature group for a headset build)
- An XR Interaction Toolkit 3.x rig in the scene (not added by this package)
- Cable mode: Chrome runs on the laptop, the headset reaches it through `adb reverse` over USB

## Steps

1. Add the package by git URL in the Package Manager, pinned to a commit: `<repo-url>?path=/Packages/de.haw-kiel.de/xrwebview#<commit>`.
2. Drop the prefab `BrowserPanel` (in the package under `Panel/`) into the scene.
3. Run the menu command `Tools > XR Webview > Set Up Scene`. It adds an EventSystem, the XR UI Toolkit Manager and the Panel Input Configuration when missing; running it again adds nothing.
4. Set the endpoint on the Panel (default `http://127.0.0.1:9222`). In the Editor, the Panel launches its own headless Chrome unless `useEditorChrome` is unticked.
   From code, the Panel's public API is `Navigate(url)`, `SetSize(heightMeters)` or `SetSize(Vector2 sizeMeters)` (the Viewport follows at 720 px/m) and the events `TitleChanged`, `UrlChanged` and `StateChanged`.
5. For a headset, run the start script in Cable mode with the headset attached: `start-remote-browser.sh` (override `ADB` if needed). In a Host app it is at `Library/PackageCache/de.haw-kiel.de.xrwebview@*/Scripts~/start-remote-browser.sh`; for an embedded or local package, under `Scripts~/` in the package folder.

## Optional: Spatial Keyboard

To type into page fields, import XRI's "Spatial Keyboard" sample first (Package Manager > XR Interaction Toolkit > Samples), then this package's "Keyboard" sample (Package Manager > XR Webview > Samples). See `Samples~/Keyboard/README.md`.
