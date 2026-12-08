using System.Globalization;
using System.Resources;
using Bookennis.Api.Business.Billing;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure;
using Bookennis.Api.Infrastructure.Configuration;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Domain.Support;
using Bookennis.Domain.User;
using Fusonic.Extensions.Common.Entities;
using Fusonic.Extensions.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Bookennis.Api.Business.Support;

/// <summary>
/// A staff role of a club (or a platform administrator in support mode) writes to the support of the platform from the app. The request is
/// stored (<see cref="SupportRequest"/>, the platform administrators mark it as done in the admin panel) and goes by email to the support
/// mailbox (<see cref="SupportRecipients"/>) with the club, the sender, their roles, the page, the browser and the app version; a reply goes
/// straight to the sender. The sender gets a short confirmation with the number of the request.
/// </summary>
public record ContactSupport(int UserId, int ClubId, SupportRequestType Type, string Subject, string Message, string? Page, string? Browser) : ICommand<int>
{
    public enum ErrorCode
    {
        /// <summary>The type, the subject or the message is missing or too long; detail 0 names the field.</summary>
        SupportRequestInvalid = 0,

        /// <summary>The installation has neither a support mailbox nor a platform administrator with an email address.</summary>
        SupportUnavailable = 1,
    }

    public class Handler(AppDbContext context, IMediator mediator, AppSettings appSettings, ILogger<ContactSupport> logger) : IRequestHandler<ContactSupport, int>
    {
        private static readonly ResourceManager Texts = new("Bookennis.Api.Resources.Localization.SupportEmails", typeof(ContactSupport).Assembly);

        public async Task<int> Handle(ContactSupport request, CancellationToken cancellationToken)
        {
            if (!Enum.IsDefined(request.Type))
                Invalid(nameof(Type));
            if (string.IsNullOrWhiteSpace(request.Subject) || request.Subject.Trim().Length > SupportRequest.MaxSubjectLength)
                Invalid(nameof(Subject));
            if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Trim().Length > SupportRequest.MaxMessageLength)
                Invalid(nameof(Message));

            var user = await context.Users.SingleOrDefaultAsync(u => u.Id == request.UserId, cancellationToken)
                       ?? throw new EntityNotFoundException(typeof(User), request.UserId);
            var club = await context.Clubs.IgnoreQueryFilters().SingleOrDefaultAsync(c => c.Id == request.ClubId, cancellationToken)
                       ?? throw new EntityNotFoundException(typeof(Domain.Clubs.Club), request.ClubId);
            // The same member as the authorization (AuthorizationHandlerService.GetMember: the first one)
            var roles = await context.ClubMembers
                .Where(m => m.UserId == request.UserId && m.ClubId == request.ClubId && m.MemberType == MemberType.ClubMember)
                .OrderBy(m => m.Id)
                .Select(m => m.UserRoles)
                .FirstOrDefaultAsync(cancellationToken) ?? [];
            var isPlatformAdministrator = await context.UserRoles
                .AnyAsync(r => r.UserId == request.UserId && r.RoleId == (int)UserRoles.Administrator, cancellationToken);

            var recipients = await SupportRecipients.Get(context, appSettings, cancellationToken);
            if (recipients.Count == 0)
                throw new PreconditionException(ErrorCode.SupportUnavailable, "There is no support mailbox and no platform administrator with an email address.");

            var supportRequest = new SupportRequest(request.ClubId, request.UserId, request.Type, OneLine(request.Subject, SupportRequest.MaxSubjectLength),
                request.Message, request.Page, request.Browser, string.IsNullOrEmpty(AppVersionConfiguration.Version) ? null : AppVersionConfiguration.Version);
            context.SupportRequests.Add(supportRequest);
            await context.SaveChangesAsync(cancellationToken);

            var appUrl = appSettings.AppUri.AbsoluteUri.TrimEnd('/');
            var userName = $"{user.FirstName} {user.LastName}".Trim();
            // Every line of the message is a paragraph; the email template encodes it
            var lines = supportRequest.Message.Replace("\r\n", "\n").Split('\n')
                .Select(l => l.TrimEnd())
                .Where(l => l.Length > 0)
                .ToList();
            var region = ClubRegion.Of(club);

