namespace Bookennis.Client.Utils;

/// <summary>
/// Icons of the sports Material Icons has none for, drawn for a 24×24 view box like the MudBlazor icons (filled with the text color).
/// Tennis uses <c>Icons.Material.Filled.SportsTennis</c>. Use <see cref="SportExtensions.Icon"/>.
/// </summary>
public static class SportIcons
{
    /// <summary>A padel racket: a solid head with holes and a short handle.</summary>
    public const string Padel = """<path fill-rule="evenodd" d="M15 2a7 7 0 0 0-5.6 11.2l-1.3 1.3-.7-.7-1.4 1.4.7.7-4.2 4.2 1.4 1.4 4.2-4.2.7.7 1.4-1.4-.7-.7 1.3-1.3A7 7 0 1 0 15 2zM13 5a1 1 0 1 1 0 2 1 1 0 0 1 0-2zm4 0a1 1 0 1 1 0 2 1 1 0 0 1 0-2zm-2 3a1 1 0 1 1 0 2 1 1 0 0 1 0-2zm-2 3a1 1 0 1 1 0 2 1 1 0 0 1 0-2zm4 0a1 1 0 1 1 0 2 1 1 0 0 1 0-2z"/>""";

    /// <summary>A squash racket with its long oval head, and the ball.</summary>
    public const string Squash = """<path fill-rule="evenodd" d="M10.5 1.5c-4 0-7 3.2-7 7.2 0 2.3 1 4.3 2.6 5.6l-.7 6.6a1 1 0 0 0 1 1.1h1.2a1 1 0 0 0 1-1.1l-.7-5.6c.8.3 1.7.5 2.6.5 4 0 7-3.2 7-7.1s-3-7.2-7-7.2zm0 2c2.9 0 5 2.3 5 5.2s-2.1 5.1-5 5.1-5-2.3-5-5.1 2.1-5.2 5-5.2z"/><circle cx="19" cy="19" r="2.5"/>""";

    /// <summary>A shuttlecock: the cork below, three feather strips above.</summary>
    public const string Badminton = """<path d="M12 22.5a3.5 3.5 0 0 1-3.5-3.5v-1.5h7V19a3.5 3.5 0 0 1-3.5 3.5zM8.6 16 4.5 2.5h3.4L10.6 16zm4.8 0 2.7-13.5h3.4L15.4 16zm-2.1 0L10 2.5h4L12.7 16z"/>""";

    /// <summary>A pickleball paddle and the ball with its holes.</summary>
    public const string Pickleball = """<path d="M5 2h7a3 3 0 0 1 3 3v6.5a5.5 5.5 0 0 1-5.5 5.5h.1v4a1 1 0 0 1-1 1h-.2a1 1 0 0 1-1-1v-4h.1A5.5 5.5 0 0 1 2 11.5V5a3 3 0 0 1 3-3z"/><path fill-rule="evenodd" d="M19.5 15.5a3 3 0 1 1 0 6 3 3 0 0 1 0-6zm-1 1.6a.7.7 0 1 0 0 1.4.7.7 0 0 0 0-1.4zm2 1.4a.7.7 0 1 0 0 1.4.7.7 0 0 0 0-1.4z"/>""";

    /// <summary>A round table tennis bat and the ball.</summary>
    public const string TableTennis = """<circle cx="10" cy="10" r="7"/><path d="M13.5 16.4 16.4 13.5 21 18.1a2.05 2.05 0 0 1-2.9 2.9z"/><circle cx="19.5" cy="4.5" r="2.3"/>""";

    /// <summary>The eight ball.</summary>
    public const string Billiards = """<path fill-rule="evenodd" d="M12 3a9 9 0 1 1 0 18 9 9 0 0 1 0-18zm0 3a4.5 4.5 0 1 0 0 9 4.5 4.5 0 0 0 0-9z"/><path fill-rule="evenodd" d="M12 7.3a1.6 1.6 0 1 1 0 3.2 1.6 1.6 0 0 1 0-3.2zm0 .9a.7.7 0 1 0 0 1.4.7.7 0 0 0 0-1.4zm0 2.4a1.9 1.9 0 1 1 0 3.8 1.9 1.9 0 0 1 0-3.8zm0 1a.9.9 0 1 0 0 1.8.9.9 0 0 0 0-1.8z"/>""";
}
