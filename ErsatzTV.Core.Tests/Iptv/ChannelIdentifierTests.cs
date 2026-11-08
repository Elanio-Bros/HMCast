using ErsatzTV.Core.Iptv;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Iptv;

[TestFixture]
public class ChannelIdentifierTests
{
    [TestCase("1.23", "1.23.etv")]
    [TestCase("12.3", "12.3.etv")]
    [TestCase("123", "123.etv")]
    [TestCase("1.24", "1.24.etv")]
    [TestCase("12.4", "12.4.etv")]
    [TestCase("124", "124.etv")]
    public void TestLegacy(string channelNumber, string expected)
    {
        string actual = ChannelIdentifier.LegacyFromNumber(channelNumber);
        actual.ShouldBe(expected);
    }

    [TestCase("1.23", "C1.23.150.hmcast.tv")]
    [TestCase("12.3", "C12.3.198.hmcast.tv")]
    [TestCase("123", "C123.246.hmcast.tv")]
    [TestCase("1.24", "C1.24.151.hmcast.tv")]
    [TestCase("12.4", "C12.4.199.hmcast.tv")]
    [TestCase("124", "C124.247.hmcast.tv")]
    public void TestNew(string channelNumber, string expected)
    {
        string actual = ChannelIdentifier.FromNumber(channelNumber);
        actual.ShouldBe(expected);
    }
}
