using System.Net;
using System.Net.NetworkInformation;
using System.Collections.Generic;
using NUnit.Framework;

namespace LowPolyFPS2.Networking.Tests
{
    public class LobbyDiscoveryAddressResolverTests
    {
        [TestCase("Mihomo", "198.18.0.1", false)]
        [TestCase("tun0", "10.1.0.1", false)]
        [TestCase("Company VPN", "10.1.0.1", false)]
        [TestCase("vEthernet", "172.16.0.1", false)]
        [TestCase("WLAN", "169.254.1.1", false)]
        [TestCase("WLAN", "10.208.119.127", true)]
        public void FilterAdapter(string label, string ip, bool accepted)
        {
            Assert.AreEqual(accepted, LobbyDiscoveryAddressResolver.IsLanAdapter(
                NetworkInterfaceType.Ethernet, label, IPAddress.Parse(ip)));
        }

        [Test]
        public void DirectedBroadcastAndSourceUseTheRealSubnet()
        {
            var route = new LobbyDiscoveryAddressResolver.LanRoute(
                IPAddress.Parse("10.208.119.127"), IPAddress.Parse("255.255.192.0"));
            Assert.AreEqual("10.208.127.255", route.Broadcast.ToString());
            var routes = new List<LobbyDiscoveryAddressResolver.LanRoute> { route };
            string From(string ip) => LobbyDiscoveryAddressResolver.ResolveLan("198.18.0.1",
                new IPEndPoint(IPAddress.Parse(ip), 47777), routes);
            Assert.AreEqual("", From("198.18.0.1"));
            Assert.AreEqual("", From("10.208.128.1"));
            Assert.AreEqual("10.208.64.1", From("10.208.64.1"));
            Assert.AreEqual("127.0.0.1", From("10.208.119.127"));
            Assert.AreEqual("127.0.0.1", From("127.0.0.1"));
        }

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
