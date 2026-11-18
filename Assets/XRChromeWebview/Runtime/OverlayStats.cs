using System.Collections.Generic;
using System.Linq;
using System.Globalization;

namespace XRChromeWebview
{
    /// <summary>Pure aggregation of Frame timings for the Overlay: frames per second over the last second, rolling decode average, last click-to-frame latency, p95 touch-move-to-frame latency and rolling Frame acknowledgement time.</summary>
    public sealed class OverlayStats
    {
        public const int DecodeWindow = 30;
        public const int MoveWindow = 300;

        readonly Queue<double> decodes = new Queue<double>();
        readonly Queue<double> frameTimes = new Queue<double>();
        readonly Queue<double> moves = new Queue<double>();
        readonly Queue<double> acks = new Queue<double>();
        double decodeSum, ackSum;

        public double LastLatencyMs { get; private set; } = double.NaN;

        public double DecodeMsAverage => decodes.Count == 0 ? double.NaN : decodeSum / decodes.Count;

        public double AckMsAverage => acks.Count == 0 ? double.NaN : ackSum / acks.Count;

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
            decodes.Enqueue(decodeMs);
            decodeSum += decodeMs;
            if (decodes.Count > DecodeWindow) decodeSum -= decodes.Dequeue();
        }

        public void AddLatency(double ms) => LastLatencyMs = ms;

        public void AddMoveLatency(double ms)
        {
            moves.Enqueue(ms);
            if (moves.Count > MoveWindow) moves.Dequeue();
        }

        public void AddAck(double ms)
        {
            acks.Enqueue(ms);
            ackSum += ms;
            if (acks.Count > DecodeWindow) ackSum -= acks.Dequeue();
        }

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
            string moveP95 = double.IsNaN(MoveLatencyP95Ms) ? "-" : MoveLatencyP95Ms.ToString("F0", c);
            string ack = double.IsNaN(AckMsAverage) ? "-" : AckMsAverage.ToString("F0", c);
            return $"decode {decode} ms | {Fps(nowSeconds).ToString("F0", c)} fps | click-to-frame {latency} ms | move-to-frame p95 {moveP95} ms | ack {ack} ms";
        }
    }
}
