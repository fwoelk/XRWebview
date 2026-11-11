using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;

namespace XRChromeWebview
{
    /// <summary>
    /// The Toolbar above the Panel: Back, Forward, Reload and the current page address. Pressed by the right Controller ray
    /// (trigger) and by the mouse; the right controller's B button goes Back. Added to the Panel by <see cref="BrowserPanel"/>.
    /// The ray is intersected with the Panel plane here, so the Toolbar needs no colliders.
    /// </summary>
    public sealed class PanelToolbar : MonoBehaviour
    {
        static readonly Color Idle = new Color(0.16f, 0.17f, 0.2f), Hover = new Color(0.1f, 0.55f, 0.65f), Pressed = new Color(1f, 0.55f, 0.1f);

        /// <summary>Raised with the current address when the URL field is clicked; the Spatial Keyboard listens and opens for address entry.</summary>
        public static event System.Action<string> AddressClicked;

        static event System.Action<string> AddressTyped;

        /// <summary>Shows the text being typed in the URL field as it changes; null ends editing and shows the page address again.</summary>
        public static void ShowTypedAddress(string text) => AddressTyped?.Invoke(text);

        const float FlashSeconds = 0.3f;
        const int ShownAddressChars = 48;

        BrowserPanel panel;
        ToolbarLayout layout;
        readonly Material[] materials = new Material[5];
        TextMesh addressText;
        string address = "";
        IBrowserBackend subscribedTo;
        ControllerRayPanelInput rayInput;
        PanelReticle reticle;
        readonly FeedbackCueTracker cueTracker = new FeedbackCueTracker();
        ToolbarItem pressedItem, flashItem;
        float flashUntil;
        string typedAddress; // null when the field is not being edited
        bool wasDown;
        readonly InputAction selectAction = new InputAction("Toolbar Select", InputActionType.Button, "<XRController>{RightHand}/{TriggerButton}");
        readonly InputAction backAction = new InputAction("Toolbar Back", InputActionType.Button, "<XRController>{RightHand}/{SecondaryButton}");

        public static PanelToolbar Create(BrowserPanel panel)
        {
            var toolbar = panel.gameObject.AddComponent<PanelToolbar>();
            toolbar.panel = panel;
            return toolbar;
        }

        void Start()
        {
            var s = transform.localScale;
            layout = new ToolbarLayout(s.x, s.y);
            var root = new GameObject("Toolbar").transform;
            root.SetParent(transform, false);
            root.localPosition = new Vector3(0f, 0f, -0.005f);
            root.localScale = new Vector3(1f / s.x, 1f / s.y, 1f); // child units are meters
            var source = GetComponent<Renderer>().sharedMaterial;
            for (var item = ToolbarItem.Back; item <= ToolbarItem.Address; item++)
            {
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                // The collider lets the Controller ray's curve end on the button, like it does on the Panel.
                Destroy(quad.GetComponent<Collider>());
                quad.AddComponent<BoxCollider>();
                quad.name = item.ToString();
                quad.transform.SetParent(root, false);
                var size = layout.Size(item);
                var c = layout.Center(item);
                quad.transform.localPosition = new Vector3(c.x, c.y, 0f);
                quad.transform.localScale = new Vector3(size.x, size.y, 1f);
                materials[(int)item] = new Material(source) { mainTexture = null, color = Idle };
                quad.GetComponent<Renderer>().sharedMaterial = materials[(int)item];

                var label = new GameObject("Label");
                label.transform.SetParent(root, false);
                label.AddComponent<MeshRenderer>();
                bool isAddress = item == ToolbarItem.Address;
                var text = PanelText.Add(label, isAddress ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter, Color.white, isAddress ? 0.005f : 0.007f);
                text.alignment = isAddress ? TextAlignment.Left : TextAlignment.Center;
                label.transform.localPosition = new Vector3(isAddress ? c.x - size.x / 2f + 0.015f : c.x, c.y, -0.002f);
                if (isAddress) { addressText = text; text.text = address; }
                else text.text = Label(item);
            }
        }

        static string Label(ToolbarItem item)
        {
            switch (item)
            {
                case ToolbarItem.Back: return "<";
                case ToolbarItem.Forward: return ">";
                default: return "R";
            }
        }

        void OnEnable()
        {
            selectAction.Enable();
            backAction.Enable();
            AddressTyped += OnAddressTyped;
        }

        void OnDisable()
        {
            selectAction.Disable();
            backAction.Disable();
            AddressTyped -= OnAddressTyped;
            if (reticle != null) reticle.Hide(this);
            if (subscribedTo != null) subscribedTo.UrlChanged -= OnUrl;
            subscribedTo = null;
        }

