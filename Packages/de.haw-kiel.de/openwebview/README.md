# OpenWebView

> **Fork, maintained here.** This is a fork of
> [`rwpersson/OpenWebView-Unity`](https://github.com/rwpersson/OpenWebView-Unity) (MIT, Copyright
> Reid Persson, see `LICENSE.md`), copied from `openwebview-unity` tag `v0.1.0`, commit
> `0b9ce8a7ecf7ff1b7e1b139df80b1da81d01c938`, without history. Changes are made in this repo from
> now on (XRWebview ADR 0006). Later upstream changes are manual diffs against that commit.
>
> **Duplicate copy:** `openwebview-unity` is not archived and still holds this code and its history.
> Changes made there do not reach this repo; this repo is the only place for changes.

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

This package is **embedded in the XRWebview repo** (`Packages/de.haw-kiel.de/openwebview`) and is
used by the `xrwebview` Panel package as its Headset Browser backend. Another project adds it by git
URL, next to `xrwebview` (UPM does not resolve transitive git URLs):

```
https://<xrwebview repo>.git?path=Packages/de.haw-kiel.de/openwebview#<tag>
```

## Usage

Add an `OpenWebView` component to a GameObject, call `LoadUrl`, and show `Texture` on whatever
surface you like. Drive it with `PointerDown/Move/Up` and `Scroll` in normalized page coordinates
(see the API below). The standalone quad, raycaster and Demo sample of the original package were
removed on import; `xrwebview`'s `BrowserPanel` is the display and input layer.

> The live WebView only exists on-device. In the Editor the texture is a grey placeholder and
> input/JS calls are no-ops. That's expected.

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
- **Vertical flip:** the Android bitmap is top-down, Unity textures are bottom-up, so the display
  has to flip V (the Panel's page view does).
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
