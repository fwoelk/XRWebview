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
    }
}
