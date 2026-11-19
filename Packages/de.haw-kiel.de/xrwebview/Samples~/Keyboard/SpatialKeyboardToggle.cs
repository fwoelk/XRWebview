using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Samples.SpatialKeyboard;

namespace XRWebview
{
    /// <summary>
    /// Opens and closes the (unmodified) XRI Spatial Keyboard with a controller button. Submitting the keyboard types the text into the
    /// Remote Browser's focused page field and presses Enter (<see cref="KeyboardSubmit"/>).
    /// </summary>
    public sealed class SpatialKeyboardToggle : MonoBehaviour
    {
        [SerializeField] XRKeyboard keyboard;
        [Tooltip("The Panel the keyboard types into.")]
        [SerializeField] BrowserPanel panel;
        [SerializeField] InputAction toggleAction = new InputAction("Toggle Spatial Keyboard", InputActionType.Button, "<XRController>{RightHand}/primaryButton");
        [Tooltip("Where the keyboard opens, relative to the head (yaw only): metres ahead, metres below eye level.")]
        [SerializeField] Vector2 openOffset = new Vector2(0.7f, -0.4f);
        [Tooltip("Pitch of the opened keyboard towards the head, in degrees.")]
        [SerializeField] float openTilt = 20f;

        readonly KeyboardTargetTracker target = new KeyboardTargetTracker();
        string sentText = ""; // keyboard text already typed into the page field
        bool suppressTyping;
        bool pageFieldFocused;
        float lastKeyPressTime = float.NegativeInfinity;
        Coroutine pendingBlur;
        const float BlurDelay = 0.4f, KeyPressGrace = 0.6f;

        void Awake()
        {
            if (keyboard == null) keyboard = GetComponentInChildren<XRKeyboard>(true);
            if (panel == null) Debug.LogError("SpatialKeyboardToggle: assign the Panel.", this);
            keyboard.gameObject.SetActive(false);
        }

        void OnEnable()
        {
            toggleAction.performed += OnTogglePressed;
            toggleAction.Enable();
            PanelToolbar.AddressClicked += OpenForAddress;
            if (panel != null)
            {
                panel.EditableFocusChanged += OnPageFocusChanged;
                panel.PagePressed += OnPagePressed;
            }
            keyboard.onTextSubmitted.AddListener(OnTextSubmitted);
            keyboard.onClosed.AddListener(OnKeyboardClosed);
            keyboard.onKeyPressed.AddListener(OnKeyPressed);
            keyboard.onTextUpdated.AddListener(OnTextUpdated);
        }

        void OnKeyPressed(KeyboardKeyEventArgs args)
        {
            lastKeyPressTime = Time.unscaledTime;
            FeedbackOutput.Instance.Play(new FeedbackCues(HapticCue.Click, SoundCue.Click), args.key.transform.position);
        }

        void OnDisable()
        {
            toggleAction.performed -= OnTogglePressed;
            toggleAction.Disable();
            PanelToolbar.AddressClicked -= OpenForAddress;
            if (panel != null)
            {
                panel.EditableFocusChanged -= OnPageFocusChanged;
                panel.PagePressed -= OnPagePressed;
            }
            if (keyboard != null)
            {
                keyboard.onTextSubmitted.RemoveListener(OnTextSubmitted);
                keyboard.onClosed.RemoveListener(OnKeyboardClosed);
                keyboard.onKeyPressed.RemoveListener(OnKeyPressed);
                keyboard.onTextUpdated.RemoveListener(OnTextUpdated);
            }
        }

        // Leaving the URL field (keyboard closed, a click on the page, a page field gaining or losing focus) returns typing to the page.
        void OnKeyboardClosed(KeyboardTextEventArgs _)
        {
            target.LeftAddress();
            PanelToolbar.ShowTypedAddress(null);
        }

