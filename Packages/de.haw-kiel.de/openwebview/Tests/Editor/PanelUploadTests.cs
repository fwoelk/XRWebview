using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEngine;

namespace OpenWebViewKit.Tests
{
    /// <summary>
    /// The live capture path uploads level 0 of each captured frame and rebuilds the pyramid from it
    /// (ADR-0004). A mipmapped texture cannot be filled level-by-level through
    /// <c>LoadRawTextureData</c>, which demands every level, and the native capture only ever hands us
    /// level 0.
    /// </summary>
    public class PanelUploadTests
    {
        static readonly Color32 Captured = new Color32(200, 100, 50, 255);

        Texture2D _texture;
        GCHandle _pin;

        [TearDown]
        public void TearDown()
        {
            if (_pin.IsAllocated) _pin.Free();
            if (_texture != null) Object.DestroyImmediate(_texture);
        }

        [Test]
        public void UploadFrame_RebuildsThePyramidFromLevel0()
        {
            byte[] frame = SolidFrame(8, 8);
            _texture = new Texture2D(8, 8, TextureFormat.RGBA32, true);
            Upload(frame, mipmaps: true);

            Assert.AreEqual(8 * 8, _texture.GetPixels32().Length, "level 0 keeps the captured resolution");
            Assert.AreEqual(Captured, _texture.GetPixels32()[0], "level 0 carries the captured pixels");
            Assert.AreEqual(4 * 4, _texture.GetPixels32(1).Length, "a half-size mip level exists");
            Assert.AreEqual(Captured, _texture.GetPixels32(1)[0], "the pyramid is built from those pixels");
        }

        [Test]
        public void UploadFrame_WithoutMipmaps_WritesLevel0Only()
        {
            byte[] frame = SolidFrame(8, 8);
            _texture = new Texture2D(8, 8, TextureFormat.RGBA32, false);
            Upload(frame, mipmaps: false);

            Assert.AreEqual(Captured, _texture.GetPixels32()[0]);
        }

        void Upload(byte[] frame, bool mipmaps)
        {
            _pin = GCHandle.Alloc(frame, GCHandleType.Pinned);
            OpenWebView.UploadFrame(_texture, _pin.AddrOfPinnedObject(), frame.Length, mipmaps);
        }

        static byte[] SolidFrame(int w, int h)
        {
            var bytes = new byte[w * h * 4];
            for (int i = 0; i < bytes.Length; i += 4)
            {
                bytes[i] = Captured.r;
                bytes[i + 1] = Captured.g;
                bytes[i + 2] = Captured.b;
                bytes[i + 3] = Captured.a;
            }
            return bytes;
        }
    }
}
