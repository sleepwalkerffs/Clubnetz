using System.Globalization;
using System.Text;

namespace Bookennis.Client.Pages.ClubShell.Members.Components;

/// <summary>What a column of an import file can hold.</summary>
public enum MemberImportField
{
    FirstName,
    LastName,
    Email,
    Birthday,
    Gender,
    Street,
    ZipCode,
    City,
    ParentEmail,
}

/// <summary>
/// Finds the columns of a member list other systems export, by the usual German and English headers. The admin checks and changes the
/// result in the wizard, so a guess that is wrong costs a click, not an import.
/// </summary>
public static class MemberImportColumns
{
    public static readonly MemberImportField[] Fields = Enum.GetValues<MemberImportField>();

    /// <summary>Without these columns no row can be imported.</summary>
    public static readonly MemberImportField[] Required = [MemberImportField.FirstName, MemberImportField.LastName, MemberImportField.Birthday];

    // Normalized: lower case, umlauts spelled out, only letters
    private static readonly (MemberImportField Field, string[] Names)[] Aliases =
    [
        (MemberImportField.ParentEmail, ["elternemail", "emaileltern", "mailEltern", "parentemail", "emailparent", "parentsemail", "emailerziehungsberechtigter", "erziehungsberechtigteremail", "guardianemail"]),
        (MemberImportField.FirstName, ["vorname", "vornamen", "rufname", "firstname", "givenname", "forename", "first"]),
        (MemberImportField.LastName, ["nachname", "familienname", "zuname", "lastname", "surname", "familyname", "last", "name"]),
        (MemberImportField.Email, ["email", "emailadresse", "mail", "mailadresse", "emailaddress", "eMail"]),
        (MemberImportField.Birthday, ["geburtsdatum", "geburtstag", "gebdatum", "gebdat", "geboren", "geboram", "birthday", "birthdate", "dateofbirth", "dob"]),
        (MemberImportField.Gender, ["geschlecht", "anrede", "gender", "sex", "salutation"]),
        (MemberImportField.Street, ["strasse", "strassehausnummer", "strassenr", "adresse", "anschrift", "street", "address", "streetaddress", "addressline"]),
        (MemberImportField.ZipCode, ["plz", "postleitzahl", "zip", "zipcode", "postalcode", "postcode"]),
        (MemberImportField.City, ["ort", "wohnort", "stadt", "city", "town"]),
    ];

    /// <summary>The first of the top rows that names at least two fields, else the first row.</summary>
    public static int FindHeaderRow(IReadOnlyList<List<string>> rows)
    {
        for (var i = 0; i < Math.Min(10, rows.Count); i++)
        {
            if (Detect(rows[i]).Count >= 2)
                return i;
        }

        return 0;
    }

    /// <summary>The column of each field the headers name; every column is used once.</summary>
    public static Dictionary<MemberImportField, int> Detect(IReadOnlyList<string> headers)
    {
        var normalized = headers.Select(Normalize).ToList();
        var result = new Dictionary<MemberImportField, int>();
        foreach (var (field, names) in Aliases)
        {
            var set = names.Select(Normalize).ToHashSet();
            bool Free(int column) => !result.ContainsValue(column);
            var match = Enumerable.Range(0, normalized.Count).Where(Free).FirstOrDefault(c => set.Contains(normalized[c]), -1);
            if (match < 0 && field == MemberImportField.ParentEmail)
            {
                match = Enumerable.Range(0, normalized.Count).Where(Free)
                    .FirstOrDefault(c => (normalized[c].Contains("eltern") || normalized[c].Contains("parent") || normalized[c].Contains("erziehungs")) && normalized[c].Contains("mail"), -1);
            }

            if (match >= 0)
                result[field] = match;
        }

        return result;
    }

    private static string Normalize(string text)
    {
        var lower = text.Trim().ToLowerInvariant()
            .Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");
        var builder = new StringBuilder(lower.Length);
        foreach (var c in lower.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetter(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(c);
        }

        return builder.ToString();
    }
}
