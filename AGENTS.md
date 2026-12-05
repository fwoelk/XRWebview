# AGENTS.md

This file provides guidance to coding agents (Claude Code and others) when working with code in this repository.

## Status

Code exists: the Panel is the embedded UPM package `Packages/de.haw-kiel.de/xrwebview` (namespaces and asmdefs `XRWebview*`), with a demo scene in `Assets/`. It works in the Editor and on Meta Quest 3. Progress and open gaps live in the issue tracker (milestone 4; #37 for the gaps against the #30 decisions). Quest facts: `ClientWebSocket` works under IL2CPP (#13); JPEG decode on the Quest CPU is about 10 ms per Frame (#17). `handoff-openwebview-remote-chrome-cdp.md` is the original design (architecture, connectivity options, risks, open questions).

## Goal

A world-space browser panel for Meta Quest 3, steered by controllers or touch. On the headset it defaults to the Headset Browser (Android WebView via `com.reidpersson.openwebview`, ADR 0005), with a `remoteBrowser` switch to mirror headless Chrome from the user's macOS laptop over the Chrome DevTools Protocol (CDP). Unity Editor Play Mode on macOS always uses the Remote Browser.

## Architecture

- Packages: `Packages/de.haw-kiel.de/xrwebview` (the Panel) and `Packages/de.haw-kiel.de/openwebview` (`com.reidpersson.openwebview`, the Android WebView layer behind the Headset Browser; fork of `rwpersson/OpenWebView-Unity`, ADR 0006). `openwebview-unity` (the source repo, tag `v0.1.0`) is not archived and still exists as a second copy: edits there do not reach this repo, so make all OpenWebView changes here and never sync from there. Same-repo changes cross both; each has its own `package.json`, asmdef and tests.
- Public API: only `BrowserPanel` (`Navigate`, `GoBack`, `GoForward`, `Reload`, `CanGoBack`, `CanGoForward`, `RemoteBrowser`, `SetSize` (height, or width and height), `ScrollByVisibleHeight`, `ScrollToTop`, `ScrollToBottom`, `GetScrollStateAsync` (returns `BrowserScrollState`, #57), `Hover` (a `HoverTarget`), `ShowReticle`, `ReticleStyle` (a `ReticleStyle`, #61), `TitleChanged`, `UrlChanged`, `StateChanged`, `NavigationChanged`, `HoverChanged`; Inspector fields `remoteBrowser`, `showToolbar`, `showStatusBar`, `hostOwnsPose`, `showReticle`, `reticleStyle` for a Host app that draws its own chrome and owns the pose, #51, #56); everything else is `internal`, shown to the tests and Editor code via `InternalsVisibleTo` in `Runtime/AssemblyInfo.cs`. A Host app (GLOSSARY.md) uses only that API.
- Menu command `Tools > XR Webview > Set Up Scene` (`PanelSceneSetup`) adds the EventSystem, XR UI Toolkit Manager and Panel Input Configuration.
- The Spatial Keyboard is a package Sample (`Samples~/Keyboard`), imported into `Assets/Samples/XR Webview/0.1.0`.
- `Packages/manifest.json` references the package as `file:de.haw-kiel.de/xrwebview`: Unity treats only direct children of `Packages/` as embedded.

- `CdpClient`: `ClientWebSocket` wrapper (id/response matching, event dispatch). No UnityEngine dependency, so it can be tested in an edit-mode test assembly. Uses `com.unity.nuget.newtonsoft-json`, not `JsonUtility`.
- `RemoteBrowserSession`: `Page.startScreencast` frames are decoded to a `Texture2D`. Every `Page.screencastFrame` must be answered with `Page.screencastFrameAck` (using the frame's `sessionId`), or Chrome stops sending frames.
- Input: XRI owns the pointing (docs/adr/0002). Page presses are touch events (`Input.dispatchTouchEvent`, docs/adr/0003), not mouse events; panel UV (V flipped) × page pixel size gives the page position. Text goes through `Input.insertText`, with `Input.dispatchKeyEvent` for Enter, Backspace and Tab.
- `BrowserPanel`: a UI Toolkit document (UXML/USS) on a world-space panel with an optional Toolbar, the page view showing the screencast texture, and an optional Status Bar (the transform stays at the page center whichever bars show); XRI delivers the pointer events.
- Editor-only Chrome launcher: must kill Chrome on `OnDisable`, play-mode exit and before domain reload. Orphaned Chrome processes are the main failure mode.
- Keep the browser behind a small `IBrowserBackend` interface (for a mock backend and a possible later WebRTC backend). Do not build a plugin framework.

## Unity environment

- Unity `6000.6.11f1` (`/Applications/Unity/Hub/Editor/6000.6.11f1`), URP, Android target, IL2CPP + ARM64, Vulkan, OpenXR with the Meta Quest feature group, Run In Background.
- Package versions: `Packages/manifest.json` (the set was tested together).
- Scripting defines (Android and Standalone): `USE_INPUT_SYSTEM_POSE_CONTROL;USE_STICK_CONTROL_THUMBSTICKS`.
- Register XR loader settings in preloaded assets, or the headset build misbehaves.
- Tag XR Interaction Simulator objects `EditorOnly` so they are stripped from device builds. No gravity or floor on the rig.
- `GetInstanceID()` is removed in Unity 6000.5+. Use `GetEntityId()` behind `#if UNITY_6000_5_OR_NEWER`.

## Commands

- Run Unity headless (`-batchmode -nographics`) for tests and builds, with the project closed in any Editor window. Tests: `scripts/run-tests.sh EditMode|PlayMode [filter]` (reruns failures once and reports FLAKY or FAILING; restores `ProjectSettings.asset` and `UniversalRenderPipelineGlobalSettings.asset`; tests are in `Packages/de.haw-kiel.de/xrwebview/Tests/Editor|PlayMode`, the script test is `Scripts~/test-start-remote-browser.sh`).
- Headless development build for the headset: `Unity -batchmode -nographics -buildTarget Android -projectPath "$PWD" -executeMethod HeadlessBuild.Android -output Builds/xrwebview.apk`, then `adb install -r` with the Unity adb and `git restore ProjectSettings/ProjectSettings.asset`.
- With an Editor already open for live work: always pass `--project-path "$PWD"` to `unity command ...` (run from the project folder), because several Editors are usually open at once.
- **Do not use the `unity-editor-mcp` tools.** They attached to the wrong project earlier. Use the `unity` CLI instead.
- After editing scripts outside the Editor: `unity command script recompile`, then `script recompile_status`.
- Other commands: `script eval --file/--code`, `console get/clear`, `editor.playmode start/stop`, `build run --target Android --output-path ... --confirm`, `build status`.
- `build run` ignores the Editor's Development Build flag and builds a release player unless you pass `--options '["Development"]'` (a JSON array). The Overlay and `DEBUG` code exist only in a development build, so use this option for headset measurements.
- `build run` needs the Editor open.
- The Editor drops the XR General Settings and OpenXR entries from `preloadedAssets` in `ProjectSettings/ProjectSettings.asset` when it quits: run `git restore ProjectSettings/ProjectSettings.asset` afterwards (the committed version is correct).
- Quest to laptop dev loop: `adb reverse tcp:9222 tcp:9222` (adb is under `.../6000.6.11f1/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb`; use only this adb, since an adb of another version restarts the adb server and drops the reverse rule). `Packages/de.haw-kiel.de/xrwebview/Scripts~/start-remote-browser.sh` restores the rule every few seconds while it runs. Chrome runs with `--headless=new --remote-debugging-port=9222 --user-data-dir=<temp>`.
- Real-Chrome tests (#48, fixed): a Unity asset import worker also loads the Editor assembly, so `ChromeLauncher.Hook` must not run there (it killed the Editor's Chrome). In a headless run the Editor is unfocused and UI Toolkit drops ray input unless `DefaultEventSystem.IsEditorRemoteConnected` returns true (set by `PanelRayInputTests`). Wait in seconds, not frames: headless frames take milliseconds. Unity itself still crashes now and then (SIGSEGV on a job thread, the process then hangs: kill it, and delete `mono_crash*.json` and `Assets/InitTestScene*`).
- Chrome path: `/Applications/Google Chrome.app/Contents/MacOS/Google Chrome`.
- macOS has no `timeout` command, and `sed -i` needs `''`.

## Security

A CDP port gives full browser control. Bind it to localhost only, use a throwaway `--user-data-dir`, and never expose it beyond a trusted LAN. `--remote-allow-origins` is not needed for `ClientWebSocket` (#13). Whether Chrome honors `--remote-debugging-address` is unverified.

## Conventions

- Commit only when asked.
- Review rules for judgement calls: `CODING_STANDARDS.md` (read by the reviewer, not needed while implementing).

## Agent skills

### Issue tracker

Issues live in GitLab Issues (`glab` CLI). See `docs/agents/issue-tracker.md`.

### Triage labels

Default vocabulary: `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`. See `docs/agents/triage-labels.md`.

### GitHub mirror

GitLab is the source of truth; `github.com/fwoelk/XRWebview` is a push-only mirror of `main` and tags. Sync steps and release copy are in `docs/agents/github-mirror.md`.

### Domain docs

Single-context: one `GLOSSARY.md` and `docs/adr/` at the repo root. See `docs/agents/domain.md`.
