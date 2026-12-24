namespace Bookennis.Global;

/// <summary>Checks an IBAN (ISO 13616: country, check digits, mod 97), in the forms and on the server.</summary>
public static class IbanCheck
{
    /// <summary>Without spaces and dashes, in upper case.</summary>
    public static string Compact(string iban) => new string(iban.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();

    /// <summary>Whether an IBAN as from <see cref="Compact"/> is valid.</summary>
    public static bool IsValid(string compact)
    {
        if (compact.Length is < 15 or > 34 || !char.IsAsciiLetterUpper(compact[0]) || !char.IsAsciiLetterUpper(compact[1])
            || !char.IsAsciiDigit(compact[2]) || !char.IsAsciiDigit(compact[3]) || !compact.All(c => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c)))
            return false;

        // The country and the check digits go to the end, letters count as 10 to 35
        var remainder = 0;
        foreach (var c in compact[4..] + compact[..4])
            remainder = (char.IsAsciiDigit(c) ? remainder * 10 + (c - '0') : remainder * 100 + (c - 'A' + 10)) % 97;
        return remainder == 1;
    }
}
