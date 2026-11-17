namespace XRChromeWebview
{
    /// <summary>Where submitted keyboard text goes: the focused page field, or the Toolbar URL field.</summary>
    public enum KeyboardTarget { Page, Address }

    /// <summary>What submitting the Spatial Keyboard does to the Remote Browser: press Enter in the focused page field (the text was already typed by <see cref="KeyboardTyping"/>), or load the text as an address.</summary>
    public static class KeyboardSubmit
    {
        public static void Submit(IBrowserBackend backend, string text, KeyboardTarget target = KeyboardTarget.Page)
        {
            var filtered = PanelInputMapping.FilterText(text ?? string.Empty);
            if (target == KeyboardTarget.Address)
            {
                var url = AddressInput.Resolve(filtered);
                if (url != null) backend.Navigate(url);
                return;
            }
            backend.Key(BrowserKey.Enter);
        }
    }
}
