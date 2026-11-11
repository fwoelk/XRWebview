using NUnit.Framework;

namespace XRChromeWebview.Tests
{
    public class StatusBarTextTests
    {
        [TestCase(ConnectionState.Connecting, false, "Connecting…")]
        [TestCase(ConnectionState.Connecting, true, "Connecting…")]
        [TestCase(ConnectionState.Connected, false, "Connected")]
        [TestCase(ConnectionState.Connected, true, "Connected · Loading…")]
        [TestCase(ConnectionState.Lost, false, "Connection lost, retrying…")]
        [TestCase(ConnectionState.Lost, true, "Connection lost, retrying…")]
        public void Format_ShowsConnectionAndLoading(ConnectionState state, bool loading, string expected)
        {
            Assert.AreEqual(expected, StatusBarText.Format(state, loading));
        }

        [TestCase(0f, 0f)]
        [TestCase(1.25f, 1f)]
        [TestCase(2.5f, 0f)]
        public void SweepPosition_GoesBackAndForthBetweenZeroAndOne(float seconds, float expected)
        {
            Assert.AreEqual(expected, StatusBarText.SweepPosition(seconds), 1e-4f);
        }
    }
}
