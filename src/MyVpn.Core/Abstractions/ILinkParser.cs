using MyVpn.Core.Models;

namespace MyVpn.Core.Abstractions;

public interface ILinkParser
{
    ProxyProfile Parse(string rawLink);
}
