# Chrome on a headset, running on the laptop

* The Remote Browser is headless Chrome running on the user's laptop. Nothing sits in between (no backend server).
* It is mirrored to a Panel in Unity (Editor or Meta Quest 3) using CDP (https://chromedevtools.github.io/devtools-protocol/).
* It can be steered via controllers or touch.

## Start the Remote Browser

```
Packages/de.haw-kiel.de/xrwebview/Scripts~/start-remote-browser.sh
```

Starts headless Chrome with its debugging port on localhost only (default 9222, override with `PORT`) and a throwaway profile, and runs `adb reverse` so a Quest connected over USB reaches it as localhost. Ctrl-C stops Chrome and removes the bridge. Overrides: `CHROME`, `ADB`, `PORT`.

`Packages/de.haw-kiel.de/xrwebview/Scripts~/test-start-remote-browser.sh` checks this behavior (uses a fake adb).

## details
see [[handoff-openwebview-remote-chrome-cdp.md]]
