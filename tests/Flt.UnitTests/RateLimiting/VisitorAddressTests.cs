using System.Net;
using Flt.Application.RateLimiting;

namespace Flt.UnitTests.RateLimiting;

/// <summary>LIM-03: un visitante no puede hacerse pasar por otro.</summary>
public class VisitorAddressTests
{
    private static readonly IReadOnlyList<IPNetwork> Tunnel = [IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("172.18.0.5/32")];

    private static IPAddress Ip(string text) => IPAddress.Parse(text);

    [Fact]
    public void A_connection_from_the_tunnel_gets_the_address_it_declares()
        => Assert.Equal("203.0.113.7", VisitorAddress.Resolve(Ip("10.1.2.3"), "203.0.113.7", Tunnel));

    [Fact]
    public void A_single_address_in_the_list_is_a_trusted_tunnel_too()
        => Assert.Equal("203.0.113.7", VisitorAddress.Resolve(Ip("172.18.0.5"), "203.0.113.7", Tunnel));

    [Fact]
    public void A_connection_from_anywhere_else_cannot_declare_an_address()
        => Assert.Equal("198.51.100.9", VisitorAddress.Resolve(Ip("198.51.100.9"), "203.0.113.7", Tunnel));

    [Fact]
    public void With_no_trusted_addresses_the_declared_one_is_never_used()
        => Assert.Equal("10.1.2.3", VisitorAddress.Resolve(Ip("10.1.2.3"), "203.0.113.7", []));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no-es-una-direccion")]
    [InlineData("203.0.113.7, 198.51.100.1")]
    [InlineData("999.1.1.1")]
    public void A_missing_or_invalid_declared_value_falls_back_to_the_connection(string? declared)
        => Assert.Equal("10.1.2.3", VisitorAddress.Resolve(Ip("10.1.2.3"), declared, Tunnel));

    [Fact]
    public void An_address_with_spaces_around_it_is_read()
        => Assert.Equal("203.0.113.7", VisitorAddress.Resolve(Ip("10.1.2.3"), "  203.0.113.7 ", Tunnel));

    [Fact]
    public void An_ipv4_address_mapped_in_ipv6_counts_as_the_ipv4_one()
    {
        Assert.Equal("203.0.113.7", VisitorAddress.Resolve(Ip("::ffff:10.1.2.3"), "::ffff:203.0.113.7", Tunnel));
        Assert.Equal("198.51.100.9", VisitorAddress.Resolve(Ip("::ffff:198.51.100.9"), null, Tunnel));
    }

    [Fact]
    public void Ipv6_addresses_work_too()
    {
        var tunnel = new[] { IPNetwork.Parse("fd00::/8") };

        Assert.Equal("2001:db8::7", VisitorAddress.Resolve(Ip("fd00::1"), "2001:db8::7", tunnel));
        Assert.Equal("2001:db8::9", VisitorAddress.Resolve(Ip("2001:db8::9"), "2001:db8::7", tunnel));
    }

    [Fact]
    public void Without_any_connection_address_the_visitor_is_unknown()
    {
        Assert.Equal(VisitorAddress.Unknown, VisitorAddress.Resolve(null, "203.0.113.7", Tunnel));
        Assert.Equal(VisitorAddress.Unknown, VisitorAddress.Resolve(null, null, []));
    }

    [Theory]
    [InlineData("10.0.0.0/8", "10.0.0.0/8")]
    [InlineData("10.0.0.1", "10.0.0.1/32")]
    [InlineData(" 172.16.0.0/12 ", "172.16.0.0/12")]
    [InlineData("fd00::/8", "fd00::/8")]
    [InlineData("::1", "::1/128")]
    public void Networks_and_single_addresses_are_read(string text, string expected)
        => Assert.Equal(expected, VisitorAddress.ParseNetwork(text)!.Value.ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hola")]
    [InlineData("10.0.0.0/99")]
    [InlineData("10.0.0.0/")]
    [InlineData("300.0.0.1")]
    public void Anything_else_is_not_a_network(string? text)
        => Assert.Null(VisitorAddress.ParseNetwork(text));
}
