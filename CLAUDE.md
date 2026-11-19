# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Status

Code exists. The Panel lives in the embedded UPM package `Packages/de.haw-kiel.de/xrwebview` (name `de.haw-kiel.de.xrwebview`, namespaces and asmdefs `XRWebview*`); `Assets/` holds the demo scene, its settings and the imported Spatial Keyboard sample. Milestone 1 (Panel in the Editor against an Editor-launched Chrome) and the Quest milestone (Panel on Meta Quest 3, spec #10) are done: XR setup, the start script `Packages/de.haw-kiel.de/xrwebview/Scripts~/start-remote-browser.sh`, the Panel connecting on the headset, controller ray input (as touch events, #30), Spatial Keyboard, Toolbar, Status Bar and the development-build Overlay. `ClientWebSocket` works under IL2CPP on the Quest (#13). JPEG decode on the Quest CPU is borderline, about 10 ms per Frame (#17). Open gaps against the #30 decisions are in #37. `handoff-openwebview-remote-chrome-cdp.md` is the original design (architecture, connectivity options, risks, open questions).

## Goal

Headless Chrome runs on the user's macOS laptop and is mirrored over the Chrome DevTools Protocol (CDP) into a world-space panel on a Meta Quest 3. It is steered by controllers or touch. The same panel must also work in Unity Editor play mode on macOS. This is a new build and must not depend on the earlier OpenWebView package (Android WebView / AHardwareBuffer).

## Architecture

- Public API: only `BrowserPanel` (`Navigate`, `SetSize` (height, or width and height), `TitleChanged`, `UrlChanged`, `StateChanged`); everything else is `internal`, shown to the tests and Editor code via `InternalsVisibleTo` in `Runtime/AssemblyInfo.cs`. A Host app (GLOSSARY.md) uses only that API.
- Menu command `Tools > XR Webview > Set Up Scene` (`PanelSceneSetup`) adds the EventSystem, XR UI Toolkit Manager and Panel Input Configuration.
- The Spatial Keyboard is a package Sample (`Samples~/Keyboard`), imported into `Assets/Samples/XR Webview/0.1.0`.
- `Packages/manifest.json` references the package as `file:de.haw-kiel.de/xrwebview`: Unity treats only direct children of `Packages/` as embedded.

- `CdpClient`: `ClientWebSocket` wrapper (id/response matching, event dispatch). No UnityEngine dependency, so it can be tested in an edit-mode test assembly. Uses `com.unity.nuget.newtonsoft-json`, not `JsonUtility`.
- `RemoteBrowserSession`: `Page.startScreencast` frames are decoded to a `Texture2D`. Every `Page.screencastFrame` must be answered with `Page.screencastFrameAck` (using the frame's `sessionId`), or Chrome stops sending frames.
- Input: XRI owns the pointing (docs/adr/0002). Page presses are touch events (`Input.dispatchTouchEvent`, docs/adr/0003), not mouse events; panel UV (V flipped) × page pixel size gives the page position. Text goes through `Input.insertText`, with `Input.dispatchKeyEvent` for Enter, Backspace and Tab.
- `BrowserPanel`: a UI Toolkit document (UXML/USS) on a world-space panel with a Toolbar, the page view showing the screencast texture, and a Status Bar; XRI delivers the pointer events.
- Editor-only Chrome launcher: must kill Chrome on `OnDisable`, play-mode exit and before domain reload. Orphaned Chrome processes are the main failure mode.
- Keep the browser behind a small `IBrowserBackend` interface (for a mock backend and a possible later WebRTC backend). Do not build a plugin framework.

## Unity environment

- Unity `6000.6.9f1` (`/Applications/Unity/Hub/Editor/6000.6.9f1`), URP, Android target, IL2CPP + ARM64, Vulkan, OpenXR with the Meta Quest feature group, Run In Background.
- Packages that worked together: XR Interaction Toolkit 3.7.0, OpenXR 1.19.0, XR Hands 1.10.0, Input System 1.20.1, TextMeshPro.
- Scripting defines (Android and Standalone): `USE_INPUT_SYSTEM_POSE_CONTROL;USE_STICK_CONTROL_THUMBSTICKS`.
- Register XR loader settings in preloaded assets, or the headset build misbehaves.
- Tag XR Interaction Simulator objects `EditorOnly` so they are stripped from device builds. No gravity or floor on the rig.
- `GetInstanceID()` is removed in Unity 6000.5+. Use `GetEntityId()` behind `#if UNITY_6000_5_OR_NEWER`.
- Set a proper Android package id (the earlier project left the template default).

## Commands

- Always pass `--project-path "$PWD"` to `unity command ...` (run from the project folder), because several Editors are usually open at once.
- **Do not use the `unity-editor-mcp` tools.** They attached to the wrong project earlier. Use the `unity` CLI instead.
- After editing scripts outside the Editor: `unity command script recompile`, then `script recompile_status`.
- Other commands: `script eval --file/--code`, `console get/clear`, `editor.playmode start/stop`, `build run --target Android --output-path ... --confirm`, `build status`.
- `build run` ignores the Editor's Development Build flag and builds a release player unless you pass `--options '["Development"]'` (a JSON array). The Overlay and `DEBUG` code exist only in a development build, so use this option for headset measurements.
- `build run` needs the Editor open. Batch-mode builds need it closed and an `--execute-method` entry point.
- The Editor drops the XR General Settings and OpenXR entries from `preloadedAssets` in `ProjectSettings/ProjectSettings.asset` when it quits: run `git restore ProjectSettings/ProjectSettings.asset` afterwards (the committed version is correct).
- Quest to laptop dev loop: `adb reverse tcp:9222 tcp:9222` (adb is under `.../6000.6.9f1/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb`; use only this adb, since an adb of another version restarts the adb server and drops the reverse rule). `Packages/de.haw-kiel.de/xrwebview/Scripts~/start-remote-browser.sh` restores the rule every few seconds while it runs. Chrome runs with `--headless=new --remote-debugging-port=9222 --user-data-dir=<temp>`.
- Headless tests (no Editor window): `Unity -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode|PlayMode -testResults f -logFile f`. Tests are in `Packages/de.haw-kiel.de/xrwebview/Tests/Editor|PlayMode`; the script test is `Scripts~/test-start-remote-browser.sh`.
- Flaky real-Chrome tests: `ScrollRealChromeTests.WheelScroll_MovesThePageUnderTheStillPointer`, `PanelRayInputTests.Panel_TakesRayInputOnceAsTouch`, sometimes `HoverReportRealChromeTests`.
- Chrome path: `/Applications/Google Chrome.app/Contents/MacOS/Google Chrome`.
- macOS has no `timeout` command, and `sed -i` needs `''`.

## Security

A CDP port gives full browser control. Bind it to localhost only, use a throwaway `--user-data-dir`, and never expose it beyond a trusted LAN. `--remote-allow-origins` is not needed for `ClientWebSocket` (#13). Whether Chrome honors `--remote-debugging-address` is unverified.

## Conventions

- Commit only when asked.

## Agent skills

### Issue tracker

Issues live in GitLab Issues (`glab` CLI). See `docs/agents/issue-tracker.md`.

### Triage labels

Default vocabulary: `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: one `GLOSSARY.md` and `docs/adr/` at the repo root. See `docs/agents/domain.md`.
