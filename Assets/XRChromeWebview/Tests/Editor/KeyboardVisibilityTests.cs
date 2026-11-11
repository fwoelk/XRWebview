using NUnit.Framework;

namespace XRChromeWebview.Tests
{
    public class KeyboardVisibilityTests
    {
        [Test]
        public void PageFieldFocused_WhileClosed_OpensForPage()
            => Assert.AreEqual(KeyboardAction.OpenForPage, KeyboardVisibility.OnPageFocus(true, isOpen: false, KeyboardTarget.Page));

        [Test]
        public void PageFieldFocused_WhileAlreadyOpenForPage_ClearsTheKeyboardText()
            => Assert.AreEqual(KeyboardAction.ClearForPage, KeyboardVisibility.OnPageFocus(true, isOpen: true, KeyboardTarget.Page));

        [Test]
        public void PageFieldFocused_WhileOpenForAddress_ReopensForPage()
            => Assert.AreEqual(KeyboardAction.OpenForPage, KeyboardVisibility.OnPageFocus(true, isOpen: true, KeyboardTarget.Address));

        [Test]
        public void PageFieldBlurred_WhileOpenForPage_KeepsKeyboardOpen()
            => Assert.AreEqual(KeyboardAction.None,KeyboardVisibility.OnPageFocus(false, isOpen: true, KeyboardTarget.Page));

        [Test]
        public void PageFieldBlurred_WhileOpenForAddress_KeepsKeyboard()
            => Assert.AreEqual(KeyboardAction.None, KeyboardVisibility.OnPageFocus(false, isOpen: true, KeyboardTarget.Address));

        [Test]
        public void PageFieldBlurred_WhileClosed_DoesNothing()
            => Assert.AreEqual(KeyboardAction.None, KeyboardVisibility.OnPageFocus(false, isOpen: false, KeyboardTarget.Page));

        [Test]
        public void ToggleButton_OpensWhenClosedAndClosesWhenOpen()
        {
            Assert.AreEqual(KeyboardAction.OpenForPage, KeyboardVisibility.OnToggle(isOpen: false));
            Assert.AreEqual(KeyboardAction.Close, KeyboardVisibility.OnToggle(isOpen: true));
        }
    }
}
