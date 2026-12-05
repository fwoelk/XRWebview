# OpenWebView

A **free, self-contained live Android WebView for Unity**, rendered onto a world-space texture.
Built for Meta Quest 3/3S and other Android XR devices running **Vulkan**. No Vuplex, no host-app
dependencies — clone it, drop it in, use it.

> **Tier A** implementation: the page is hosted in an Android `Presentation` on a `VirtualDisplay`
> and captured with `WebView.draw(Canvas)` into a reused `Bitmap`; the pixels are uploaded to a
> `Texture2D` each frame. **There is no GPU / Surface / GL interop, so it works under Vulkan
> trivially.** Trade-off: no hardware-accelerated video / WebGL — perfect for browsing and reading.

## Requirements

- Unity **6000.0** (6.0 LTS) or newer, **URP**.
- Android player, **IL2CPP / ARM64**, graphics API **Vulkan** (GLES3 also works).
- Min SDK 23+. Tested target: Meta Quest 3 / 3S (Horizon OS).

## Install

**Embedded / local package (this repo):** it already lives in
`Packages/com.reidpersson.openwebview` — Unity picks it up automatically.

**Another project:** copy the `com.reidpersson.openwebview` folder into that project's `Packages/`,
or add it via *Package Manager → Add package from disk…* and select `package.json`.

## Quick start

1. In *Package Manager*, select **OpenWebView → Samples** and click **Import** next to *Demo*.
2. Open the imported `DemoScene` and press **Play**. In the Editor, move the mouse over the panel,
   hold the left button to click/drag links, and use the wheel to scroll. On-screen buttons handle
   Back/Forward/Reload, URL entry, and reading the current text selection.
3. Build to your Quest (Vulkan + IL2CPP/ARM64) to see live, interactive web content in the headset.

> The live WebView only exists on-device. In the Editor the panel shows a grey placeholder texture
> and input/JS calls are no-ops — that's expected.

## On-device setup (Meta Quest)

The package itself is XR-agnostic, but to run the demo immersively on a Quest you need an OpenXR
runtime enabled. One-time project setup (Unity UI):