        void Update()
        {
            if (materials[1] == null || panel == null) return;
            if (panel.Backend != subscribedTo)
            {
                if (subscribedTo != null) subscribedTo.UrlChanged -= OnUrl;
                subscribedTo = panel.Backend;
                if (subscribedTo != null) subscribedTo.UrlChanged += OnUrl;
            }

            // The Controller ray wins while it is on the Toolbar or holds the trigger; otherwise the mouse (Editor, desktop) is used.
            bool rayValid = TryRayPoint(out var local);
            var item = rayValid ? layout.HitTest(local) : ToolbarItem.None;
            bool down = rayValid && selectAction.IsPressed();
            if (item == ToolbarItem.None && !down && Mouse.current != null && TryMousePoint(out var mouseLocal))
            {
                local = mouseLocal;
                item = layout.HitTest(local);
                down = Mouse.current.leftButton.isPressed;
            }
            if (down && !wasDown) pressedItem = item;
            if (!down && wasDown)
            {
                if (pressedItem != ToolbarItem.None && pressedItem == item) Activate(pressedItem);
                pressedItem = ToolbarItem.None;
            }
            wasDown = down;
            var cues = cueTracker.Step(item != ToolbarItem.None, down && pressedItem != ToolbarItem.None ? PointerState.Pressed : PointerState.Idle, new HoverTarget(HoverKind.Clickable, null));
            if (cues.Haptic != HapticCue.None || cues.Sound != SoundCue.None)
            {
                var c = layout.Center(item != ToolbarItem.None ? item : pressedItem);
                var s = transform.localScale;
                FeedbackOutput.Instance.Play(cues, transform.TransformPoint(new Vector3(c.x / s.x, c.y / s.y, 0f)));
            }
            // A pulse on the activated button while its action is running (and for a moment after the press).
            bool working = Time.time < flashUntil || (flashItem != ToolbarItem.Address && subscribedTo != null && subscribedTo.IsLoading);
            for (var i = ToolbarItem.Back; i <= ToolbarItem.Address; i++)
            {
                var color = i == pressedItem && down ? Pressed : i == item ? Hover : Idle;
                if (i == flashItem && working) color = Color.Lerp(Hover, Pressed, 0.5f + 0.5f * Mathf.Sin(Time.time * 14f));
                materials[(int)i].color = color;
            }

            if (reticle == null) reticle = PanelReticle.GetOrCreate(transform, GetComponent<Renderer>().sharedMaterial);
            if (item != ToolbarItem.None)
            {
                var s = transform.localScale;
                var state = down && pressedItem != ToolbarItem.None ? PointerState.Pressed : PointerState.Idle;
                reticle.Show(this, new Vector2(local.x / s.x + 0.5f, local.y / s.y + 0.5f), PointerFeedback.Reticle(state, new HoverTarget(HoverKind.Clickable, null)));
            }
            else reticle.Hide(this);

            if (backAction.WasPressedThisFrame()) Activate(ToolbarItem.Back);
        }

        void OnUrl(string url)
        {
            address = url ?? "";
            if (typedAddress == null) ShowAddress();
        }

        void OnAddressTyped(string text)
        {
            typedAddress = text;
            ShowAddress();
        }

        // The page address from its start; while typing, the end of the text with a caret, so the last typed character stays visible.
        void ShowAddress()
        {
            if (addressText == null) return;
            if (typedAddress != null)
                addressText.text = (typedAddress.Length <= ShownAddressChars ? typedAddress : "..." + typedAddress.Substring(typedAddress.Length - ShownAddressChars)) + "|";
            else
                addressText.text = address.Length <= ShownAddressChars ? address : address.Substring(0, ShownAddressChars - 1) + "...";
        }

        void Activate(ToolbarItem item)
        {
            flashItem = item;
            flashUntil = Time.time + FlashSeconds;
            if (item == ToolbarItem.Address) { AddressClicked?.Invoke(address); return; }
            if (!panel.TryGetConnectedBackend(out var backend)) return;
            switch (item)
            {
                case ToolbarItem.Back: backend.Back(); break;
                case ToolbarItem.Forward: backend.Forward(); break;
                case ToolbarItem.Reload: backend.Reload(); break;
            }
        }

        // Where the Controller ray's curve ends, if that is on the Panel plane (the Toolbar buttons have colliders).
        bool TryRayPoint(out Vector2 local)
        {
            local = default;
            if (rayInput == null) rayInput = FindFirstObjectByType<ControllerRayPanelInput>();
            if (rayInput == null || rayInput.Interactor == null || rayInput.Interactor.TryGetCurveEndPoint(out var end) == EndPointType.None) return false;
            var plane = new Plane(-transform.forward, transform.position);
            if (Mathf.Abs(plane.GetDistanceToPoint(end)) > 0.03f) return false;
            var p = transform.InverseTransformPoint(end);
            local = new Vector2(p.x * transform.localScale.x, p.y * transform.localScale.y);
            return true;
        }

        bool TryMousePoint(out Vector2 local)
        {
            local = default;
            var cam = Camera.main;
            if (cam == null) return false;
            return TryPlanePoint(cam.ScreenPointToRay(Mouse.current.position.ReadValue()), out local);
        }

        // Meters from the Panel center on the Panel plane (y up).
        bool TryPlanePoint(Ray ray, out Vector2 local)
        {
            local = default;
            var plane = new Plane(-transform.forward, transform.position);
            if (!plane.Raycast(ray, out float t)) return false;
            var p = transform.InverseTransformPoint(ray.GetPoint(t));
            local = new Vector2(p.x * transform.localScale.x, p.y * transform.localScale.y);
            return true;
        }
    }
}
