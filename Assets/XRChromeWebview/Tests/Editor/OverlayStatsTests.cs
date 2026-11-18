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
            var s = new OverlayStats();
            s.AddFrame(0.0, 1000.0);
            for (int i = 0; i < OverlayStats.DecodeWindow; i++) s.AddFrame(0.1 * (i + 1), i % 2 == 0 ? 2.0 : 4.0);

            Assert.AreEqual(3.0, s.DecodeMsAverage, 1e-9);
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
            Assert.AreEqual("decode - ms | 0 fps | click-to-frame - ms | move-to-frame p95 - ms | ack - ms", s.Format(0.0));
            s.AddFrame(0.0, 4.26);
            s.AddFrame(0.5, 4.26);
            s.AddLatency(123.4);
            s.AddMoveLatency(80.0);
            s.AddAck(6.4);
            Assert.AreEqual("decode 4.3 ms | 2 fps | click-to-frame 123 ms | move-to-frame p95 80 ms | ack 6 ms", s.Format(0.6));
        }

        [Test]
        public void MoveLatencyP95_IsTheNearestRankOverTheWindow()
        {
            var s = new OverlayStats();
            Assert.IsTrue(double.IsNaN(s.MoveLatencyP95Ms));
            for (int i = 100; i >= 1; i--) s.AddMoveLatency(i); // unordered input: 100 .. 1

            Assert.AreEqual(95.0, s.MoveLatencyP95Ms);
        }

        [Test]
        public void MoveLatencyP95_ForgetsSamplesOlderThanTheWindow()
        {
            var s = new OverlayStats();
            for (int i = 0; i < OverlayStats.MoveWindow; i++) s.AddMoveLatency(1000.0);
            for (int i = 0; i < OverlayStats.MoveWindow; i++) s.AddMoveLatency(10.0);

            Assert.AreEqual(10.0, s.MoveLatencyP95Ms);
        }

        [Test]
        public void AckMs_IsRollingAverageOfLastN()
        {
            var s = new OverlayStats();
            Assert.IsTrue(double.IsNaN(s.AckMsAverage));
            s.AddAck(1000.0);
            for (int i = 0; i < OverlayStats.DecodeWindow; i++) s.AddAck(i % 2 == 0 ? 2.0 : 4.0);

            Assert.AreEqual(3.0, s.AckMsAverage, 1e-9);
        }
    }
}
