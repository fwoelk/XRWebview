using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace XRChromeWebview
{
    /// <summary>
    /// The Toolbar above the Panel: Back, Forward, Reload and the current page address. Operated by the pointing devices
    /// registered with the Panel (<see cref="IPanelPointerSource"/>, today the Controller ray); their Back button goes Back. Added to the Panel by <see cref="BrowserPanel"/>.
    /// </summary>
    public sealed class PanelToolbar : MonoBehaviour
    {
        static readonly Color Idle = new Color(0.16f, 0.17f, 0.2f), Hover = new Color(0.1f, 0.55f, 0.65f), Pressed = new Color(1f, 0.55f, 0.1f);

        /// <summary>Raised with the current address when the URL field is clicked; the Spatial Keyboard listens and opens for address entry.</summary>
        public static event System.Action<string> AddressClicked;

        static event System.Action<string> AddressTyped;

        /// <summary>Shows the text being typed in the URL field as it changes; null ends editing and shows the page address again.</summary>
        public static void ShowTypedAddress(string text) => AddressTyped?.Invoke(text);

        const float FlashSeconds = 0.6f, MaxWorkSeconds = 4f; // the icon pulses at least FlashSeconds, until the page has loaded, at most MaxWorkSeconds
        const int ShownAddressChars = 48;

        BrowserPanel panel;
        ToolbarLayout layout;
        readonly Material[] materials = new Material[5];
        TextMesh addressText;
        string address = "";
        IBrowserBackend subscribedTo;
        PanelReticle reticle;
        readonly FeedbackCueTracker cueTracker = new FeedbackCueTracker();
        ToolbarItem pressedItem, flashItem;
        float flashUntil, workUntil;
        readonly TextMesh[] labels = new TextMesh[5];
        string typedAddress; // null when the field is not being edited
        bool wasDown;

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
                else { text.text = Label(item); labels[(int)item] = text; }
            }
            // The Controller ray's end point exists only on XRI interactables: make the Panel and the Toolbar buttons one (colliders of the children included).
            if (GetComponent<XRBaseInteractable>() == null) gameObject.AddComponent<XRSimpleInteractable>();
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
            AddressTyped += OnAddressTyped;
        }

        void OnDisable()
        {
            AddressTyped -= OnAddressTyped;
            if (reticle != null) reticle.Hide(this);
            if (subscribedTo != null) { subscribedTo.UrlChanged -= OnUrl; subscribedTo.Loaded -= OnLoaded; }
            subscribedTo = null;
        }

        void Update()
        {
            if (materials[1] == null || panel == null) return;
            if (panel.Backend != subscribedTo)
            {
                if (subscribedTo != null) { subscribedTo.UrlChanged -= OnUrl; subscribedTo.Loaded -= OnLoaded; }
                subscribedTo = panel.Backend;
                if (subscribedTo != null) { subscribedTo.UrlChanged += OnUrl; subscribedTo.Loaded += OnLoaded; }
            }

            // The first pointing device that is on the Toolbar or holds its button wins, so a Controller ray and the mouse do not fight.
            Vector2 local = default;
            var item = ToolbarItem.None;
            bool down = false, back = false;
            foreach (var source in panel.PointerSources)
            {
                back |= source.BackPressedThisFrame;
                if (item != ToolbarItem.None || down) continue;
                bool valid = PanelPointing.TryLocal(source, transform, out var l);
                var hitItem = valid ? layout.HitTest(l) : ToolbarItem.None;
                bool pressed = valid && source.Select;
                if (hitItem == ToolbarItem.None && !pressed) continue;
                local = l; item = hitItem; down = pressed;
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
            for (var i = ToolbarItem.Back; i <= ToolbarItem.Address; i++)
                materials[(int)i].color = i == pressedItem && down ? Pressed : i == item ? Hover : Idle;

            // While the activated button's action is working, its icon fades in and out.
            bool working = Time.time < workUntil;
            for (var i = ToolbarItem.Back; i <= ToolbarItem.Reload; i++)
            {
                float alpha = i == flashItem && working ? 0.5f + 0.5f * Mathf.Sin(Time.time * 8f) : 1f;
                labels[(int)i].color = new Color(1f, 1f, 1f, alpha);
            }

            if (reticle == null) reticle = PanelReticle.GetOrCreate(transform, GetComponent<Renderer>().sharedMaterial);
            if (item != ToolbarItem.None)
            {
                var s = transform.localScale;
                var state = down && pressedItem != ToolbarItem.None ? PointerState.Pressed : PointerState.Idle;
                reticle.Show(this, new Vector2(local.x / s.x + 0.5f, local.y / s.y + 0.5f), PointerFeedback.Reticle(state, new HoverTarget(HoverKind.Clickable, null)));
            }
            else reticle.Hide(this);

            if (back) Activate(ToolbarItem.Back);
        }

        void OnUrl(string url)
        {
            address = url ?? "";
            OnLoaded(); // Back and Forward may send no load event, but the address changes
            if (typedAddress == null) ShowAddress();
        }

        void OnLoaded()
        {
            if (Time.time < workUntil) workUntil = Mathf.Max(Time.time, flashUntil);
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
            workUntil = item == ToolbarItem.Address ? 0f : Time.time + MaxWorkSeconds;
            if (item == ToolbarItem.Address) { AddressClicked?.Invoke(address); return; }
            if (!panel.TryGetConnectedBackend(out var backend)) return;
            switch (item)
            {
                case ToolbarItem.Back: backend.Back(); break;
                case ToolbarItem.Forward: backend.Forward(); break;
                case ToolbarItem.Reload: backend.Reload(); break;
            }
        }
    }
}
