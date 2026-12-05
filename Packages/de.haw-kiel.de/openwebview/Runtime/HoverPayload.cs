namespace OpenWebViewKit
{
    /// <summary>
    /// Parses the hover channel's <c>kind SEP url</c> payload sent by the page hook.
    /// Anything unrecognised degrades to <see cref="WebHoverKind.None"/>: the hook is the only
    /// sender, so a malformed payload means "nothing actionable", never an error to report.
    /// </summary>
    internal static class HoverPayload
    {
        /// <summary>
        /// Splits <paramref name="payload"/> at its first separator and maps the kind name.
        /// A payload without a separator, an unknown kind name, or null/empty all yield
        /// <see cref="WebHoverKind.None"/>. <paramref name="url"/> is the untouched tail
        /// (separators included) and empty when there is no tail.
        /// </summary>
        internal static WebHoverKind Parse(string payload, out string url)
        {
            url = "";
            if (string.IsNullOrEmpty(payload)) return WebHoverKind.None;

            int sep = payload.IndexOf(OpenWebView.PayloadSeparator);
            if (sep < 0) return WebHoverKind.None;

            url = payload.Substring(sep + 1);
            switch (payload.Substring(0, sep))
            {
                case "Link": return WebHoverKind.Link;
                case "Control": return WebHoverKind.Control;
                case "Editable": return WebHoverKind.EditableField;
                case "Frame": return WebHoverKind.Frame;
                default: return WebHoverKind.None;
            }
        }
    }
}
