using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace XRWebview
{
    /// <summary>The scripts that read and move the page's Scroll area, the same for both Backends.</summary>
    internal static class ScrollArea
    {
        // Evaluates to the element that scrolls: the document's root if the document can scroll, otherwise the scrollable element with the
        // largest visible area (also in open shadow roots and same-origin iframes), otherwise null.
        const string Find = @"(() => {
  const css = (el) => getComputedStyle(el);
  const overflows = (el) => el.scrollHeight - el.clientHeight > 1;
  const rootOf = (doc) => doc.scrollingElement || doc.documentElement;
  // The overflow of <html>, or else of <body>, applies to the whole document.
  const rootScrolls = (doc) => {
    let o = css(doc.documentElement).overflowY;
    if (o === 'visible' && doc.body) o = css(doc.body).overflowY;
    return o !== 'hidden' && o !== 'clip' && overflows(rootOf(doc));
  };
  if (rootScrolls(document)) return rootOf(document);

  const visibleArea = (el) => {
    let box = { left: -Infinity, top: -Infinity, right: Infinity, bottom: Infinity };
    const clip = (r) => {
      box = { left: Math.max(box.left, r.left), top: Math.max(box.top, r.top), right: Math.min(box.right, r.right), bottom: Math.min(box.bottom, r.bottom) };
    };
    const isRoot = (n) => n === n.ownerDocument.documentElement || n === n.ownerDocument.body;
    if (el !== rootOf(el.ownerDocument)) clip(el.getBoundingClientRect());
    for (let n = el; n;) {
      // An absolute or fixed element is clipped only from its containing block upwards.
      const position = css(n).position;
      const parent = position === 'absolute' || position === 'fixed' ? n.offsetParent : n.parentElement || n.getRootNode().host;
      if (parent && !isRoot(n)) {
        if (!isRoot(parent) && css(parent).overflowY !== 'visible') clip(parent.getBoundingClientRect());
        n = parent;
        continue;
      }
      // Out of the document: clip to its window, then go on from the iframe that holds it.
      const win = n.ownerDocument.defaultView;
      clip({ left: 0, top: 0, right: win.innerWidth, bottom: win.innerHeight });
      n = win === window ? null : win.frameElement;
      if (n) {
        const r = n.getBoundingClientRect(), dx = r.left + n.clientLeft, dy = r.top + n.clientTop;
        box = { left: box.left + dx, top: box.top + dy, right: box.right + dx, bottom: box.bottom + dy };
      }
    }
    return Math.max(0, box.right - box.left) * Math.max(0, box.bottom - box.top);
  };

  let best = null, bestArea = 0;
  const consider = (el) => {
    const area = visibleArea(el);
    if (area > bestArea) { best = el; bestArea = area; }
  };
  const search = (root) => {
    for (const el of root.querySelectorAll('*')) {
      if (el.shadowRoot) search(el.shadowRoot);
      const inner = el.tagName === 'IFRAME' && css(el).visibility === 'visible' ? el.contentDocument : null; // null when cross-origin
      if (inner && inner.documentElement) {
        if (rootScrolls(inner)) consider(rootOf(inner));
        search(inner);
      }
      if (el === rootOf(el.ownerDocument) || !overflows(el)) continue;
      const style = css(el);
      if ((style.overflowY === 'auto' || style.overflowY === 'scroll') && style.visibility === 'visible') consider(el);
    }
  };
  search(document);
  return best;
})()";

        // Declares el, the Scroll area or null, and top, its scrollTop at the top: 0, but negative in a column-reverse box (chats), which counts up from the bottom.
        const string Declare = "const el = " + Find + @";
  const style = el && getComputedStyle(el);
  const top = el && style.display.includes('flex') && style.flexDirection === 'column-reverse' ? el.clientHeight - el.scrollHeight : 0;
";

        /// <summary>Returns [scroll offset, visible height, content height] in CSS pixels.</summary>
        public const string StateScript = "(() => { " + Declare + @"
  if (el) return [el.scrollTop - top, el.clientHeight, el.scrollHeight];
  const h = (document.scrollingElement || document.documentElement).clientHeight;
  return [0, h, h];
})()";

        public const string ToTopScript = "(() => { " + Declare + "if (el) el.scrollTo({ top: top, behavior: 'instant' }); })()";

        public const string ToBottomScript = "(() => { " + Declare + "if (el) el.scrollTo({ top: top + el.scrollHeight, behavior: 'instant' }); })()";

        /// <summary>Moves by a fraction of the visible height; positive is down.</summary>
        public static string ByVisibleHeightScript(float fraction) =>
            "(() => { const el = " + Find + "; if (el) el.scrollBy({ top: el.clientHeight * (" + fraction.ToString("R", CultureInfo.InvariantCulture) + "), behavior: 'instant' }); })()";

        /// <summary>The reply to <see cref="StateScript"/>, or null when it is not one.</summary>
        public static BrowserScrollState? ParseState(JToken reply)
        {
            if (!(reply is JArray { Count: 3 } v) || v.Any(n => n.Type != JTokenType.Integer && n.Type != JTokenType.Float)) return null;
            return new BrowserScrollState((float)v[0], (float)v[1], (float)v[2]);
        }
    }
}
