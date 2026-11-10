using System.Collections.Generic;
using System.Globalization;

namespace XRChromeWebview
{
    /// <summary>Pure aggregation of Frame timings for the Overlay: frames per second over the last second, rolling decode average, last click-to-frame latency.</summary>
    public sealed class OverlayStats
    {
        readonly int decodeWindow;
        readonly Queue<double> decodes = new Queue<double>();
        readonly Queue<double> frameTimes = new Queue<double>();
        double decodeSum;

        public OverlayStats(int decodeWindow = 30) { this.decodeWindow = decodeWindow; }

        public double LastLatencyMs { get; private set; } = double.NaN;

        public double DecodeMsAverage => decodes.Count == 0 ? double.NaN : decodeSum / decodes.Count;

        public void AddFrame(double atSeconds, double decodeMs)
        {
            frameTimes.Enqueue(atSeconds);
            decodes.Enqueue(decodeMs);
            decodeSum += decodeMs;
            if (decodes.Count > decodeWindow) decodeSum -= decodes.Dequeue();
        }

        public void AddLatency(double ms) => LastLatencyMs = ms;

        public double Fps(double nowSeconds)
        {
            while (frameTimes.Count > 0 && frameTimes.Peek() <= nowSeconds - 1.0) frameTimes.Dequeue();
            return frameTimes.Count;
        }

        public string Format(double nowSeconds)
        {
            var c = CultureInfo.InvariantCulture;
            string decode = double.IsNaN(DecodeMsAverage) ? "-" : DecodeMsAverage.ToString("F1", c);
            string latency = double.IsNaN(LastLatencyMs) ? "-" : LastLatencyMs.ToString("F0", c);
            return $"decode {decode} ms | {Fps(nowSeconds).ToString("F0", c)} fps | click-to-frame {latency} ms";
        }
    }
}
