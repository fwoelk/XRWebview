using UnityEngine.UIElements;

namespace XRWebview
{
    /// <summary>Text of the Status Bar (the <c>status</c> label in the Panel's UXML) for the connection and loading state.</summary>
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

        /// <summary>Shows the state of <paramref name="backend"/> (nothing while there is none) or the hovered <paramref name="link"/> on <paramref name="label"/>.</summary>
        public static void Apply(Label label, IBrowserBackend backend, string link)
        {
            if (backend == null) { label.text = ""; return; }
            label.text = Format(backend.State, backend.IsLoading, link);
            label.EnableInClassList("status-lost", backend.State == ConnectionState.Lost);
            label.EnableInClassList("status-loading", backend.State != ConnectionState.Lost && backend.IsLoading);
        }

        internal static string BackendName(IBrowserBackend backend)
        {
            if (backend is CdpBackend) return "Remote Browser";
            if (backend is OpenWebViewBackend) return "OpenWebView";
            return "";
        }

        internal static void ApplyBackend(Label label, IBrowserBackend backend)
        {
            if (label == null) return;
            label.text = BackendName(backend);
        }
    }
}
