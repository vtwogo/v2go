using V2Go.Core;
using Xunit;

namespace V2Go.Core.Tests;

public class CountryTests
{
    [Theory]
    [InlineData("Germany 1", "de")]
    [InlineData("🇯🇵 Tokyo", "jp")]
    [InlineData("🇫🇷 DE backup", "fr")]
    [InlineData("فنلاند ۲", "fi")]
    [InlineData("DE-1", "de")]
    [InlineData("vip_US_02", "us")]
    [InlineData("Germany via Turkey", "de")]
    [InlineData("hong kong #3", "hk")]
    [InlineData("Sukkur", null)]      // contains "uk", but not as a word
    [InlineData("no name", null)]     // lower-case words are not codes
    [InlineData("سریع", null)]
    [InlineData("", null)]
    public void Finds_the_country(string name, string? code) => Assert.Equal(code, Country.FromName(name));

    [Theory]
    [InlineData("🇩🇪 Berlin", "Berlin")]
    [InlineData("🇩🇪", "🇩🇪")]
    [InlineData("🚀 Fast", "🚀 Fast")]
    public void Removes_only_flags(string name, string shown) => Assert.Equal(shown, Country.WithoutFlag(name));

    [Fact]
    public void Every_known_country_has_a_place_on_the_globe() => Assert.DoesNotContain(Country.Codes, c => Country.Place(c) is null);
}
