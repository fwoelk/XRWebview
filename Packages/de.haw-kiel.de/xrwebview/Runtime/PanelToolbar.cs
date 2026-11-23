using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace XRWebview
{
    public enum ToolbarItem { None, Back, Forward, Reload, Address }

    /// <summary>What the Toolbar's address shows: the page address from its start, or while typing the end of the text with a caret, so the last typed character stays visible.</summary>
    public static class AddressDisplay
    {
        const int ShownChars = 48;

        public static string Format(string address, string typed)
        {
            if (typed != null)
                return (typed.Length <= ShownChars ? typed : "..." + typed.Substring(typed.Length - ShownChars)) + "|";
            address ??= "";
            return address.Length <= ShownChars ? address : address.Substring(0, ShownChars - 1) + "...";
        }
    }

    /// <summary>
    /// The Toolbar in the Panel's UXML: Back, Forward, Reload and the page address. XRI delivers the pointing; the buttons are UI Toolkit
    /// buttons. Clicking the address opens the Spatial Keyboard (see <see cref="AddressClicked"/>). The B button goes Back (<see cref="PanelChrome"/>).
    /// </summary>
    public sealed class PanelToolbar : IDisposable
    {
        /// <summary>Raised with the current address when the address is clicked; the Spatial Keyboard listens and opens for address entry.</summary>
        public static event Action<string> AddressClicked;

        static event Action<string> AddressTyped;

        /// <summary>Shows the text being typed in the address as it changes; null ends editing and shows the page address again.</summary>
        public static void ShowTypedAddress(string text) => AddressTyped?.Invoke(text);

        const float FlashSeconds = 0.6f, MaxWorkSeconds = 4f; // the icon pulses at least FlashSeconds, until the page has loaded, at most MaxWorkSeconds

        readonly Func<IBrowserBackend> backendSource;
        readonly Func<float> clock;
        readonly Button back, forward, reload, addressButton;
        string address = "";
        string typedAddress; // null when the address is not being edited
        IBrowserBackend subscribedTo;
        ToolbarItem flashItem;
        float flashUntil, workUntil;

        public PanelToolbar(VisualElement root, Func<IBrowserBackend> backendSource, Func<float> clock)
        {
            this.backendSource = backendSource;
            this.clock = clock;
            back = root.Q<Button>("back");
            forward = root.Q<Button>("forward");
            reload = root.Q<Button>("reload");
            addressButton = root.Q<Button>("address");
            foreach (var (button, item) in new[] { (back, ToolbarItem.Back), (forward, ToolbarItem.Forward), (reload, ToolbarItem.Reload), (addressButton, ToolbarItem.Address) })
                button.RegisterCallback<ClickEvent>(e => OnClick(e, item));
            AddressTyped += OnAddressTyped;
            ShowAddress();
        }

        // The Simulator's and the Editor's mouse also click the buttons (as mouse pointer events); only tracked pointers (ray and poke) count, as in the PageView.
        void OnClick(ClickEvent e, ToolbarItem item)
        {
            if (PanelInputMapping.IsTracked(e.pointerType)) Press(item);
        }

        public void Dispose()
        {
            AddressTyped -= OnAddressTyped;
            Unsubscribe();
        }

        /// <summary>The activated button's action: Back, Forward and Reload go to the Backend, the address opens the keyboard.</summary>
        public void Press(ToolbarItem item)
        {
            float now = clock();
            flashItem = item;
            flashUntil = now + FlashSeconds;
            workUntil = item == ToolbarItem.Address ? 0f : now + MaxWorkSeconds;
            if (item == ToolbarItem.Address) { AddressClicked?.Invoke(address); return; }
            var backend = backendSource();
            if (backend == null || !backend.IsConnected) return;
            switch (item)
            {
                case ToolbarItem.Back: backend.Back(); break;
                case ToolbarItem.Forward: backend.Forward(); break;
                case ToolbarItem.Reload: backend.Reload(); break;
            }
        }

        /// <summary>Follows a recreated Backend, greys Back and Forward at the ends of the history, and fades the icon of the activated button in and out while its action is working.</summary>
        public void Tick()
        {
            var current = backendSource();
            if (current != subscribedTo)
            {
                Unsubscribe();
                subscribedTo = current;
                if (subscribedTo != null) { subscribedTo.UrlChanged += OnUrl; subscribedTo.Loaded += OnLoaded; }
            }

            back.SetEnabled(current is { CanGoBack: true });
            forward.SetEnabled(current is { CanGoForward: true });
            bool working = clock() < workUntil;
            Pulse(back, ToolbarItem.Back, working);
            Pulse(forward, ToolbarItem.Forward, working);
            Pulse(reload, ToolbarItem.Reload, working);
        }

        void Pulse(Button button, ToolbarItem item, bool working)
        {
            float alpha = item == flashItem && working ? 0.5f + 0.5f * Mathf.Sin(clock() * 8f) : 1f;
            button.style.color = new Color(1f, 1f, 1f, alpha);
        }

        void Unsubscribe()
        {
            if (subscribedTo != null) { subscribedTo.UrlChanged -= OnUrl; subscribedTo.Loaded -= OnLoaded; }
            subscribedTo = null;
        }

        void OnUrl(string url)
        {
            address = url ?? "";
            OnLoaded(); // Back and Forward may send no load event, but the address changes
            if (typedAddress == null) ShowAddress();
        }

        void OnLoaded()
        {
            float now = clock();
            if (now < workUntil) workUntil = Mathf.Max(now, flashUntil);
        }

        void OnAddressTyped(string text)
        {
            typedAddress = text;
            ShowAddress();
        }

        void ShowAddress() => addressButton.text = AddressDisplay.Format(address, typedAddress);
    }
}