        // Every keypress goes to the associated field at once: the page field, or the Toolbar URL field.
        void OnTextUpdated(KeyboardTextEventArgs args)
        {
            if (suppressTyping) return;
            if (target.Target == KeyboardTarget.Address) { PanelToolbar.ShowTypedAddress(args.keyboardText); return; }
            if (panel == null || !panel.TryGetConnectedBackend(out var backend)) return;
            KeyboardTyping.Send(backend, sentText, args.keyboardText);
            sentText = args.keyboardText;
        }

        // Clicking the page while the URL field is being edited ends the edit and hides the keyboard.
        void OnPagePressed()
        {
            bool editingAddress = target.Target == KeyboardTarget.Address && keyboard.isOpen;
            target.LeftAddress();
            if (editingAddress) keyboard.Close();
        }

        /// <summary>Opens the keyboard with the current address editable; submitting loads it (or searches) instead of typing into the page.</summary>
        public void OpenForAddress(string currentAddress)
        {
            if (keyboard.isOpen) keyboard.Close();
            PlaceInFrontOfHead();
            target.AddressRequested(); // after Close(), whose closed event returns the target to the page
            suppressTyping = true;
            keyboard.Open(currentAddress ?? string.Empty);
            suppressTyping = false;
            PanelToolbar.ShowTypedAddress(keyboard.text);
        }

        void OnTogglePressed(InputAction.CallbackContext _) => Apply(KeyboardVisibility.OnToggle(keyboard.isOpen));

        // The keyboard follows text-field focus on the page; A still toggles it by hand.
        void OnPageFocusChanged(bool focused)
        {
            pageFieldFocused = focused;
            if (focused)
            {
                if (pendingBlur != null) { StopCoroutine(pendingBlur); pendingBlur = null; }
                Apply(KeyboardVisibility.OnPageFocus(true, keyboard.isOpen, target.Target));
                target.LeftAddress();
            }
            else if (pendingBlur == null) pendingBlur = StartCoroutine(CloseAfterBlur());
        }

        // Losing focus hides the keyboard, unless focus returns at once (switching fields) or the loss comes with a key press on the keyboard itself.
        System.Collections.IEnumerator CloseAfterBlur()
        {
            yield return new WaitForSecondsRealtime(BlurDelay);
            pendingBlur = null;
            if (pageFieldFocused || Time.unscaledTime - lastKeyPressTime < KeyPressGrace) yield break;
            Apply(KeyboardVisibility.OnPageFocus(false, keyboard.isOpen, target.Target));
        }

        void Apply(KeyboardAction action)
        {
            if (action == KeyboardAction.Close) keyboard.Close();
            else if (action == KeyboardAction.ClearForPage)
            {
                suppressTyping = true;
                keyboard.Clear();
                suppressTyping = false;
                sentText = "";
            }
            else if (action == KeyboardAction.OpenForPage)
            {
                if (keyboard.isOpen) keyboard.Close();
                target.LeftAddress();
                Toggle();
            }
        }

        public void Toggle()
        {
            if (keyboard.isOpen) { keyboard.Close(); return; }
            PlaceInFrontOfHead();
            suppressTyping = true;
            keyboard.OpenCleared();
            suppressTyping = false;
            sentText = "";
        }

        void PlaceInFrontOfHead()
        {
            var head = Camera.main != null ? Camera.main.transform : null;
            if (head != null)
            {
                var flatForward = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
                if (flatForward == Vector3.zero) flatForward = Vector3.forward;
                var yaw = Quaternion.LookRotation(flatForward, Vector3.up);
                keyboard.transform.SetPositionAndRotation(
                    head.position + flatForward * openOffset.x + Vector3.up * openOffset.y,
                    yaw * Quaternion.Euler(openTilt, 0f, 0f));
            }
        }

        void OnTextSubmitted(KeyboardTextEventArgs args)
        {
            if (panel == null || !panel.TryGetConnectedBackend(out var backend)) return;
            KeyboardSubmit.Submit(backend, args.keyboardText, target.Target);
        }
    }
}
