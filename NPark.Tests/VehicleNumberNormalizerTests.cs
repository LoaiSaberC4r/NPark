using NPark.Domain.Shared;
using Xunit;

namespace NPark.Tests;

public sealed class VehicleNumberNormalizerTests
{
    [Theory]
    [InlineData("أبج 123", "أ ب ج 123")]
    [InlineData("أبج123", "أ ب ج 123")]
    [InlineData("ABC123", "A B C 123")]
    [InlineData("abc123", "a b c 123")]
    [InlineData("أبج١٢٣", "أ ب ج ١٢٣")]
    [InlineData("123ABC", "123 A B C")]
    [InlineData("A B C 123", "A B C 123")]
    [InlineData("AB  C   123", "A B C 123")]
    [InlineData("\tAb\u00A0ج\u2003123\r\n", "A b ج 123")]
    [InlineData("1A23ب٤٥", "1 A 23 ب ٤٥")]
    [InlineData(" A-ب!١٢ #🚗 ", "A ب ١٢")]
    [InlineData("🚗-⁴", "")]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData(" \t\u3000", "")]
    public void FormatsDisplayAndIsIdempotent(string? input, string expected)
    {
        var display = VehicleNumberNormalizer.NormalizeForDisplay(input);
        Assert.Equal(expected, display);
        Assert.Equal(display, VehicleNumberNormalizer.NormalizeForDisplay(display));
    }

    [Theory]
    [InlineData(" abc 123 ", "ABC123")]
    [InlineData("أ ب\tج ١٢٣", "أبج١٢٣")]
    [InlineData("أ ب ج 123", "أبج123")]
    [InlineData(" 1aB٣ ", "1AB٣")]
    [InlineData("a-ب\u200B#١٢", "A-ب\u200B#١٢")]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData(" \t\u3000", "")]
    public void NormalizesComparisonAndIsIdempotent(string? input, string expected)
    {
        var key = VehicleNumberNormalizer.NormalizeForComparison(input);
        Assert.Equal(expected, key);
        Assert.Equal(key, VehicleNumberNormalizer.NormalizeForComparison(key));
    }

    [Theory]
    [InlineData("ABC123", "ABC١٢٣")]
    [InlineData("أبج123", "ابج123")]
    [InlineData("أبج123", "ABC123")]
    [InlineData("ABC123", "123ABC")]
    [InlineData("ABC123", "AB-C123")]
    [InlineData("ABC123", "ＡBC123")]
    [InlineData("ABC123", "AB\0C123")]
    public void KeepsDistinctIdentities(string first, string second) =>
        Assert.NotEqual(VehicleNumberNormalizer.NormalizeForComparison(first),
            VehicleNumberNormalizer.NormalizeForComparison(second));

    [Fact]
    public void SqlWhitespaceMapCoversAllDotNetWhitespace()
    {
        var whitespace = Enumerable.Range(0, char.MaxValue + 1).Select(value => (char)value).Where(char.IsWhiteSpace);
        Assert.Equal(VehicleNumberNormalizer.WhitespaceCharacters, new string(whitespace.ToArray()));
    }
}
