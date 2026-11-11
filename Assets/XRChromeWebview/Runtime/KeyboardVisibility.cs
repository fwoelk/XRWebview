namespace XRChromeWebview
{
    public enum KeyboardAction { None, OpenForPage, Close }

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
