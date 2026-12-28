using System.Net;
using NUnit.Framework;

namespace LowPolyFPS2.Networking.Tests
{
    public class LobbyDiscoveryAddressResolverTests
    {
        [Test]
        public void Resolve_PrefersPacketSourceOverAdvertisedAdapter()
        {
            var remote = new IPEndPoint(IPAddress.Parse("192.168.1.42"), 47777);

            string result = LobbyDiscoveryAddressResolver.Resolve("10.0.0.8", remote);

            Assert.AreEqual("192.168.1.42", result);
        }

        [Test]
        public void Resolve_KeepsLoopbackForSameMachineTesting()
        {
            var remote = new IPEndPoint(IPAddress.Loopback, 47777);

            string result = LobbyDiscoveryAddressResolver.Resolve("192.168.1.42", remote);

            Assert.AreEqual("127.0.0.1", result);
        }

        [Test]
        public void Resolve_FallsBackWhenPacketSourceIsUnavailable()
        {
            var remote = new IPEndPoint(IPAddress.Any, 0);

            string result = LobbyDiscoveryAddressResolver.Resolve(" 192.168.1.42 ", remote);

            Assert.AreEqual("192.168.1.42", result);
        }
    }
}
