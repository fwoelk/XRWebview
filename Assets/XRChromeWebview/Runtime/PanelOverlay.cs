using UnityEngine;
using UnityEngine.UIElements;

namespace XRChromeWebview
{
    /// <summary>
    /// Development-only Overlay in the Panel's UXML: shows decode time, frame rate and click-to-frame latency over the top edge of the page view
    /// and logs the same line once per second (logcat on Android). <see cref="PanelChrome"/> removes the element from release builds.
    /// </summary>
    public sealed class PanelOverlay
    {
        const double LogIntervalSeconds = 1.0;

        readonly OverlayStats stats;
        readonly Label label;
        double nextLogAt;

        public PanelOverlay(VisualElement root, OverlayStats stats)
        {
            this.stats = stats;
            label = root.Q<Label>("overlay");
        }

        public void Update(double nowSeconds)
        {
            string line = stats.Format(nowSeconds);
            label.text = line;
            if (nowSeconds >= nextLogAt)
            {
                nextLogAt = nowSeconds + LogIntervalSeconds;
                Debug.Log("XRChromeWebview overlay: " + line);
            }
        }
    }
}
