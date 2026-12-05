---
status: accepted
---

# OpenWebView is an embedded package in this repo, copied from a release

`com.reidpersson.openwebview` (the Android WebView layer behind the Headset Browser) moves from `openwebview-unity` into this repo as its own embedded package, `Packages/de.haw-kiel.de/openwebview`, next to `xrwebview`. Only XRWebview and XRClaw use it, 36 of its 37 own commits are ours and we do not plan to upstream, so a change that crossed both repos (tag, bump, tag, bump) cost more than the separation gave. It stays a separate package, not part of `xrwebview`, so the Android-only native code stays out of the Panel package and a Host app that wants only the Remote Browser stays possible. See #62.

## Considered Options

- **Copy of the `v0.1.0` release** (chosen): one commit, no merge base. The history stays in `openwebview-unity`, which is not archived and not touched, so this repo is the only place for changes from now on. The package README and CHANGELOG record the source repo, tag and commit, so later upstream changes are manual diffs.
- Import with history (`git subtree add`): rejected, the merge needs care and the history keeps its home in `openwebview-unity` anyway.

## Consequences

- The package id `com.reidpersson.openwebview`, the `OpenWebView` namespace and the asmdef names stay; Reid Persson's MIT notice stays in the package. A rename can be its own ticket.
- The package versions stay independent. One repo tag serves both UPM git URLs (`?path=Packages/de.haw-kiel.de/xrwebview#v0.5.0` and `...openwebview#v0.5.0`). A Host app still lists both, because UPM does not resolve transitive git URLs.
- Two copies exist while `openwebview-unity` stays unarchived; edits there do not reach this repo.
- Supersedes the dependency bullet of ADR 0005 (the UPM git dependency on `openwebview-unity`).
