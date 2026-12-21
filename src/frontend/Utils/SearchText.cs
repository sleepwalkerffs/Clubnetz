using System.Text;

namespace Bookennis.Client.Utils;

/// <summary>Finds typed words in texts of the app, without looking at case and accents ("ubersicht" finds "Übersicht").</summary>
public static class SearchText
{
    public static string[] Words(string? text) => Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Every word is part of <paramref name="title"/> or the start of one of the <paramref name="keywords"/>.</summary>
    public static bool Matches(string[] words, string title, string keywords)
    {
        var normalizedTitle = Normalize(title);
        var normalizedKeywords = " " + Normalize(keywords).Replace(',', ' ');
        return words.All(w => normalizedTitle.Contains(w, StringComparison.Ordinal) || normalizedKeywords.Contains(" " + w, StringComparison.Ordinal));
    }

    public static bool InTitle(string[] words, string title)
    {
        var normalizedTitle = Normalize(title);
        return words.All(w => normalizedTitle.Contains(w, StringComparison.Ordinal));
    }

    private static string Normalize(string? text)
    {
        var result = new StringBuilder();
        foreach (var c in (text ?? "").ToLowerInvariant())
        {
            result.Append(c switch
            {
                'ä' or 'à' or 'á' or 'â' => "a",
                'ö' or 'ò' or 'ó' or 'ô' => "o",
                'ü' or 'ù' or 'ú' or 'û' => "u",
                'é' or 'è' or 'ê' => "e",
                'ß' => "ss",
                _ => c.ToString(),
            });
        }

        return result.ToString();
    }
}
