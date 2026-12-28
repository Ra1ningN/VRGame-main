using System.Net;

namespace LowPolyFPS2.Networking
{
    public static class LobbyDiscoveryAddressResolver
    {
        public static string Resolve(string advertisedAddress, IPEndPoint remote)
        {
            IPAddress sourceAddress = remote != null ? remote.Address : null;
            if (sourceAddress != null &&
                !IPAddress.Any.Equals(sourceAddress) &&
                !IPAddress.IPv6Any.Equals(sourceAddress))
            {
                return sourceAddress.ToString();
            }

            return string.IsNullOrWhiteSpace(advertisedAddress)
                ? ""
                : advertisedAddress.Trim();
        }
    }
}
