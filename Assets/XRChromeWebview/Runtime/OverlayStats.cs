using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XRChromeWebview
{
    /// <summary>Pure aggregation of Frame timings for the Overlay: frames per second over the last second, rolling decode average, last click-to-frame latency, p95 touch-move-to-frame latency and rolling Frame acknowledgement time.</summary>
    public sealed class OverlayStats
    {
        public const int DecodeWindow = 30;
        public const int MoveWindow = 300;

        // Average of the last DecodeWindow values.
        sealed class RollingMean
        {
            readonly Queue<double> values = new Queue<double>();
            double sum;

            public double Mean => values.Count == 0 ? double.NaN : sum / values.Count;

            public void Add(double value)
            {
                values.Enqueue(value);
                sum += value;
                if (values.Count > DecodeWindow) sum -= values.Dequeue();
            }
        }

        readonly RollingMean decodes = new RollingMean();
        readonly RollingMean acks = new RollingMean();
        readonly Queue<double> frameTimes = new Queue<double>();
        readonly Queue<double> moves = new Queue<double>();

        public double LastLatencyMs { get; private set; } = double.NaN;

        public double DecodeMsAverage => decodes.Mean;

        public double AckMsAverage => acks.Mean;

        /// <summary>95th percentile (nearest rank) of the last <see cref="MoveWindow"/> touch-move-to-frame latencies.</summary>
        public double MoveLatencyP95Ms
        {
            get
            {
                if (moves.Count == 0) return double.NaN;
                var sorted = moves.OrderBy(x => x).ToArray();
                return sorted[(int)System.Math.Ceiling(0.95 * sorted.Length) - 1];
            }
        }

        public void AddFrame(double atSeconds, double decodeMs)
        {
            frameTimes.Enqueue(atSeconds);
            decodes.Add(decodeMs);
        }

        public void AddLatency(double ms) => LastLatencyMs = ms;

        public void AddMoveLatency(double ms)
        {
            moves.Enqueue(ms);
            if (moves.Count > MoveWindow) moves.Dequeue();
        }

        public void AddAck(double ms) => acks.Add(ms);

        public double Fps(double nowSeconds)
        {
            while (frameTimes.Count > 0 && frameTimes.Peek() <= nowSeconds - 1.0) frameTimes.Dequeue();
            return frameTimes.Count;
        }

        public string Format(double nowSeconds)
        {
            return $"decode {Ms(DecodeMsAverage, "F1")} ms | {Fps(nowSeconds).ToString("F0", CultureInfo.InvariantCulture)} fps | click-to-frame {Ms(LastLatencyMs, "F0")} ms | " +
                   $"move-to-frame p95 {Ms(MoveLatencyP95Ms, "F0")} ms | ack {Ms(AckMsAverage, "F0")} ms";
        }

        static string Ms(double value, string format) => double.IsNaN(value) ? "-" : value.ToString(format, CultureInfo.InvariantCulture);
    }
}
