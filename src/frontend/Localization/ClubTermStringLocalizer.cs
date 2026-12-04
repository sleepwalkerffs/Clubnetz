using Bookennis.Client.Services;
using Bookennis.Shared.Controller.Shared;
using Microsoft.Extensions.Localization;

namespace Bookennis.Client.Localization;

/// <summary>
/// Gives every <see cref="IStringLocalizer{T}"/> of the app the words of the open club: in a club whose main sport is played on tables
/// (<see cref="ClubSport.Term"/>), a text <c>"BookCourt"</c> is read from <c>"BookCourt@Table"</c> when the resources have it. Texts
/// that don't name the courts have no variant and stay as they are. Whole sentences per term, never a word put into a sentence:
/// "auf Platz 3" is "an Tisch 3" in German, and the articles change with the word.
/// </summary>
public sealed class ClubTermStringLocalizerFactory(ResourceManagerStringLocalizerFactory inner) : IStringLocalizerFactory
{
    public IStringLocalizer Create(Type resourceSource) => new ClubTermStringLocalizer(inner.Create(resourceSource));

    public IStringLocalizer Create(string baseName, string location) => new ClubTermStringLocalizer(inner.Create(baseName, location));
}

/// <summary>Reads the variant of a text for the club's term first (see <see cref="ClubTermStringLocalizerFactory"/>).</summary>
public sealed class ClubTermStringLocalizer(IStringLocalizer inner) : IStringLocalizer
{
    public LocalizedString this[string name] => Variant(name, key => inner[key]);

    public LocalizedString this[string name, params object[] arguments] => Variant(name, key => inner[key, arguments]);

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures)
        => inner.GetAllStrings(includeParentCultures).Where(s => !s.Name.Contains('@'));

    private static LocalizedString Variant(string name, Func<string, LocalizedString> lookUp)
    {
        if (ClubSport.Term.KeySuffix() is { } suffix)
        {
            var variant = lookUp(name + suffix);
            if (!variant.ResourceNotFound)
                return new LocalizedString(name, variant.Value, false, variant.SearchedLocation);
        }

        return lookUp(name);
    }
}
