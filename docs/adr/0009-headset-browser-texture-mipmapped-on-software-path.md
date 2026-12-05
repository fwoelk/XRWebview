---
status: accepted
---

# The panel texture is mipmapped and anisotropically sampled on the software path only

_Moved from `openwebview-unity` (its ADR 0004) with #62. The `WebViewPanel` quad is gone there; "panel" below means the page surface that `OpenWebView` fills, which the Panel here displays._

Text on the panel reads as blurry and shimmers when the panel is small on screen or seen at a
grazing angle. The first instinct — copy the fix from a sibling project (the pointer in #4, xr-claw
#193): render at full resolution with 4× MSAA and mipmapped UI textures — does not transfer. Our page
never goes through the Unity camera as geometry: it is a `Bitmap` that Skia rasterised into an
off-screen `VirtualDisplay`, so there is no render target to multisample, and camera MSAA would only
affect the panel's silhouette, never the glyphs inside it. Two of the three levers are real; the third
is not.

Of those two, the resolution question turned out to be about the *eye buffer*, not the texture. Quest 3
resolves ~18.8 px per degree horizontally and ~23 vertically per eye, and a 1 m Panel seen
from 1 m subtends ~53°, so 1280² is ~1.28× horizontal and ~1.05× vertical parity against the display.
But `Mobile_RPAsset` rendered the eye buffer at `m_RenderScale: 0.8`, throwing a fifth of that away and
bilinearly stretching it back — which softens every glyph on the panel no matter how good the texture
is. Raising it to 1.5 (measured at 72/72 FPS on a Quest 3S with this scene) makes the eye buffer denser
than the display instead: ~28 px per degree, so the near field now wants ~1500 px across a 1 m panel at
1 m and the 1280 default is the undersampled side below about 1.35 m. That is a deliberate, separate
lever — resolution scales the whole frame, so it costs 2.25× the pixels, not just panel bandwidth.

What was missing *in the texture* is **minification filtering**: no mip chain and `anisoLevel = 1`, so
the GPU point-sampled a 1280² image down to a few dozen screen pixels, producing the aliasing and
shimmer the report describes. Mips do not substitute for texels the eye buffer can resolve, and a denser
eye buffer does not substitute for mips once the panel does minify.

So the panel surface now allocates `mipChain: true` and `anisoLevel = 4` whenever `_useMipmaps` is on
(default), and `PumpFrame` rebuilds the pyramid with `Apply(updateMipmaps: true)` on every captured
frame — text changes constantly, so a pyramid built once at load is stale immediately. That rebuild
is CPU work over the full 1280² RGBA32 image at 12 Hz plus ~33% texture memory; it is the cost this
decision buys, and it is why the switch exists.

The rebuild also changes how a frame is uploaded. `LoadRawTextureData` demands data for *every* level,
and the native capture only ever holds level 0, so a mipmapped surface cannot use the old
copy-the-whole-buffer path at all — it would fail every frame on device. `UploadFrame` therefore views
the capture buffer as a `NativeArray<byte>` and writes level 0 with `SetPixelData`, leaving `Apply` to
rebuild the rest. That seam is covered by EditMode tests, because the failure it guards against is
otherwise only visible on a headset.

The GPU (Tier B) path cannot follow. It displays a `VkImage` imported from an `AHardwareBuffer` that
the `VirtualDisplay` composited into, wrapped with `Texture2D.CreateExternalTexture`. That buffer has
exactly one level, and the `mipChain` argument on `CreateExternalTexture` does not ask Unity to
generate mips — it asserts that the native texture already has them. Claiming `true` would make the
sampler read undefined memory. Getting mips there means blitting a chain natively and re-importing,
which is a render-graph change on the path that exists for `<video>`/WebGL, not for text.

Consequences: Tier A panels are sharp at distance and at grazing angles; Tier B panels are not, and
the inspector says so rather than silently doing nothing. **Tier B stays the shipped default**
(`DefaultUseGpuCompositing`): hardware `<video>` and WebGL matter more to the default experience than
the shimmer that minification adds, and the eye-buffer fix that carries most of the perceived sharpness
applies to both tiers. So the mip pyramid is a benefit for consumers who opt into Tier A, not a
prerequisite for the default path to look acceptable — and `_useMipmaps` costs the Tier B user nothing,
since that path never reaches the upload that builds it. Aniso sits at 4 rather than 9 because the
panel is usually near head-on and max-level anisotropic sampling is real bandwidth on a tiled mobile
GPU. Consumers sizing a panel for a different viewing distance should scale resolution with angular
size (halving the distance doubles the pixels needed) rather than raising it unconditionally, and the
`_width` tooltip carries the arithmetic.
