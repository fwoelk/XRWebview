---
status: accepted
---

# Hover classification is pushed from page events, not drawn as a DOM overlay

_Moved from `openwebview-unity` (its ADR 0001) with #62. "Hover kind" there is the **Hover target** in the GLOSSARY; its `Frame` kind is an embedded document, not the GLOSSARY's **Frame** (one page image)._

To support XR haptics, reticle shape changes, and link previews, Unity needs to know what kind of element is under the pointer. The obvious approach is to inject an overlay `<div>` that follows the pointer and reads what it sits on. Instead we inject a `mouseover`/`mouseout` listener that classifies the hovered element in place, coalesces changes with `requestAnimationFrame`, and pushes only `(kind, url)` changes across the existing JS interface — never polling and never mutating the DOM.

The panel's texture is produced by periodic `Bitmap` capture, so any forced Chromium repaint costs a captured frame; a moving overlay guarantees one on every hover change. An event-driven hook also composes with the change-only and coalescing rules, which bound a 50-link sweep to one message per frame.

Consequences worth knowing: the reported element is only as fresh as the last pointer event, so scroll and zoom force a hover re-dispatch to re-hit-test under a stationary pointer; and classification sees only the document it is injected into, which is why embedded documents are opaque (see ADR 0008).
