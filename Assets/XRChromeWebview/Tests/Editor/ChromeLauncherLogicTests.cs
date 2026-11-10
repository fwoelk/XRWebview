using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using XRChromeWebview.Editor;

namespace XRChromeWebview.Tests
{
    public class ChromeLauncherLogicTests
    {
        [Test]
        public void FindFreePort_ReturnsPortThatCanBeBoundOnLoopback()
        {
            int port = ChromeLauncherLogic.FindFreePort();
            Assert.That(port, Is.InRange(1024, 65535));
            var l = new TcpListener(IPAddress.Loopback, port);
            l.Start();
            l.Stop();
        }

        [Test]
        public void PidFile_RoundTrips()
        {
            string profile = ChromeLauncherLogic.NewProfileDir("/tmp");
            string content = ChromeLauncherLogic.FormatPidFile(1234, profile);
            Assert.That(ChromeLauncherLogic.TryParsePidFile(content, out int pid, out string parsed), Is.True);
            Assert.That(pid, Is.EqualTo(1234));
            Assert.That(parsed, Is.EqualTo(profile));
        }

        [TestCase("")]
        [TestCase("garbage")]
        [TestCase("abc\n/tmp/xrchromewebview-profile-0123456789abcdef0123456789abcdef")]
        [TestCase("12\n/Users/felix/Library")]                                   // not our naming
        [TestCase("12\n/tmp/xrchromewebview-profile-../../etc")]                  // traversal / bad leaf
        [TestCase("12\n/tmp/xrchromewebview-profile-0123")]                       // bad guid length
        public void TryParsePidFile_RejectsAnythingNotOurProfileNaming(string content)
        {
            Assert.That(ChromeLauncherLogic.TryParsePidFile(content, out _, out _), Is.False);
        }

        [Test]
        public void ProfileMarker_IsLeafNameOnly()
        {
            string profile = ChromeLauncherLogic.NewProfileDir("/tmp");
            string marker = ChromeLauncherLogic.ProfileMarker(profile);
            Assert.That(marker, Does.StartWith("xrchromewebview-profile-"));
            Assert.That(marker, Does.Not.Contain("/"));
            Assert.That(profile, Does.EndWith(marker));
        }
    }
}
