using NUnit.Framework;
using UnityEngine;

namespace XRChromeWebview.Tests
{
    public class PanelInputMappingTests
    {
        [Test]
        public void FilterText_KeepsPrintableCharacters()
        {
            Assert.AreEqual("héllo wörld 1!", PanelInputMapping.FilterText("héllo wörld 1!"));
        }

        [Test]
        public void FilterText_DropsControlCharactersHandledAsKeys()
        {
            Assert.AreEqual("ab", PanelInputMapping.FilterText("a\r\b\t\n\u007fb"));
        }

        [Test]
        public void FilterText_OnlyControlCharacters_IsEmpty()
        {
            Assert.AreEqual("", PanelInputMapping.FilterText("\r"));
        }

        [Test]
        public void ScrollDelta_WheelDownScrollsPageDown()
        {
            // Input System: wheel up = positive y. CDP: positive deltaY scrolls the page down.
            Assert.AreEqual(new Vector2(0f, 240f), PanelInputMapping.ScrollDelta(new Vector2(0f, -120f), 2f));
            Assert.AreEqual(new Vector2(30f, -60f), PanelInputMapping.ScrollDelta(new Vector2(30f, 60f), 1f));
        }

        [Test]
        public void ThumbstickScroll_PushUpScrollsPageUp_ScaledBySpeedAndTime()
        {
            // Full deflection up for 0.5 s at 800 px/s: 400 px up (CDP: negative deltaY = page up).
            Assert.AreEqual(new Vector2(0f, -400f), PanelInputMapping.ThumbstickScroll(new Vector2(0f, 1f), 0.2f, 800f, 0.5f));
            Assert.AreEqual(new Vector2(400f, 0f), PanelInputMapping.ThumbstickScroll(new Vector2(1f, 0f), 0.2f, 800f, 0.5f));
        }

        [Test]
        public void ThumbstickScroll_InsideDeadzone_IsZero()
        {
            Assert.AreEqual(Vector2.zero, PanelInputMapping.ThumbstickScroll(new Vector2(0.1f, -0.15f), 0.2f, 800f, 1f));
        }

        [Test]
        public void ThumbstickScroll_JustOutsideDeadzone_StartsFromZeroSpeed()
        {
            // Deflection 0.6 with deadzone 0.2 is (0.6-0.2)/(1-0.2) = half speed.
            var d = PanelInputMapping.ThumbstickScroll(new Vector2(0f, -0.6f), 0.2f, 800f, 1f);
            Assert.AreEqual(0f, d.x, 1e-3f);
            Assert.AreEqual(400f, d.y, 1e-3f);
        }

        static readonly Vector2 Page = new Vector2(1280f, 720f);

        [Test]
        public void PageUv_MapsLocalPixelsToTextureCoordinates_WithVFlipped()
        {
            // UI Toolkit's origin is the top left with y down; texture coordinates start at the bottom left.
            Assert.AreEqual(new Vector2(0f, 1f), PanelInputMapping.PageUv(new Vector2(0f, 0f), Page));
            Assert.AreEqual(new Vector2(1f, 0f), PanelInputMapping.PageUv(new Vector2(1280f, 720f), Page));
            Assert.AreEqual(new Vector2(0.25f, 0.5f), PanelInputMapping.PageUv(new Vector2(320f, 360f), Page));
        }

        [Test]
        public void PageUv_ClampsToThePageEdge()
        {
            // XRI releases at a far-away reset position when the ray leaves the page (found in #31).
            Assert.AreEqual(new Vector2(0f, 0f), PanelInputMapping.PageUv(new Vector2(-2.1e9f, 2.1e9f), Page));
            Assert.AreEqual(new Vector2(1f, 1f), PanelInputMapping.PageUv(new Vector2(5000f, -40f), Page));
            Assert.AreEqual(new Vector2(0.5f, 0f), PanelInputMapping.PageUv(new Vector2(640f, 721612f), Page));
        }

        [Test]
        public void StickFromWheel_RecoversTheRawStickXriSent()
        {
            // XRI sends scroll = -stick; stick up scrolls the page up like a wheel up.
            var stick = PanelInputMapping.StickFromWheel(new Vector2(0f, -1f));
            Assert.AreEqual(new Vector2(0f, 1f), stick);
            Assert.AreEqual(new Vector2(0f, -400f), PanelInputMapping.ThumbstickScroll(stick, 0.2f, 800f, 0.5f));
        }

        [Test]
        public void IsOverPage_TrueOnThePage_FalseOnTheToolbarAbove()
        {
            var page = new Vector2(1.6f, 0.9f);
            Assert.IsTrue(PanelInputMapping.IsOverPage(new Vector3(0.2f, -0.3f, 0f), page));
            Assert.IsTrue(PanelInputMapping.IsOverPage(new Vector3(0.8f, 0.45f, 0f), page));
            Assert.IsFalse(PanelInputMapping.IsOverPage(new Vector3(0f, 0.5f, 0f), page));
            Assert.IsFalse(PanelInputMapping.IsOverPage(new Vector3(0.9f, 0f, 0f), page));
        }
    }
}
