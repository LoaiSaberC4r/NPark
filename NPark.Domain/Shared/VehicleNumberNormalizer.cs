using System.Text;

namespace NPark.Domain.Shared;

public static class VehicleNumberNormalizer
{
    // Shared with SQL Server's character mapping. Keep this in sync with char.IsWhiteSpace.
    public const string WhitespaceCharacters =
        "\t\n\v\f\r \u0085\u00A0\u1680\u2000\u2001\u2002\u2003\u2004\u2005" +
        "\u2006\u2007\u2008\u2009\u200A\u2028\u2029\u202F\u205F\u3000";

    public static string NormalizeForDisplay(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var result = new StringBuilder(value.Length);
        var previousWasDigit = false;
        foreach (var character in value.EnumerateRunes())
        {
            var isDigit = Rune.IsDigit(character);
            if (!isDigit && !Rune.IsLetter(character))
                continue;

            if (result.Length > 0 && !(previousWasDigit && isDigit))
                result.Append(' ');

            result.Append(character.ToString());
            previousWasDigit = isDigit;
        }

        return result.ToString();
    }

    public static string NormalizeForComparison(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var result = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (!char.IsWhiteSpace(character))
                result.Append(character is >= 'a' and <= 'z' ? char.ToUpperInvariant(character) : character);
        }

        return result.ToString();
    }
}
