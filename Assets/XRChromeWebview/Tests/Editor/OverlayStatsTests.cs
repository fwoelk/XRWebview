using NUnit.Framework;

namespace XRChromeWebview.Tests
{
    public class OverlayStatsTests
    {
        [Test]
        public void Fps_CountsFramesInTheLastSecond()
        {
            var s = new OverlayStats();
            for (int i = 0; i < 10; i++) s.AddFrame(i * 0.1, 5.0); // 0.0 .. 0.9

            Assert.AreEqual(10.0, s.Fps(0.95), 0.01);
            Assert.AreEqual(5.0, s.Fps(1.45), 0.01); // frames at 0.5..0.9 remain within (0.45, 1.45]
            Assert.AreEqual(0.0, s.Fps(5.0), 0.01);
        }

        [Test]
        public void DecodeMs_IsRollingAverageOfLastN()
        {
            var s = new OverlayStats(decodeWindow: 3);
            s.AddFrame(0.0, 100.0);
            s.AddFrame(0.1, 2.0);
            s.AddFrame(0.2, 4.0);
            s.AddFrame(0.3, 6.0);

            Assert.AreEqual(4.0, s.DecodeMsAverage, 1e-9);
        }

        [Test]
        public void NoSamples_YieldsNaN_AndLatencyKeepsLastValue()
        {
            var s = new OverlayStats();
            Assert.IsTrue(double.IsNaN(s.DecodeMsAverage));
            Assert.IsTrue(double.IsNaN(s.LastLatencyMs));
            s.AddLatency(120.0);
            s.AddLatency(80.0);
            Assert.AreEqual(80.0, s.LastLatencyMs);
        }

        [Test]
        public void Format_ShowsThreeNumbers_AndDashesWhenMissing()
        {
            var s = new OverlayStats();
            Assert.AreEqual("decode - ms | 0 fps | click-to-frame - ms", s.Format(0.0));
            s.AddFrame(0.0, 4.26);
            s.AddFrame(0.5, 4.26);
            s.AddLatency(123.4);
            Assert.AreEqual("decode 4.3 ms | 2 fps | click-to-frame 123 ms", s.Format(0.6));
        }
    }
}
