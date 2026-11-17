namespace XRChromeWebview
{
    /// <summary>
    /// Script injected into every page of the Remote Browser: outlines the link, button or text field under the Pointer
    /// (cyan for things to click, green for text fields). DevTools overlays are not part of screencast Frames, so the
    /// outline is drawn by the page itself.
    /// </summary>
    public static class HoverHighlight
    {
        /// <summary>CDP binding (<c>Runtime.addBinding</c>) through which the script reports hover and focus changes as JSON.</summary>
        public const string BindingName = "xrReport";

        /// <summary>Evaluated after <see cref="Script"/>: re-reports what is under the last Pointer position, even if unchanged (after a reconnect).</summary>
        public const string RehoverCall = ";window.__xrRehover && window.__xrRehover(true);";

        public const string Script = @"(() => {
  if (window.__xrHoverHighlight) return;
  window.__xrHoverHighlight = true;
  const box = document.createElement('div');
  Object.assign(box.style, {
    position: 'fixed', pointerEvents: 'none', zIndex: '2147483647', display: 'none', boxSizing: 'border-box',
    borderRadius: '6px', boxShadow: '0 0 0 2px rgba(0,0,0,0.7)'
  });
  const textField = 'textarea,[contenteditable=""""],[contenteditable=true],[role=textbox],[role=searchbox],[role=combobox],' +
    'input:not([type]),input[type=text],input[type=search],input[type=email],input[type=url],input[type=password],input[type=number],input[type=tel]';
  const clickable = 'a,button,input,select,summary,label,[role=button],[role=link],[role=tab],[role=menuitem],[role=checkbox],[role=option],[onclick],[tabindex]:not([tabindex=""-1""])';
  // Elements made clickable by script often only show it through the pointer cursor.
  const pointerAncestor = (el) => {
    for (let n = el; n && n !== document.body && n.nodeType === 1; n = n.parentElement)
      if (getComputedStyle(n).cursor === 'pointer') return n;
    return null;
  };
  let pressed = false;
  // Report changes of the Hover target and of editable focus to Unity, only when they change.
  let last = '';
  const report = (o) => { if (typeof window.xrReport === 'function') window.xrReport(JSON.stringify(o)); };
  const reportHover = (kind, link) => {
    const key = kind + '|' + (link || '');
    if (key === last) return;
    last = key;
    report({ type: 'hover', kind: kind, link: link || null });
  };
  const show = (el, color) => {
    if (!box.isConnected && document.documentElement) document.documentElement.appendChild(box);
    const r = el.getBoundingClientRect();
    Object.assign(box.style, {
      display: 'block', left: r.left + 'px', top: r.top + 'px', width: r.width + 'px', height: r.height + 'px',
      border: '4px solid ' + color, background: color + (pressed ? '66' : '33')
    });
  };
  const update = (e) => {
    const t = e.target && e.target.closest ? e.target : null;
    if (!t) { box.style.display = 'none'; reportHover('none'); return; }
    const field = t.closest(textField);
    if (field) { show(field, '#3cff6e'); reportHover('textField'); return; }
    const el = t.closest(clickable) || pointerAncestor(t);
    const a = t.closest('a[href]');
    if (el) show(el, '#19e6ff'); else box.style.display = 'none';
    reportHover(el ? 'clickable' : 'none', el && a ? a.href : null);
  };
  let editable = false;
  const focusChanged = () => {
    const a = document.activeElement;
    const now = !!a && (a.isContentEditable || (a.matches && a.matches(textField)));
    if (now === editable) return;
    editable = now;
    report({ type: 'focus', editable: now });
  };
  addEventListener('focusin', focusChanged, true);
  addEventListener('focusout', () => setTimeout(focusChanged, 0), true);
  // The page moves under a still Pointer when it scrolls (grip, momentum, thumbstick): look again at the last Pointer position.
  let point = null, rehoverTimer = 0;
  const rehover = (force) => {
    if (!point) return;
    if (force) last = '';
    update({ target: document.elementFromPoint(point.x, point.y) });
  };
  window.__xrRehover = rehover;
  addEventListener('mousemove', (e) => { point = { x: e.clientX, y: e.clientY }; update(e); }, true);
  addEventListener('mousedown', (e) => { pressed = true; update(e); }, true);
  addEventListener('mouseup', (e) => { pressed = false; update(e); }, true);
  // The Pointer left the page (the Backend moves the mouse out of the viewport): nothing is hovered any more.
  addEventListener('mouseout', (e) => { if (e.relatedTarget) return; point = null; box.style.display = 'none'; reportHover('none'); }, true);
  addEventListener('scroll', () => { box.style.display = 'none'; clearTimeout(rehoverTimer); rehoverTimer = setTimeout(rehover, 100); }, true);
})();";
    }
}
