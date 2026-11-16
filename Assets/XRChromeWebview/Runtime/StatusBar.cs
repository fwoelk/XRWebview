using UnityEngine.UIElements;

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

    /// <summary>The Status Bar in the Panel's UXML, below the page view: connection state, page loading and a hovered link.</summary>
    public sealed class StatusBar
    {
        readonly Label label;

        public StatusBar(VisualElement root) => label = root.Q<Label>("status");

        /// <summary>Shows the state of <paramref name="backend"/> (nothing while there is none) or the hovered <paramref name="link"/>.</summary>
        public void Update(IBrowserBackend backend, string link)
        {
            if (backend == null) { label.text = ""; return; }
            label.text = StatusBarText.Format(backend.State, backend.IsLoading, link);
            label.EnableInClassList("status-lost", backend.State == ConnectionState.Lost);
            label.EnableInClassList("status-loading", backend.State != ConnectionState.Lost && backend.IsLoading);
        }
    }
}
