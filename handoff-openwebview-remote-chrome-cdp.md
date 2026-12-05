# Handoff: Build a laptop-Chrome-over-CDP browser panel for Meta Quest 3, from scratch

## Goal
Build a new, self-contained system that shows a real Chrome window, running on the user's laptop (macOS) and controlled over the Chrome DevTools Protocol (CDP), as a world-space panel on a Meta Quest 3. The same panel must also work in Unity Editor play mode on macOS. This is a new build and does not depend on the existing OpenWebView package or its Android WebView / AHardwareBuffer code. No code for it exists yet; the previous sessions only produced the design below. Confirm scope and the first milestone with the user before writing code.

## Context from the previous work (lessons only, not dependencies)
The user's earlier project, `/Users/felix/HAW-Repos/Unity/OpenWebView-Unity/OpenWebView`, already runs on this Quest and is a useful reference for settings that worked. Do not import its package or scripts. The new system should be able to live in a fresh Unity project (ask the user whether to create a new project or a new folder/scene in a repo of their choice).

Facts that carry over:
- **Unity 6000.6.11f1** at `/Applications/Unity/Hub/Editor/6000.6.11f1`, URP, Android target, **IL2CPP**, **Vulkan**, Quest 3S/3 hardware.
- Package set that worked together: XR Interaction Toolkit 3.7.0, OpenXR 1.19.0, XR Hands 1.10.0, Input System 1.20.1, TextMeshPro (via ugui 2.5.0).
- Needed project settings: Android IL2CPP + ARM64, Vulkan, OpenXR loader with the Meta Quest feature group, Run In Background, and scripting defines `USE_INPUT_SYSTEM_POSE_CONTROL;USE_STICK_CONTROL_THUMBSTICKS` (Android and Standalone). Register XR loader settings in preloaded assets, or the headset build misbehaves.
- XRI sample assets that were useful: Starter Assets (XR Origin rig), **Spatial Keyboard** (`GlobalNonNativeKeyboard`, `XRKeyboardDisplay.onTextSubmitted` is a `UnityEvent<string>`; the `\sym` key switches to the layout containing "."), **XR Interaction Simulator** for Editor-only controller simulation. Tag simulator objects `EditorOnly` so they are stripped from device builds (otherwise they show on the headset). No gravity or floor on the rig.
- `GetInstanceID()` is removed in Unity 6000.5; use `GetEntityId()` (guard with `#if UNITY_6000_5_OR_NEWER`).
- Unlit URP shader for the panel (`_BaseMap`/`_MainTex`), quad + MeshCollider for raycasting. Convert a hit to UV via `RaycastHit.textureCoord` (needs a MeshCollider).
- The earlier project's package id was still a template default; set a proper Android package id here.

## Architecture to build

```
Quest 3 (Unity app)                                Laptop (macOS)
 BrowserPanel (quad, unlit shader, collider)        Chrome --headless=new
 RemoteBrowserSession  <--- CDP over WebSocket --->   --remote-debugging-port=9222
  - CdpClient (ws, JSON, id/response matching)        --user-data-dir=<temp>
  - screencast frames -> Texture2D
  - input mapper (ray/uv -> CDP input)
 URL bar fed by Spatial Keyboard
```

Components (names are suggestions):
1. **CdpClient**: `ClientWebSocket` wrapper. Send `{id, method, params}`, await replies by `id`, dispatch events. Receive loop on a background task; marshal everything to the main thread through a queue. Use the Newtonsoft JSON package (`com.unity.nuget.newtonsoft-json`); `JsonUtility` cannot handle arbitrary shapes. Keep it free of UnityEngine dependencies so it can be unit-tested in an edit-mode test assembly.
2. **RemoteBrowserSession**: connect (`GET /json` or `/json/version` -> `webSocketDebuggerUrl`), then `Page.enable`, `Emulation.setDeviceMetricsOverride` (width, height, deviceScaleFactor), `Page.startScreencast` (format jpeg, quality, maxWidth/maxHeight, everyNthFrame). For each `Page.screencastFrame`: decode base64 -> `Texture2D.LoadImage` on the main thread, then **send `Page.screencastFrameAck` with the frame's `sessionId`** or Chrome stops sending. Reconnect/teardown handling.
3. **Navigation API**: `Page.navigate`, `Page.reload`, `Page.getNavigationHistory` + `Page.navigateToHistoryEntry` for back/forward. Events: `Page.frameStartedLoading`, `Page.loadEventFired`, `Target.targetInfoChanged` (title/url). Expose C# events (started, loaded, title, error) and `Runtime.evaluate` for JS.
4. **Input mapper**: panel UV (V flipped) x page pixel size -> `Input.dispatchMouseEvent` (`mouseMoved`, `mousePressed`, `mouseReleased` with `button` and `clickCount`), `mouseWheel` for scroll; text via `Input.insertText`, with `Input.dispatchKeyEvent` for Enter/Backspace/Tab. XR side: ray from the XRI interactor's ray origin, hit the panel collider, send the UV; Editor side: mouse in the Game view and the simulator through the same path.
5. **BrowserPanel**: quad + material + collider, sized to the aspect ratio of the page viewport.
6. **Chrome launcher (Editor only)**: starts Chrome headless with a temp profile and free port, kills it on `OnDisable`, play-mode exit and before domain reload. Orphaned Chrome processes are the main failure mode. On the headset the Chrome is started by the user outside Unity.

Suggested seam: put the browser behind a small interface (`IBrowserBackend`: navigate, reload, back, forward, pointer, scroll, text, texture, events) so a mock backend (draws the URL, fires fake events) can be used for UI testing and a future WebRTC backend can be swapped in. Keep it small; do not build a plugin framework.

