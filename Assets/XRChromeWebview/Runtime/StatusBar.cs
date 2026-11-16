using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>Text of the Status Bar for the connection and loading state.</summary>
    public static class StatusBarText
    {
        public static string Format(ConnectionState state, bool loading, string link = null)
        {
            switch (state)
            {
                case ConnectionState.Connecting: return "Connecting…";
                case ConnectionState.Lost: return "Connection lost, retrying…";
                default:
                    if (!string.IsNullOrEmpty(link)) return link;
                    return loading ? "Connected · Loading…" : "Connected";
            }
        }
    }

    /// <summary>Strip below the Panel showing the connection state, page loading and a hovered link. A child of the Panel, created by <see cref="BrowserPanel"/>.</summary>
    public sealed class StatusBar : MonoBehaviour
    {
        IBrowserBackend backend;
        BrowserPanel owner;
        TextMesh text;

        public static StatusBar Attach(BrowserPanel panel, IBrowserBackend backend)
        {
            var go = new GameObject("StatusBar");
            go.transform.SetParent(panel.transform, false);
            var bar = go.AddComponent<StatusBar>();
            bar.Init(panel, backend);
            return bar;
        }

        void Init(BrowserPanel browserPanel, IBrowserBackend source)
        {
            owner = browserPanel;
            var panel = browserPanel.transform;
            backend = source;
            // Panel is scaled (aspect, 1, 1); undo it so the text is not stretched.
            transform.localScale = new Vector3(1f / panel.localScale.x, 1f / panel.localScale.y, 1f);
            transform.localPosition = new Vector3(0f, -0.5f, -0.01f);
            text = PanelText.Add(gameObject, TextAnchor.UpperCenter, Color.white, 0.006f);
        }

        void Update()
        {
            text.text = StatusBarText.Format(backend.State, backend.IsLoading, owner.HoverLink);
            text.color = backend.State == ConnectionState.Lost ? new Color(1f, 0.6f, 0.3f)
                : backend.IsLoading ? new Color(0.5f, 0.9f, 1f) : Color.white;
        }
    }
}
