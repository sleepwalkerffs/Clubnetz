using System.Collections.Concurrent;
using Bookennis.Domain.Clubs.EmailTemplates;
using Bookennis.Domain.User;
using CourtTerm = Bookennis.Shared.Controller.Shared.CourtTerm;

namespace Bookennis.Api.Business.ClubEmails;

public record ClubEmailTemplateContent(string Subject, string Body);

/// <summary>
/// The built-in, club neutral templates that are used when a club has not customized an email.
/// They are stored as embedded resources in <c>Resources/EmailTemplates/{Type}.{Language}.md</c>:
/// the first line is the subject, the rest is the body. Clubs that play at tables (see <see cref="Clubs.ClubRegion.Term"/>) get
/// <c>{Type}.{Language}.Table.md</c> where a template names the courts, like the <c>"Key@Table"</c> texts.
/// </summary>
public static class ClubEmailDefaultTemplates
{
    private static readonly ConcurrentDictionary<(ClubEmailType, Language, CourtTerm), ClubEmailTemplateContent> Cache = new();

    public static ClubEmailTemplateContent Get(ClubEmailType type, Language language, CourtTerm term = CourtTerm.Court)
        => Cache.GetOrAdd((type, language, term), key => Load(key.Item1, key.Item2, key.Item3));

    private static ClubEmailTemplateContent Load(ClubEmailType type, Language language, CourtTerm term)
    {
        var assembly = typeof(ClubEmailDefaultTemplates).Assembly;
        var baseName = $"{assembly.GetName().Name}.Resources.EmailTemplates.{type}.{language}";
        var resourceName = $"{baseName}.md";
        if (term == CourtTerm.Table && assembly.GetManifestResourceInfo($"{baseName}.Table.md") is not null)
            resourceName = $"{baseName}.Table.md";

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Default email template '{resourceName}' not found.");
        using var reader = new StreamReader(stream);
        var content = reader.ReadToEnd().Replace("\r\n", "\n");

        var lineBreak = content.IndexOf('\n');
        if (lineBreak < 0)
            throw new InvalidOperationException($"Default email template '{resourceName}' has no body.");

        return new ClubEmailTemplateContent(content[..lineBreak].Trim(), content[(lineBreak + 1)..].Trim('\n'));
    }
}