1. Add the XR packages (already in this repo's manifest): `com.unity.xr.openxr`,
   `com.unity.xr.management`, `com.unity.xr.interaction.toolkit`.
2. **Edit → Project Settings → XR Plug-in Management**: on the **Android** tab, tick **OpenXR**.
3. Under **XR Plug-in Management → OpenXR** (Android tab): add an interaction profile —
   **Oculus Touch Controller Profile** — and enable the **Meta Quest Support** feature group. Clear
   any red validation issues with the **Fix all** button.
4. **Build Profiles / Build Settings**: switch platform to **Android**; confirm **Vulkan** graphics
   API, **IL2CPP**, **ARM64**.
5. Add the demo scene to the build, connect the Quest (developer mode + USB), and **Build And Run**.

The demo's `WebViewDemoController` reads the right-hand controller via `UnityEngine.XR.InputDevices`
and head-tracks the camera with a runtime `TrackedPoseDriver`, so no manual rig wiring is required.
Prefer a full XRI rig? Drop in an **XR Origin (XR Rig)** — it coexists with the demo's input.

## Using it in your own scene

Drop the `WebViewPanel` prefab (`Packages/com.reidpersson.openwebview/Runtime/WebViewPanel.prefab`)
into your scene. It carries an `OpenWebView` (the browser) and a `WebViewPanel` (the quad +
collider + input mapping) on one GameObject.

Feed it a pointing ray each frame from whatever input you have:

```csharp
// XR controller example (XR Interaction Toolkit, OpenXR, etc.)
var ray = new Ray(controllerTransform.position, controllerTransform.forward);
bool triggerHeld = /* your trigger input */;
Vector2 scroll  = /* e.g. thumbstick.y in a Vector2(0, y) */;
webViewPanel.ProcessRay(ray, triggerHeld, scroll);
```

`ProcessRay` raycasts the panel's `MeshCollider`, converts the hit UV to the page's normalized
pointer space (bottom-left origin), and emits the right `PointerDown/Move/Up` + `Scroll` calls.

## C# API (`OpenWebView`)

> The runtime types live in the `OpenWebViewKit` namespace (`using OpenWebViewKit;`). The assembly
> is named `OpenWebView`.

```csharp
public Texture Texture { get; }              // the live page texture
public event Action OnPageLoaded;            // navigation finished
public event Action<string> OnMessage;       // JS -> C# (OpenWebViewNative.postMessage)

public void LoadUrl(string url);
public void SetResolution(int w, int h);
public void PointerDown(Vector2 n);          // n in 0..1, bottom-left origin (UV space)
public void PointerMove(Vector2 n);
public void PointerUp(Vector2 n);
public void Scroll(Vector2 deltaPixels);
public void Back(); public void Forward(); public void Reload();
public void ExecuteJavaScript(string js, Action<string> onResult = null);

// Reader / dictionary helpers (the integration seam for text extraction — no OCR):
public void GetSelectedText(Action<string> cb);   // window.getSelection().toString()
public void GetWordAt(Vector2 n, Action<string> cb); // word under a normalized point
```

### JavaScript bridge

- **C# → page:** `ExecuteJavaScript("document.title", title => …)`. The result is the JSON-encoded
  return value (`GetSelectedText` / `GetWordAt` decode strings for you).
- **page → C#:** call `OpenWebViewNative.postMessage("…")` from page JS; it surfaces on `OnMessage`.

## How it works (Tier A)

```
Android UI thread                          Unity main thread
─────────────────                          ─────────────────
WebView in Presentation on VirtualDisplay
  ↓ setLayerType(SOFTWARE)                  (display kept ON by an ImageReader surface)
WebView.draw(Canvas) → triple-buffered  ──►  acquireReadIndex() → int
  direct ByteBuffers                         → Texture2D.LoadRawTextureData(ptr) + Apply
  (~12 Hz + once after each input/load)      (reads the buffer's native address; no alloc)
MotionEvent.obtain → dispatchTouchEvent ◄──  PointerDown/Move/Up (normalized → px)
evaluateJavascript(...) ─ UnitySendMessage ─► OnJsResultInternal → your callback
```

- **Software layer is essential:** a hardware-accelerated WebView won't render into a software
  `Canvas`, so the view is forced to `LAYER_TYPE_SOFTWARE`. This is also why video/WebGL won't
  capture in Tier A.
- **The virtual display needs a real surface:** a null-surface `VirtualDisplay` stays OFF and the
  WebView never paints (blank frames). An `ImageReader` surface keeps it ON; we don't read the
  ImageReader (we capture via software `draw`), just drain it so it can't back-pressure.
- **Vertical flip:** the Android bitmap is top-down, Unity textures are bottom-up, so the prefab's
  material flips V (`_BaseMap` scale `y = -1`).
- **Callbacks** route through `UnityPlayer.UnitySendMessage(gameObjectName, …)`, so keep each
  `OpenWebView` GameObject's name unique and don't rename it at runtime.

## Performance notes / Tier B

Frame delivery is **allocation-free**: the bridge keeps three direct `ByteBuffer`s, Unity caches
their native addresses once (`AndroidJNI.GetDirectBufferAddress`), and each frame copies straight
from the latest buffer into the texture via `LoadRawTextureData(IntPtr, size)`. Producer (Android UI
thread) and consumer (Unity thread) always touch different buffers (triple-buffering), so only the
small index hand-off is locked — no per-frame `byte[]` allocation or JNI array marshalling.

Remaining cost is the software page rasterization itself (CPU, scales with resolution) and the
Tier A capture cadence (`_captureHz`, a fixed timer); lower it for mostly-static reading content.
**Tier B** replaces the capture path with a GPU-shared texture (composited VirtualDisplay output →
`AHardwareBuffer → Vulkan external image`) for smooth, video-capable rendering, and is **frame-driven**
(`ImageReader.OnImageAvailableListener`) — it imports exactly when the compositor produces a frame, so
`_captureHz` does not cap it. Tier A is intentionally the simple, robust, Vulkan-safe baseline.

## Troubleshooting

- **Gradle: "Failed to install build-tools;35.0.0 … licences have not been accepted"** — AGP's
  default build-tools version isn't the one Unity bundles, and the bundled SDK (under Program Files)
  is read-only so it can't auto-install. The library's `build.gradle` pins `compileSdk` /
  `buildToolsVersion` to the values Unity uses (via `unity.*` gradle properties). If your Unity
  bundles different versions, edit those two lines in
  `Plugins/Android/openwebview.androidlib/build.gradle`.

## License

MIT — see [LICENSE.md](LICENSE.md).
