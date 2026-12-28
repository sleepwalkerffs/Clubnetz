using System.Text;
using Bookennis.Client.Localization.Pages.WhatsNew;
using Bookennis.Client.Services.Store.ClubProfile;
using Bookennis.Shared.Controller.WhatsNew;
using Microsoft.Extensions.Localization;

namespace Bookennis.Client.Services.Store.WhatsNew;

/// <summary>
/// "Tell my members": the entries of a release that are for members become the draft of a club news post. The club stays the one who
/// writes to its members; the platform only mails the people who run a club.
/// </summary>
public static class WhatsNewPost
{
    /// <summary>What is for every member and works in this club (not a feature of a module the club does not have).</summary>
    public static List<WhatsNewEntryDto> EntriesForMembers(WhatsNewReleaseDto release, IClubProfileStore club)
        => release.Entries
            .Where(e => e.Audience == ReleaseAudience.Members && !WhatsNewVisibility.IsModuleMissing(e, club))
            .ToList();

    public static string Title(IStringLocalizer<WhatsNewLocale> locale) => locale["Post_Title"];

    /// <summary>The Markdown text of the post, in the language of the writer: an intro and one paragraph per entry.</summary>
    public static string Body(IStringLocalizer<WhatsNewLocale> locale, IReadOnlyList<WhatsNewEntryDto> entries)
    {
        var body = new StringBuilder();
        body.Append(locale["Post_Intro"].Value).Append("\n\n");
        foreach (var entry in entries)
            body.Append("**").Append(Escape(WhatsNewVisibility.Title(entry))).Append("**  \n").Append(Escape(WhatsNewVisibility.Text(entry))).Append("\n\n");
        return body.ToString().TrimEnd();
    }

    /// <summary>The texts are plain text: characters that mean something in Markdown are escaped.</summary>
    private static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\\' or '*' or '_' or '`' or '[' or ']' or '<' or '>' or '#')
                escaped.Append('\\');
            escaped.Append(c);
        }

        return escaped.ToString();
    }
}
