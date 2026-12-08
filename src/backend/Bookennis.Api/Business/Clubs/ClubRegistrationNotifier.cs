using System.Globalization;
using System.Resources;
using Bookennis.Api.Business.Billing;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.User;
using Fusonic.Extensions.Email;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Clubs;

/// <summary>The emails about a club that registered itself (<see cref="RegisterClub"/>). Platform emails, sent after the club is saved.</summary>
public interface IClubRegistrationNotifier
{
    /// <summary>Welcomes the new club admin (trial end, next steps) and tells support (or the platform administrators) who registered which club.</summary>
    Task ClubRegistered(Club club, User user, RegisterClub registration, DateOnly trialEnd, CancellationToken cancellationToken);
}

public class ClubRegistrationNotifier(AppDbContext context, IMediator mediator, AppSettings appSettings) : IClubRegistrationNotifier
{
    private static readonly ResourceManager Texts = new("Bookennis.Api.Resources.Localization.ClubRegistrationEmails", typeof(ClubRegistrationNotifier).Assembly);

    public async Task ClubRegistered(Club club, User user, RegisterClub registration, DateOnly trialEnd, CancellationToken cancellationToken)
    {
        var region = ClubRegion.Of(club);
        var appUrl = appSettings.AppUri.AbsoluteUri.TrimEnd('/');
        var userName = $"{user.FirstName} {user.LastName}".Trim();

        // The news goes to the support mailbox of the platform; an installation without one sends it to its platform administrators
        // (the role is synced from the setting Platform__AdministratorEmails)
        var supportEmail = string.IsNullOrWhiteSpace(appSettings.Platform.SupportEmail) ? null : appSettings.Platform.SupportEmail.Trim();
        var recipients = supportEmail is not null
            ? [new Recipient(supportEmail, "Clubnetz Support", "Team", Language.German)]
            : (await (
                from role in context.UserRoles
                join admin in context.Users on role.UserId equals admin.Id
                where role.RoleId == (int)UserRoles.Administrator && admin.Email != null
                orderby admin.Id
                select new Recipient(admin.Email!, (admin.FirstName + " " + admin.LastName).Trim(), admin.FirstName, admin.Language)
            ).ToListAsync(cancellationToken))
            .DistinctBy(a => a.Email.Trim().ToLowerInvariant()).ToList();
        // Replies to the welcome go to support, replies to the news go to whoever registered
        var platformReplyTo = recipients.FirstOrDefault()?.Email;

        if (!string.IsNullOrWhiteSpace(user.Email))
        {
            var texts = Local(user.Language, region);
            var trialEndText = trialEnd.ToString("d", texts.Culture);
            await Send(user.Email, userName, texts, new BillingEmailViewModel(
                texts.Get("Welcome_Title", club.Name),
                "🎉",
                texts.Get("Greeting", user.FirstName),
                [
                    texts.Get("Welcome_Text", club.Name, trialEndText),
                    texts.Get("Welcome_NextSteps"),
                ],
                texts.Get("Welcome_Button"),
                $"{appUrl}/clubs/{club.Id}/profile",
                platformReplyTo is null ? [] : [texts.Get("Welcome_Help")],
                $"{appUrl}/clubs/{club.Id}",
                texts.Get("OpenInApp")), texts.Get("Welcome_Subject", club.Name), platformReplyTo, cancellationToken);
        }

        // Support sees when whoever registered runs a club a platform administrator deactivated (the registration is not refused)
        var deactivatedClubs = await (
            from member in context.ClubMembers.IgnoreQueryFilters()
            join other in context.Clubs.IgnoreQueryFilters() on member.ClubId equals other.Id
            where member.UserId == user.Id && member.MemberType == Domain.Members.MemberType.ClubMember
                  && member.UserRoles.Contains(Domain.Members.MemberRole.Admin) && other.DeactivatedAt != null
            orderby other.Name
            select other.Name
        ).ToListAsync(cancellationToken);

        foreach (var admin in recipients)
        {
            var texts = Local(admin.Language, region);
            string Or(string? value) => string.IsNullOrWhiteSpace(value) ? texts.Get("NotGiven") : value.Trim();

            await Send(admin.Email, admin.Name, texts, new BillingEmailViewModel(
                texts.Get("New_Title"),
                "🆕",
                texts.Get("Greeting", admin.FirstName),
                [
                    texts.Get("New_Text", club.Name, userName, user.Email, trialEnd.ToString("d", texts.Culture)),
                    .. deactivatedClubs.Count == 0 ? [] : new[] { texts.Get("New_DeactivatedClubs", string.Join(", ", deactivatedClubs)) },
                ],
                texts.Get("New_Button"),
                $"{appUrl}/admin/clubs/{club.Id}",
                [
                    texts.Get("New_Sport", texts.Get($"Sport_{registration.MainSport}"), registration.CourtCount),
                    texts.Get("New_Country", texts.Get($"Country_{registration.Country}")),
                    texts.Get("New_Season", registration.SeasonStart.ToString("d", texts.Culture), registration.SeasonEnd.ToString("d", texts.Culture)),
                    texts.Get("New_Members", registration.MemberCount?.ToString("N0", texts.Culture) ?? texts.Get("NotGiven")),
                    texts.Get("New_CurrentSystem", Or(registration.CurrentSystem)),
                    texts.Get("New_Phone", Or(registration.ContactPhone)),
                ],
                $"{appUrl}/clubs/{club.Id}",
                texts.Get("New_OpenClub")), texts.Get("New_Subject", club.Name), user.Email, cancellationToken);
        }
    }

    private sealed record Recipient(string Email, string Name, string FirstName, Language Language);

    private static LocalTexts Local(Language language, ClubRegion region)
        => new(language.ToCultureInfo(region), language == Language.German);

    private async Task Send(string email, string name, LocalTexts texts, BillingEmailViewModel model, string subject, string? replyTo, CancellationToken cancellationToken)
        => await mediator.Send(
            new SendEmail(
                email.Trim().ToLowerInvariant(),
                name,
                texts.Culture,
                model,
                // Fusonic uses the subject key as subject if there is no resource for it, and runs it through string.Format
                SubjectKey: subject.Replace("{", "{{").Replace("}", "}}"),
                BccRecipient: appSettings.BccRecipient,
                ReplyTo: replyTo),
            cancellationToken);

    /// <summary>The texts of <c>ClubRegistrationEmails(.de).resx</c> in one language.</summary>
    private sealed class LocalTexts(CultureInfo culture, bool german)
    {
        public CultureInfo Culture { get; } = culture;

        public string Get(string key, params object?[] args)
        {
            var text = Texts.GetString(key, german ? CultureInfo.GetCultureInfo("de") : CultureInfo.InvariantCulture) ?? key;
            return args.Length == 0 ? text : string.Format(Culture, text, args);
        }
    }
}
