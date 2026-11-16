using UnityEngine;
using UnityEngine.InputSystem;

namespace XRChromeWebview
{
    /// <summary>
    /// The Toolbar above the Panel: Back, Forward, Reload and the current page address. The B button goes Back. Pointing at its
    /// buttons does nothing until #33 rebuilds the Toolbar in the UI Toolkit document. Added to the Panel by <see cref="BrowserPanel"/>.
    /// </summary>
    public sealed class PanelToolbar : MonoBehaviour
    {
        static readonly Color Idle = new Color(0.16f, 0.17f, 0.2f);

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
        readonly InputAction backAction = new InputAction("Panel Back", InputActionType.Button, "<XRController>{RightHand}/{SecondaryButton}");
        ToolbarItem flashItem;
        float flashUntil, workUntil;
        readonly TextMesh[] labels = new TextMesh[5];
        string typedAddress; // null when the field is not being edited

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
            var source = panel.ShapeMaterial;
            for (var item = ToolbarItem.Back; item <= ToolbarItem.Address; item++)
            {
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(quad.GetComponent<Collider>()); // no pointing at the buttons until #33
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
            backAction.Enable();
        }

        void OnDisable()
        {
            AddressTyped -= OnAddressTyped;
            backAction.Disable();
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

            // While the activated button's action is working, its icon fades in and out.
            bool working = Time.time < workUntil;
            for (var i = ToolbarItem.Back; i <= ToolbarItem.Reload; i++)
            {
                float alpha = i == flashItem && working ? 0.5f + 0.5f * Mathf.Sin(Time.time * 8f) : 1f;
                labels[(int)i].color = new Color(1f, 1f, 1f, alpha);
            }

            if (backAction.WasPressedThisFrame()) Activate(ToolbarItem.Back);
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
