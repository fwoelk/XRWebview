using UnityEditor;

namespace XRChromeWebview.Editor
{
    /// <summary>Lets a <see cref="BrowserPanel"/> without a configured endpoint launch its own headless Chrome in the Editor.</summary>
    [InitializeOnLoad]
    static class EditorChromeEndpoint
    {
        static ChromeLauncher launcher;

        static EditorChromeEndpoint()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s == PlayModeStateChange.EnteredPlayMode) BrowserPanel.ShuttingDown = false;
                else if (s == PlayModeStateChange.ExitingPlayMode) BrowserPanel.ShuttingDown = true;
            };
            BrowserPanel.EndpointProvider = () =>
            {
                if (launcher == null || !launcher.IsRunning) launcher = ChromeLauncher.Launch();
                return launcher.Endpoint;
            };
        }
    }
}
