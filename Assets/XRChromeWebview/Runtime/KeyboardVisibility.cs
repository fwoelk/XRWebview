namespace XRChromeWebview
{
    public enum KeyboardAction { None, OpenForPage, Close }

    /// <summary>Where typing goes. Address only while the Toolbar URL field is being edited; any sign that the user moved on to the page returns it to the page.</summary>
    public sealed class KeyboardTargetTracker
    {
        public KeyboardTarget Target { get; private set; } = KeyboardTarget.Page;

        public void AddressRequested() => Target = KeyboardTarget.Address;

        /// <summary>The user pressed on the page, a page field gained or lost focus, or the keyboard closed.</summary>
        public void LeftAddress() => Target = KeyboardTarget.Page;
    }

    /// <summary>When the Spatial Keyboard opens and closes: the page's text-field focus reports and the A button. The Toolbar URL field opens it separately, as <see cref="KeyboardTarget.Address"/>.</summary>
    public static class KeyboardVisibility
    {
        public static KeyboardAction OnPageFocus(bool focused, bool isOpen, KeyboardTarget target)
        {
            if (focused) return isOpen && target == KeyboardTarget.Page ? KeyboardAction.None : KeyboardAction.OpenForPage;
            return isOpen && target == KeyboardTarget.Page ? KeyboardAction.Close : KeyboardAction.None;
        }

        public static KeyboardAction OnToggle(bool isOpen) => isOpen ? KeyboardAction.Close : KeyboardAction.OpenForPage;
    }
}
