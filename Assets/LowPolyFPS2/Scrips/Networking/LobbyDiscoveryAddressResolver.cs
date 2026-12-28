using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace LowPolyFPS2.Networking
{
    public static class LobbyDiscoveryAddressResolver
    {
        public readonly struct LanRoute
        {
            public readonly IPAddress Address;
            public readonly IPAddress Broadcast;
            readonly IPAddress mask;

            public LanRoute(IPAddress address, IPAddress subnetMask)
            {
                Address = address;
                mask = subnetMask;
                Broadcast = IPAddress.Broadcast;
                if (mask == null) return;
                byte[] bytes = address.GetAddressBytes();
                byte[] bits = mask.GetAddressBytes();
                for (int i = 0; i < 4; i++)
                    bytes[i] |= (byte)~bits[i];
                Broadcast = new IPAddress(bytes);
            }

            public bool Contains(IPAddress source)
            {
                if (source.AddressFamily != AddressFamily.InterNetwork) return false;
                if (mask == null) return true;
                byte[] local = Address.GetAddressBytes();
                byte[] other = source.GetAddressBytes();
                byte[] bits = mask.GetAddressBytes();
                for (int i = 0; i < 4; i++)
                    if ((local[i] & bits[i]) != (other[i] & bits[i])) return false;
                return true;
            }
        }

        static readonly string[] VirtualMarkers = {
            "virtual", "vethernet", "vmware", "vbox", "hyper-v", "vpn", "wintun",
            "wireguard", "tailscale", "zerotier", "mihomo", "clash", "tap-windows"
        };

        public static bool IsLanAdapter(NetworkInterfaceType type, string name, IPAddress address)
        {
            if (type != NetworkInterfaceType.Wireless80211 && type != NetworkInterfaceType.Ethernet &&
                type != NetworkInterfaceType.GigabitEthernet && type != NetworkInterfaceType.Unknown)
                return false;

            string label = (name ?? "").ToLowerInvariant();
            if (label.StartsWith("tun") || label.StartsWith("tap") || label.StartsWith("utun") ||
                Array.Exists(VirtualMarkers, marker => label.Contains(marker))) return false;
            return IsUnicast(address) && !IPAddress.IsLoopback(address);
        }

        static bool IsUnicast(IPAddress address)
        {
            if (address == null || address.AddressFamily != AddressFamily.InterNetwork) return false;
            var bytes = address.GetAddressBytes();
            return bytes[0] > 0 && bytes[0] < 224 &&
                !(bytes[0] == 169 && bytes[1] == 254) &&
                !(bytes[0] == 198 && (bytes[1] == 18 || bytes[1] == 19));
        }

        public static List<LanRoute> GetLanRoutes()
        {
            var routes = new List<LanRoute>();
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up &&
                    adapter.OperationalStatus != OperationalStatus.Unknown) continue;
                try
                {
                    foreach (var ip in adapter.GetIPProperties().UnicastAddresses)
                    {
                        if (!IsLanAdapter(adapter.NetworkInterfaceType,
                            adapter.Name + " " + adapter.Description, ip.Address)) continue;
                        IPAddress mask = null;
                        try { mask = ip.IPv4Mask; }
                        catch (NotImplementedException) { }
                        catch (NotSupportedException) { }
                        if (IPAddress.Broadcast.Equals(mask)) continue;
                        routes.Add(new LanRoute(ip.Address, mask));
                    }
                }
                catch (NetworkInformationException) { /* Interface went away during enumeration. */ }
            }
            return routes;
        }

        public static string ResolveLan(string advertisedAddress, IPEndPoint remote, List<LanRoute> routes)
        {
            if (!IPAddress.TryParse(Resolve(advertisedAddress, remote), out var source)) return "";
            if (IPAddress.IsLoopback(source)) return "127.0.0.1";
            if (routes.Exists(route => route.Address.Equals(source))) return "127.0.0.1";
            return routes.Exists(route => route.Contains(source)) ? source.ToString() : "";
        }

        public static string Resolve(string advertisedAddress, IPEndPoint remote)
        {
            IPAddress sourceAddress = remote != null ? remote.Address : null;
            if (sourceAddress != null &&
                !IPAddress.Any.Equals(sourceAddress) &&
                !IPAddress.IPv6Any.Equals(sourceAddress))
            {
                return IsUnicast(sourceAddress) ? sourceAddress.ToString() : "";
            }

            return IPAddress.TryParse(advertisedAddress?.Trim(), out var address) && IsUnicast(address)
                ? address.ToString() : "";
        }
    }
}
