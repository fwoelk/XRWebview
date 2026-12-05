namespace OpenWebViewKit
{
    /// <summary>
    /// The currently reported hover — a (kind, url) pair — plus change suppression.
    /// The url is only meaningful for <see cref="WebHoverKind.Link"/> and is dropped for every
    /// other kind, so a link href can never outlive the link it belongs to.
    /// </summary>
    internal sealed class HoverState
    {
        internal WebHoverKind Kind { get; private set; } = WebHoverKind.None;

        internal string Url { get; private set; } = "";

        /// <summary>
        /// Adopts the given pair and reports whether it differs from the one already held.
        /// The page side already coalesces to one message per frame; this guard keeps a reload
        /// from re-raising an identical state, since a fresh document has no memory of the old kind.
        /// </summary>
        internal bool Update(WebHoverKind kind, string url)
        {
            url = kind == WebHoverKind.Link ? url ?? "" : "";
            if (kind == Kind && url == Url) return false;
            Kind = kind;
            Url = url;
            return true;
        }
    }
}