            foreach (var recipient in recipients)
            {
                var texts = new LocalTexts(recipient.Language.ToCultureInfo(region), recipient.Language == Language.German);
                string Or(string? value) => string.IsNullOrWhiteSpace(value) ? texts.Get("NotGiven") : value;
                var roleNames = roles
                    .Where(r => r != MemberRole.Guest)
                    .Select(r => texts.Get($"Role_{r}"))
                    .Concat(isPlatformAdministrator ? [texts.Get("Role_PlatformAdministrator")] : [])
                    .ToList();

                await Send(recipient.Email, recipient.Name, texts, new BillingEmailViewModel(
                        supportRequest.Subject,
                        Emoji(supportRequest.Type),
                        texts.Get("Intro", userName, club.Name),
                        [.. lines],
                        texts.Get("Button"),
                        $"{appUrl}/admin/support?request={supportRequest.Id}",
                        [
                            texts.Get("Note_Request", supportRequest.Id, texts.Get($"Type_{supportRequest.Type}")),
                            texts.Get("Note_Club", club.Name, club.Id),
                            texts.Get("Note_User", userName, user.Email ?? texts.Get("NotGiven"), user.Id),
                            texts.Get("Note_Roles", roleNames.Count == 0 ? texts.Get("NotGiven") : string.Join(", ", roleNames)),
                            texts.Get("Note_Page", Or(supportRequest.Page)),
                            texts.Get("Note_Browser", Or(supportRequest.Browser)),
                            texts.Get("Note_Version", Or(supportRequest.AppVersion)),
                            texts.Get("Note_Reply"),
                        ],
                        $"{appUrl}/admin/clubs/{club.Id}",
                        texts.Get("OpenClub")),
                    texts.Get("Subject", supportRequest.Id, club.Name, supportRequest.Subject),
                    string.IsNullOrWhiteSpace(user.Email) ? null : user.Email.Trim(),
                    cancellationToken);
            }

            // The sender gets the number of the request. Replies go to the support mailbox, never to the private address of a platform
            // administrator (without a mailbox there is no reply address). Only a courtesy: when it fails, the stored request stays.
            if (!string.IsNullOrWhiteSpace(user.Email))
            {
                try
                {
                    var texts = new LocalTexts(user.Language.ToCultureInfo(region), user.Language == Language.German);
                    await Send(user.Email, userName, texts, new BillingEmailViewModel(
                            texts.Get("Confirmation_Title"),
                            "📨",
                            texts.Get("Confirmation_Greeting", user.FirstName),
                            [
                                texts.Get("Confirmation_Text", supportRequest.Id, supportRequest.Subject),
                                .. string.IsNullOrWhiteSpace(appSettings.Platform.SupportEmail) ? [] : new[] { texts.Get("Confirmation_Reply") },
                            ],
                            null,
                            null,
                            [texts.Get("Confirmation_Copy"), .. lines],
                            $"{appUrl}/clubs/{club.Id}",
                            texts.Get("OpenApp")),
                        texts.Get("Confirmation_Subject", supportRequest.Id, supportRequest.Subject),
                        string.IsNullOrWhiteSpace(appSettings.Platform.SupportEmail) ? null : appSettings.Platform.SupportEmail.Trim(),
                        cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "The confirmation of support request {SupportRequestId} could not be sent.", supportRequest.Id);
                }
            }

            return supportRequest.Id;
        }

        private static string Emoji(SupportRequestType type) => type switch
        {
            SupportRequestType.Problem => "🛠️",
            SupportRequestType.Wish => "💡",
            _ => "💬",
        };

        private async Task Send(string email, string name, LocalTexts texts, BillingEmailViewModel model, string subject, string? replyTo, CancellationToken cancellationToken)
            => await mediator.Send(
                new SendEmail(
                    email.Trim().ToLowerInvariant(),
                    name,
                    texts.Culture,
                    model,
                    // One line (a header has none); Fusonic uses the subject key as subject if there is no resource for it, and runs it through string.Format
                    SubjectKey: OneLine(subject, 2 * SupportRequest.MaxSubjectLength).Replace("{", "{{").Replace("}", "}}"),
                    BccRecipient: appSettings.BccRecipient,
                    ReplyTo: replyTo),
                cancellationToken);

        /// <summary>No line breaks (a subject header must not have any) and at most <paramref name="maxLength"/> characters.</summary>
        private static string OneLine(string value, int maxLength)
        {
            var line = string.Join(' ', value.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            return line.Length <= maxLength ? line : line[..maxLength];
        }

        [System.Diagnostics.CodeAnalysis.DoesNotReturn]
        private static void Invalid(string field)
            => throw new PreconditionException(ErrorCode.SupportRequestInvalid, [field], $"Invalid support request: {field}.");

        /// <summary>The texts of <c>SupportEmails(.de).resx</c> in one language.</summary>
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
}
