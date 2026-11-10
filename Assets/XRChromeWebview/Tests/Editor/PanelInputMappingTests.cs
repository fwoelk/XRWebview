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
    }
}
