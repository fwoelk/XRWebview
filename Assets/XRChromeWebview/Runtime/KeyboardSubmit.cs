namespace XRChromeWebview
{
    /// <summary>Where submitted keyboard text goes: the focused page field, or the Toolbar URL field.</summary>
    public enum KeyboardTarget { Page, Address }

    /// <summary>What submitting the Spatial Keyboard does to the Remote Browser: type the text into the focused page field and press Enter, or load it as an address.</summary>
    public static class KeyboardSubmit
    {
        public static void Submit(IBrowserBackend backend, string text, KeyboardTarget target = KeyboardTarget.Page)
        {
            if (target == KeyboardTarget.Address)
            {
                var url = AddressInput.Resolve(PanelInputMapping.FilterText(text ?? string.Empty));
                if (url != null) backend.Navigate(url);
                return;
            }
            var filtered = PanelInputMapping.FilterText(text ?? string.Empty);
            if (filtered.Length > 0) backend.InsertText(filtered);
            backend.Key(BrowserKey.Enter);
        }
    }
}
