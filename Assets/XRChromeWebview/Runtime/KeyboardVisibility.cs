namespace XRChromeWebview
{
    public enum KeyboardAction { None, OpenForPage, ClearForPage, Close }

    /// <summary>Where typing goes. Address only while the Toolbar URL field is being edited; any sign that the user moved on to the page returns it to the page.</summary>
    public sealed class KeyboardTargetTracker
    {
        public KeyboardTarget Target { get; private set; } = KeyboardTarget.Page;

        public void AddressRequested() => Target = KeyboardTarget.Address;

        /// <summary>The user pressed on the page, a page field gained or lost focus, or the keyboard closed.</summary>
        public void LeftAddress() => Target = KeyboardTarget.Page;
    }

    /// <summary>When the Spatial Keyboard opens and closes: the page's text-field focus reports; A only hides it. The Toolbar URL field opens it separately, as <see cref="KeyboardTarget.Address"/>.</summary>
    public static class KeyboardVisibility
    {
        public static KeyboardAction OnPageFocus(bool focused, bool isOpen, KeyboardTarget target)
        {
            // The keyboard is only there while a text field has focus.
            // A field gaining focus while the keyboard is open for the page starts the keyboard text afresh for that field.
            if (focused) return isOpen && target == KeyboardTarget.Page ? KeyboardAction.ClearForPage : KeyboardAction.OpenForPage;
            return isOpen && target == KeyboardTarget.Page ? KeyboardAction.Close : KeyboardAction.None;
        }

        /// <summary>A hides the keyboard; it never opens it, since the keyboard belongs to a focused text field.</summary>
        public static KeyboardAction OnToggle(bool isOpen) => isOpen ? KeyboardAction.Close : KeyboardAction.None;
    }
}
