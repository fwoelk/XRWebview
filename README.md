# XR Webview

A world-space browser panel for Unity XR. It shows a web page on a surface in the scene, steered with controller rays or touch.

- **On a Meta Quest 3** it runs the **Headset Browser**, the Android system WebView on the headset, via [`com.reidpersson.openwebview`](Packages/de.haw-kiel.de/openwebview/README.md), embedded in this repo.
- **In the Unity Editor** (Play Mode on macOS) it always runs the **Remote Browser**: headless Chrome on your laptop, mirrored to the panel over the Chrome DevTools Protocol (CDP). No server in between.
- On the headset you can switch to the Remote Browser with the `remoteBrowser` flag, for example for pages the WebView cannot render.

The panel is a UPM package (`de.haw-kiel.de.xrwebview`) for use in a host app. A demo scene is in `Assets/Scenes/SampleScene.unity`.

## Requirements

- Unity 6000.6 (developed on 6000.6.11f1) with URP and OpenXR
- XR Interaction Toolkit 3.x rig in your scene (not added by the package)
- Meta Quest 3 for the Headset Browser; Google Chrome for the Remote Browser

## Quick start

1. Add `com.reidpersson.openwebview` and this package to your `Packages/manifest.json` by git URL. UPM does not resolve transitive git URLs, so both are needed. See the [package README](Packages/de.haw-kiel.de/xrwebview/README.md) for the exact URLs.
2. Drop the `BrowserPanel` prefab into the scene.
3. Run `Tools > XR Webview > Set Up Scene`.
4. Press Play. In the Editor the panel starts its own headless Chrome.

```csharp
panel.Navigate("https://example.com");
panel.ScrollByVisibleHeight(0.8f);          // positive is down
panel.RemoteBrowser = true;                 // switch backend at runtime
```

The full public API (navigation, `SetSize`, scrolling, `GetScrollStateAsync`, events, chrome-less mode for host apps) is documented in the [package README](Packages/de.haw-kiel.de/xrwebview/README.md).

## Remote Browser on a headset

With `remoteBrowser` ticked on a Quest, Chrome runs on your laptop and the headset reaches it through `adb reverse` over USB:

```
Packages/de.haw-kiel.de/xrwebview/Scripts~/start-remote-browser.sh
```

It starts headless Chrome bound to localhost only (port 9222, override with `PORT`) with a throwaway profile, and keeps the `adb reverse` rule alive. Ctrl-C stops Chrome and removes the bridge. Overrides: `CHROME`, `ADB`, `PORT`. `Scripts~/test-start-remote-browser.sh` checks this behavior with a fake adb.

> **Security:** a CDP port gives full control of the browser. Keep it on localhost, use a throwaway profile, and never expose it beyond a trusted network.

## Development

```
scripts/run-tests.sh EditMode            # headless; the project must not be open in an Editor
scripts/run-tests.sh PlayMode [filter]
```

Failed tests are rerun once and reported as FLAKY or FAILING. Builds, the Quest dev loop and Unity setup notes are in [AGENTS.md](AGENTS.md).

## Documentation

- [GLOSSARY.md](GLOSSARY.md): the project's terms (Panel, Remote Browser, Headset Browser, Viewport, Backend, ...)
- [docs/adr/](docs/adr): architecture decisions (CDP screencast over WebRTC, UI Toolkit panel with XRI input, touches instead of mouse events, resizing, Headset Browser via openwebview)
- [handoff-openwebview-remote-chrome-cdp.md](handoff-openwebview-remote-chrome-cdp.md): the original design
- Issues and merge requests: GitLab (`ai/xrwebview`)

## License

MIT, see [LICENSE](LICENSE).
