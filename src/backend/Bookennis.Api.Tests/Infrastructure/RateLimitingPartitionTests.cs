using System.Net;
using Bookennis.Api.Infrastructure.Configuration;
using FluentAssertions;
using Xunit;

namespace Bookennis.Api.Tests.Infrastructure;

public class RateLimitingPartitionTests
{
    [Fact]
    public void IPv6_AddressesOfOneNetwork_ShareTheLimit()
    {
        // A client with an IPv6 /64 can use a new address for every request: the limit must hold for the whole network
        var first = RateLimitingConfiguration.ClientPartition(IPAddress.Parse("2001:db8:1:2:aaaa:bbbb:cccc:1"));
        var second = RateLimitingConfiguration.ClientPartition(IPAddress.Parse("2001:db8:1:2:1234:5678:9abc:def0"));
        var otherNetwork = RateLimitingConfiguration.ClientPartition(IPAddress.Parse("2001:db8:1:3::1"));

        first.Should().Be(second);
        otherNetwork.Should().NotBe(first);
    }

    [Fact]
    public void IPv4_IsLimitedPerAddress_AlsoWhenMappedIntoIPv6()
    {
        RateLimitingConfiguration.ClientPartition(IPAddress.Parse("203.0.113.7")).Should().Be("203.0.113.7");
        RateLimitingConfiguration.ClientPartition(IPAddress.Parse("::ffff:203.0.113.7")).Should().Be("203.0.113.7");
        RateLimitingConfiguration.ClientPartition(IPAddress.Parse("203.0.113.8")).Should().NotBe("203.0.113.7");
        RateLimitingConfiguration.ClientPartition(null).Should().Be("unknown");
    }
}
