using System.Globalization;
using System.Resources;
using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Api.Business.Notifications;

/// <summary>
/// Texts in the words of the club: a club whose main sport is played at tables reads <c>"Key@Table"</c> first and falls back to
/// <c>"Key"</c>, like the app does (<c>ClubTermStringLocalizer</c>). Texts that don't name the courts have no variant.
/// </summary>
public static class TermTexts
{
    public static string? GetString(this ResourceManager texts, string key, CultureInfo culture, CourtTerm term)
        => term.KeySuffix() is { } suffix && texts.GetString(key + suffix, culture) is { } variant
            ? variant
            : texts.GetString(key, culture);
}
