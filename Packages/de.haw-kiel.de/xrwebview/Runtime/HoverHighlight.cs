namespace XRWebview
{
    /// <summary>
    /// Script injected into every page of the Remote Browser: reports the Hover target under the Pointer and editable focus
    /// to Unity. It draws nothing into the page: the Reticle and <c>HoverChanged</c> show the Hover target.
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
  const textField = 'textarea,[contenteditable=""""],[contenteditable=true],[role=textbox],[role=searchbox],[role=combobox],' +
    'input:not([type]),input[type=text],input[type=search],input[type=email],input[type=url],input[type=password],input[type=number],input[type=tel]';
  const clickable = 'a,button,input,select,summary,label,[role=button],[role=link],[role=tab],[role=menuitem],[role=checkbox],[role=option],[onclick],[tabindex]:not([tabindex=""-1""])';
  // Elements made clickable by script often only show it through the pointer cursor.
  const pointerAncestor = (el) => {
    for (let n = el; n && n !== document.body && n.nodeType === 1; n = n.parentElement)
      if (getComputedStyle(n).cursor === 'pointer') return n;
    return null;
  };
  // Report changes of the Hover target and of editable focus to Unity, only when they change.
  let last = '';
  const report = (o) => { if (typeof window.xrReport === 'function') window.xrReport(JSON.stringify(o)); };
  const reportHover = (kind, link) => {
    const key = kind + '|' + (link || '');
    if (key === last) return;
    last = key;
    report({ type: 'hover', kind: kind, link: link || null });
  };
  const update = (e) => {
    const t = e.target && e.target.closest ? e.target : null;
    if (!t) { reportHover('none'); return; }
    const field = t.closest(textField);
    if (field) { reportHover('textField'); return; }
    const el = t.closest(clickable) || pointerAncestor(t);
    const a = t.closest('a[href]');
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
  addEventListener('mousedown', update, true);
  addEventListener('mouseup', update, true);
  // The Pointer left the page (the Backend moves the mouse out of the viewport): nothing is hovered any more.
  addEventListener('mouseout', (e) => { if (e.relatedTarget) return; point = null; reportHover('none'); }, true);
  addEventListener('scroll', () => { clearTimeout(rehoverTimer); rehoverTimer = setTimeout(rehover, 100); }, true);
})();";
    }
}
