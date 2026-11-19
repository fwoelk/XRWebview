# Keyboard Sample

Connects XRI's Spatial Keyboard to the Remote Browser Panel: a controller button (right primary) opens the keyboard, and submitting types the text into the focused page field and presses Enter.

The package compiles and the Panel works without this Sample. Typing needs two imports, in this order (Package Manager > package > Samples > Import):

1. XR Interaction Toolkit > **Spatial Keyboard** (provides the `Unity.XR.Interaction.Toolkit.Samples.SpatialKeyboard` assembly and its TextMeshPro dependencies).
2. XR Webview > **Keyboard** (this Sample: `SpatialKeyboardToggle`, `SpatialKeyboardRig.prefab`).

Then put `SpatialKeyboardRig.prefab` into the scene and assign the Panel to its `SpatialKeyboardToggle`.
