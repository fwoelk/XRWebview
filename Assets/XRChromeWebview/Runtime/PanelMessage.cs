using UnityEngine.UIElements;

namespace XRChromeWebview
{
    /// <summary>Error text over the page view in the Panel's UXML, in front of an opaque backdrop.</summary>
    public sealed class PanelMessage
    {
        readonly VisualElement element;
        readonly Label text;

        public PanelMessage(VisualElement root)
        {
            element = root.Q("message");
            text = root.Q<Label>("message-text");
        }

        public void Show(string message)
        {
            text.text = message;
            element.style.display = DisplayStyle.Flex;
        }

        public void Hide() => element.style.display = DisplayStyle.None;
    }
}
