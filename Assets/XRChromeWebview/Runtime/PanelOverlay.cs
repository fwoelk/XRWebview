#if UNITY_EDITOR || DEBUG
using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>
    /// Development-only Overlay: draws decode time, frame rate and click-to-frame latency on the top edge of the Panel and logs the same
    /// line once per second (logcat on Android). Compiled out of release builds; <see cref="BrowserPanel"/> creates it under the same define.
    /// </summary>
    public sealed class PanelOverlay : MonoBehaviour
    {
        const double LogIntervalSeconds = 1.0;

        readonly OverlayStats stats = new OverlayStats();
        TextMesh text;
        double nextLogAt;

        static double Now => Time.realtimeSinceStartupAsDouble;

        public static PanelOverlay Attach(BrowserPanel panel, CdpBackend backend)
        {
            var go = new GameObject("PanelOverlay");
            go.transform.SetParent(panel.transform, false);
            var overlay = go.AddComponent<PanelOverlay>();
            overlay.Init(panel.transform, backend);
            return overlay;
        }

        void Init(Transform panel, CdpBackend backend)
        {
            // Panel is scaled (aspect, 1, 1); undo it so the text is not stretched.
            transform.localScale = new Vector3(1f / panel.localScale.x, 1f / panel.localScale.y, 1f);
            transform.localPosition = new Vector3(0f, 0.5f, -0.01f);
            text = gameObject.AddComponent<TextMesh>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            GetComponent<MeshRenderer>().sharedMaterial = text.font.material;
            text.anchor = TextAnchor.UpperCenter;
            text.alignment = TextAlignment.Center;
            text.color = new Color(0.4f, 1f, 0.4f);
            text.fontSize = 64;
            text.characterSize = 0.006f;
            backend.FrameDecoded += t => stats.AddFrame(t.DecodedAtSeconds, t.DecodeMs);
            backend.PointerToFrameLatency += stats.AddLatency;
        }

        void Update()
        {
            double now = Now;
            // Backend timestamps are Stopwatch seconds; Fps only needs them relative to "now" on the same clock.
            string line = stats.Format(System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
            text.text = line;
            if (now >= nextLogAt)
            {
                nextLogAt = now + LogIntervalSeconds;
                Debug.Log("XRChromeWebview overlay: " + line);
            }
        }
    }
}
#endif
