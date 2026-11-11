using UnityEngine;
using UnityEngine.InputSystem;

namespace XRChromeWebview
{
    /// <summary>
    /// Drives a <see cref="BrowserPanel"/> from the mouse and keyboard in the Game view (Editor play mode or a desktop build).
    /// The mouse ray is cast against the Panel's collider; the hit texture coordinate feeds the same Backend pointer calls XR rays will use.
    /// Keyboard routing rule: text and Enter/Backspace/Tab go to the page while the pointer is over the Panel, or after the Panel was
    /// last clicked (a click anywhere else takes the focus away again).
    /// </summary>
    [RequireComponent(typeof(BrowserPanel), typeof(MeshCollider))]
    public sealed class MouseKeyboardPanelInput : MonoBehaviour
    {
        [Tooltip("Camera that looks at the Panel. Empty: Camera.main.")]
        [SerializeField] Camera viewCamera;
        [Tooltip("Page pixels per Input System scroll unit (a wheel notch is about 120 on Windows).")]
        [SerializeField] float scrollPixelsPerUnit = 1f;

        BrowserPanel panel;
        MeshCollider panelCollider;
        Vector2 lastUv;
        bool hovering;
        bool focused;
        PanelReticle reticle;
        readonly bool[] pressed = new bool[3];

        void Awake()
        {
            panel = GetComponent<BrowserPanel>();
            panelCollider = GetComponent<MeshCollider>();
        }

        Keyboard subscribedKeyboard;
        char highSurrogate;

        void OnEnable()
        {
            Subscribe(Keyboard.current);
            InputSystem.onDeviceChange += OnDeviceChange;
        }

        void OnDisable()
        {
            InputSystem.onDeviceChange -= OnDeviceChange;
            Subscribe(null);
            if (reticle != null) reticle.Hide(this);
            panel.PointerOver = false;
        }

        // Keyboards can appear later (or be replaced); always follow Keyboard.current.
        void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (device is Keyboard) Subscribe(Keyboard.current);
        }

        void Subscribe(Keyboard keyboard)
        {
            if (subscribedKeyboard == keyboard) return;
            if (subscribedKeyboard != null) subscribedKeyboard.onTextInput -= OnTextInput;
            subscribedKeyboard = keyboard;
            if (keyboard != null) keyboard.onTextInput += OnTextInput;
        }

        IBrowserBackend ConnectedBackend => panel.Backend is { IsConnected: true } b ? b : null;

        void Update()
        {
            var mouse = Mouse.current;
            var backend = ConnectedBackend;
            if (mouse == null || backend == null) return;

            var cam = viewCamera != null ? viewCamera : Camera.main;
            hovering = false;
            if (cam != null)
            {
                var ray = cam.ScreenPointToRay(mouse.position.ReadValue());
                if (panelCollider.Raycast(ray, out var hit, float.MaxValue))
                {
                    hovering = true;
                    if (hit.textureCoord != lastUv || mouse.delta.ReadValue() != Vector2.zero)
                        backend.PointerMove(hit.textureCoord);
                    lastUv = hit.textureCoord;
                }
            }

            panel.PointerOver = hovering;
            Button(mouse.leftButton, PointerButton.Left, backend);
            Button(mouse.middleButton, PointerButton.Middle, backend);
            Button(mouse.rightButton, PointerButton.Right, backend);

            panel.PointerState = pressed[0] || pressed[1] || pressed[2] ? PointerState.Pressed : PointerState.Idle;
            if (reticle == null) reticle = PanelReticle.GetOrCreate(panel.transform, panel.GetComponent<Renderer>().sharedMaterial);
            if (hovering) reticle.Show(this, lastUv, PointerFeedback.Reticle(panel.PointerState, panel.Hover));
            else reticle.Hide(this);

            var scroll = mouse.scroll.ReadValue();
            if (hovering && scroll != Vector2.zero)
                backend.Scroll(lastUv, PanelInputMapping.ScrollDelta(scroll, scrollPixelsPerUnit));

            if (focused || hovering)
            {
                var kb = Keyboard.current;
                if (kb == null) return;
                if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) backend.Key(BrowserKey.Enter);
                if (kb.backspaceKey.wasPressedThisFrame) backend.Key(BrowserKey.Backspace);
                if (kb.tabKey.wasPressedThisFrame) backend.Key(BrowserKey.Tab);
            }
        }

        void Button(UnityEngine.InputSystem.Controls.ButtonControl control, PointerButton button, IBrowserBackend backend)
        {
            int i = (int)button;
            if (control.wasPressedThisFrame)
            {
                focused = hovering;
                if (hovering)
                {
                    pressed[i] = true;
                    backend.PointerDown(lastUv, button);
                    panel.NotifyPagePressed();
                }
            }
            // Release is sent even when the pointer left the Panel, so the page never keeps a stuck button.
            if (control.wasReleasedThisFrame && pressed[i])
            {
                pressed[i] = false;
                backend.PointerUp(lastUv, button);
            }
        }

        void OnTextInput(char c)
        {
            if (!(focused || hovering)) return;
            // onTextInput delivers UTF-16 code units; send a surrogate pair as one string, never a lone surrogate.
            string raw;
            if (char.IsHighSurrogate(c)) { highSurrogate = c; return; }
            if (char.IsLowSurrogate(c))
            {
                if (highSurrogate == 0) return;
                raw = new string(new[] { highSurrogate, c });
                highSurrogate = '\0';
            }
            else { highSurrogate = '\0'; raw = c.ToString(); }
            var text = PanelInputMapping.FilterText(raw);
            if (text.Length > 0) ConnectedBackend?.InsertText(text);
        }
    }
}