## Connectivity (decide with the user first)
- **Editor on macOS:** `ws://127.0.0.1:9222`. Simplest; Chrome can be launched by the Editor.
- **Quest -> laptop, dev loop (recommended first):** `adb reverse tcp:9222 tcp:9222` over USB so the headset sees the laptop's Chrome as localhost. Avoids binding the debug port to the network and avoids Chrome's Host-header restrictions on `/json`. adb is at `/Applications/Unity/Hub/Editor/6000.5.6f1/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb`.
- **Quest -> laptop over Wi-Fi:** needs a network-reachable endpoint. Chrome binds CDP to localhost by default, and how/whether `--remote-debugging-address` is honored in current Chrome versions is **unverified**: check the current Chrome docs/behavior, or put a small TCP/WebSocket proxy on the laptop. Needs a cleartext network exception for `ws://` on Android or TLS. Also check whether Chrome's `--remote-allow-origins` is required for the connecting client (unverified for `ClientWebSocket`, which sends no `Origin` by default).
- **Security:** a CDP port gives full browser control (navigation, file URLs, cookies). Never expose it beyond a trusted LAN; use a throwaway `--user-data-dir`; an authenticated TLS relay is the next step if this is ever used beyond local development.

## Known risks / things to measure
- **JPEG decode on the Quest CPU** (`LoadImage`, main thread) at 1080p-ish and 30 fps may be too heavy. Plan: start at a lower viewport (e.g. 1280x720), tune quality and `everyNthFrame`, measure frame time with the profiler. If insufficient, options are decoding off the main thread then uploading raw bytes (`LoadRawTextureData`), PNG vs JPEG tradeoffs, or a later WebRTC backend (`com.unity.webrtc`; much larger, also adds audio). Screencast has no audio.
- Screencast only emits frames when content changes; an idle page is cheap, but animations/video will stress the path.
- Expected LAN latency 50-150 ms; fine for click/type, laggy for dragging.
- Domain reload / script recompile while playing drops the websocket; teardown and reconnect cleanly.
- `ClientWebSocket` under IL2CPP on Android is expected to work but is **unverified**; test it on the headset in the first milestone.
- No text selection handles, IME, or cursor-shape feedback.
- Rendering is Chrome on desktop, not an Android WebView: user agent, touch/pointer semantics and GPU path differ from a native in-headset WebView.

## Suggested milestones, each with a verifiable check
1. **Project skeleton**: new project with the settings above; XR rig, empty panel, Spatial Keyboard, simulator (EditorOnly). Check: scene runs in the Editor, builds and starts on the Quest with an empty panel.
2. **CdpClient + Editor Chrome**: launch Chrome, connect, navigate, show a screencast on the panel. Check: macOS play mode shows a real page; Chrome process is gone after stopping play mode and after a recompile.
3. **Input**: mouse/XR-ray click, scroll, text via keyboard. Check: can follow a link and type into a search field in Editor play mode.
4. **Quest connectivity**: `adb reverse`, run on the headset against the laptop's Chrome. Check: page visible on the headset; click, scroll, keyboard text work; record frame time and latency numbers.
5. **Hardening**: URL bar wiring (`onTextSubmitted` -> navigate, prefix `https://` when no scheme), events, error handling, optional mock backend, Wi-Fi mode with the security decisions above.

## Open questions for the user
- New Unity project, or a new folder/scene inside an existing repo? Project name and Android package id?
- First iteration over `adb reverse` (recommended) or Wi-Fi?
- Should the Editor auto-launch Chrome, or always connect to one the user starts? Chrome path assumed `/Applications/Google Chrome.app/Contents/MacOS/Google Chrome`.
- Is audio needed (which would push toward WebRTC from the start)?

## Working conventions
- **Always pass `--project-path "$PWD"`** (from the project folder) to `unity command ...`; several Unity Editors are usually open at once. See memory `unity-cli-project-path.md`. Do not use the `unity-editor-mcp` tools (they attached to the wrong project earlier).
- Unity CLI (`unity`, 1.0.0-beta.16; beta.17 is available, upgrade via `brew upgrade unity-cli` only with user approval). Commands used before: `unity command script eval --file/--code`, `script recompile` then `script recompile_status` (required after editing scripts outside the Editor), `console get/clear`, `editor.playmode start/stop`, `build run --target Android --output-path ... --confirm`, `build status`. `unity open` launches the Editor (needs `unity auth login`). Batch-mode builds need the Editor closed; `build run` needs it open. Android build needs an editor-side entry method (`--execute-method`) in batch mode.
- On macOS there is no `timeout` command; `sed -i` needs `''`.
- User's global CLAUDE.md: state assumptions, simplest solution, surgical changes, verifiable success criteria, ask before ambiguous choices. Commit only when asked; commit trailer `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.

## Suggested skills for the next agent
- `unity:unity-cli`: driving the Editor, recompiles, builds, play mode from the shell.
- `unity:new-unity-project`: if creating the fresh project (it runs a guided setup; the user's decisions above should short-circuit most of its interview).
- `unity:unity-package-management`: adding/verifying XRI, OpenXR, Newtonsoft packages.
- `mattpocock-skills:tdd`: test-first for the CDP client (framing, id matching, event dispatch) as a plain C# edit-mode test.
- `mattpocock-skills:codebase-design`: keeping the backend seam small.
- `mattpocock-skills:diagnosing-bugs`: for headset connectivity, frame-rate or input issues.
