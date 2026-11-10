namespace XRChromeWebview
{
    /// <summary>What submitting the Spatial Keyboard does to the Remote Browser: type the text into the focused page field, then press Enter.</summary>
    public static class KeyboardSubmit
    {
        public static void Submit(IBrowserBackend backend, string text)
        {
            var filtered = PanelInputMapping.FilterText(text ?? string.Empty);
            if (filtered.Length > 0) backend.InsertText(filtered);
            backend.Key(BrowserKey.Enter);
        }
    }
}
