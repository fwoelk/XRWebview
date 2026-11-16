---
status: accepted
---

# The Panel is a world-space UI Toolkit document, and XRI owns its input

The Panel was a textured Quad whose pointing input read the controller buttons through its own `InputAction`s and did its own hit-testing, while XRI hovered and selected the same Panel with the rig's bindings. Two input owners on the same buttons made headset interaction hard. The Panel now shows the Remote Browser's Frame in a page view element of a world-space UI Toolkit document, and XRI passes ray and poke input to it as UI Toolkit pointer events, as in the XRI World Space UI sample. We pass the Toolbar, both hands and controller poke through XRI and remove our own hit-testing. In return, the page view only sees what XRI sends: the primary button, the thumbstick as wheel, and no grip. A grip on the document is an XRI select, which blocks that interactor's UI input. See #30.

## Consequences

- Do not add `InputAction`s for pointing at the Panel. B (Back), A (keyboard) and the Spatial Keyboard (uGUI) stay outside UI Toolkit.
- The page view takes only tracked pointer events and ignores `pointerType == mouse`, because the XR Interaction Simulator is driven by the mouse. There is no Editor mouse path.
