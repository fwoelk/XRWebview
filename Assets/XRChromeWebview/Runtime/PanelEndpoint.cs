using System;

namespace XRChromeWebview
{
    /// <summary>Decides which Remote Browser endpoint a Panel connects to.</summary>
    public static class PanelEndpoint
    {
        /// <summary>The Editor Chrome endpoint wins when requested and available (it launches Chrome); otherwise the serialized endpoint; null if neither is set.</summary>
        public static string Resolve(string serialized, Func<string> editorProvider, bool useEditorChrome)
        {
            if (editorProvider != null && (useEditorChrome || string.IsNullOrEmpty(serialized))) return editorProvider();
            return string.IsNullOrEmpty(serialized) ? null : serialized;
        }
    }
}
