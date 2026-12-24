using Bookennis.Api.Business.ClubEvents;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure;
using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;
using Bookennis.Shared.Controller.Accounting;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using AccountingEntryStatus = Bookennis.Domain.Accounting.AccountingEntryStatus;
using DonationNoticeKind = Bookennis.Domain.Accounting.DonationNoticeKind;

namespace Bookennis.Api.Business.Accounting;

public record GetDonationSettings(int ClubId) : IQuery<DonationSettingsDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetDonationSettings, DonationSettingsDto>
    {
        public async Task<DonationSettingsDto> Handle(GetDonationSettings request, CancellationToken cancellationToken)
            => await context.DonationSettings.AsNoTracking().SingleOrDefaultAsync(s => s.ClubId == request.ClubId, cancellationToken) is { } settings
                ? new DonationSettingsDto
                {
                    IsSetUp = true,
                    Address = settings.Address,
                    Place = settings.Place,
                    TaxOffice = settings.TaxOffice,
                    TaxNumber = settings.TaxNumber,
                    NoticeKind = (global::Bookennis.Shared.Controller.Accounting.DonationNoticeKind)settings.NoticeKind,
                    NoticeDate = settings.NoticeDate,
                    AssessmentPeriod = settings.AssessmentPeriod,
                    Purposes = settings.Purposes,
                    FeesDeductible = settings.FeesDeductible,
                    ValidUntil = settings.ValidUntil,
                }
                : new DonationSettingsDto { IsSetUp = false };
    }
}

/// <summary>What the donation certificates of a German club say about it: the notice of the tax office and the purposes.</summary>
public record SaveDonationSettings(int ClubId, SaveDonationSettingsModel Model) : ICommand<DonationSettingsDto>
{
    public class Handler(AppDbContext context, IMediator mediator) : IRequestHandler<SaveDonationSettings, DonationSettingsDto>
    {
        public async Task<DonationSettingsDto> Handle(SaveDonationSettings request, CancellationToken cancellationToken)
        {
            await context.LockAccounting(request.ClubId, cancellationToken);
            await context.GetAccountingSettings(request.ClubId, cancellationToken);
            var model = request.Model;
            var data = new DonationSettings.SettingsData(model.Address, model.Place, model.TaxOffice, model.TaxNumber, (DonationNoticeKind)model.NoticeKind, model.NoticeDate,
                model.AssessmentPeriod, model.Purposes, model.FeesDeductible);
            var settings = await context.DonationSettings.SingleOrDefaultAsync(s => s.ClubId == request.ClubId, cancellationToken);
            if (settings is null)
                context.Add(new DonationSettings(request.ClubId, data));
            else
                settings.Change(data);
            await context.SaveChangesAsync(cancellationToken);
            return await mediator.Send(new GetDonationSettings(request.ClubId), cancellationToken);
        }
    }
}

/// <summary>
/// The donations of a calendar year (entries with a donation category), with their certificates, and what each donor gave. For the treasurer
/// only: it holds addresses and birth dates of members.
/// </summary>
[AuditedRead]
public record GetDonations(int ClubId, int Year) : IQuery<DonationsDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetDonations, DonationsDto>
    {
        public async Task<DonationsDto> Handle(GetDonations request, CancellationToken cancellationToken)
        {
            var region = await context.GetAccountingRegion(request.ClubId, cancellationToken);
            var categoryIds = await Donation.CategoryIds(context, request.ClubId, cancellationToken);
            var (from, to) = (new DateOnly(request.Year, 1, 1), new DateOnly(request.Year, 12, 31));
            // An entry with a certificate stays in the list even if it was cancelled or its category is no donation any more: the certificate
            // is with the donor, and a valid one has to be taken back here before the entry can change
            var entries = await context.AccountingEntries.AsNoTracking().Include(e => e.Lines)
                .Where(e => e.ClubId == request.ClubId && e.Date >= from && e.Date <= to
                            && (e.Status == AccountingEntryStatus.Active && e.Lines.Any(l => categoryIds.Contains(l.CategoryId))
                                || context.DonationCertificates.Any(c => c.EntryId == e.Id)))
                .OrderByDescending(e => e.Date).ThenByDescending(e => e.Number)
                .ToListAsync(cancellationToken);
            var entryIds = entries.Select(e => e.Id).ToList();
            var certificates = await context.DonationCertificates.AsNoTracking()
                .Where(c => c.ClubId == request.ClubId && entryIds.Contains(c.EntryId))
                .OrderByDescending(c => c.IssuedAt).ThenByDescending(c => c.Id)
                .ToListAsync(cancellationToken);

            var memberIds = entries.Where(e => e.CounterpartyMemberId is not null).Select(e => e.CounterpartyMemberId!.Value).Distinct().ToList();
            var members = await (
                from member in context.ClubMembers
                join user in context.Users on member.UserId equals user.Id
                where member.ClubId == request.ClubId && memberIds.Contains(member.Id)
                select new { member.Id, user.FirstName, user.LastName, user.Birthday, user.Street, user.ZipCode, user.City }
            ).ToDictionaryAsync(m => m.Id, cancellationToken);

            var donations = entries.ConvertAll(e =>
            {
                var member = e.CounterpartyMemberId is { } id ? members.GetValueOrDefault(id) : null;
                var address = member is null ? "" : string.Join("\n", new[] { member.Street, $"{member.ZipCode} {member.City}".Trim() }.Where(l => l.Length > 0));
                return new DonationDto
                {
                    EntryId = e.Id,
                    EntryNumber = e.Number,
                    Date = e.Date,
                    Text = e.Text,
                    DonorMemberId = member?.Id,
                    DonorName = e.CounterpartyName ?? (member is null ? null : $"{member.FirstName} {member.LastName}"),
                    DonorAddress = address.Length == 0 ? null : address,
                    AmountCents = e.Status != AccountingEntryStatus.Active ? 0 : Donation.AmountCents(e.Lines.Select(l => (l.CategoryId, l.AmountCents)), categoryIds),
                    Certificates = certificates.Where(c => c.EntryId == e.Id).Select(Donation.ToDto).ToList(),
                };
            });

            var donors = donations
                .Where(d => d.AmountCents != 0)
                .GroupBy(d => d.DonorMemberId is { } id ? $"#{id}" : (d.DonorName ?? "").Trim().ToUpperInvariant())
                .Select(g =>
                {
                    var member = g.First().DonorMemberId is { } id ? members[id] : null;
                    return new DonorDto
                    {
                        MemberId = member?.Id,
                        Name = member is null ? g.First().DonorName?.Trim() ?? "" : $"{member.FirstName} {member.LastName}",
                        FirstName = member?.FirstName,
                        LastName = member?.LastName,
                        Birthday = member?.Birthday,
                        Count = g.Count(),
                        TotalCents = g.Sum(d => d.AmountCents),
                        IsComplete = member is not null,
                    };
                })
                .OrderBy(d => d.Name.Length == 0).ThenBy(d => d.LastName ?? d.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.FirstName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            return new DonationsDto
            {
                Year = request.Year,
                CanCertify = region.Country == Country.Germany,
                ReportsDonors = region.Country == Country.Austria,
                TotalCents = donations.Sum(d => d.AmountCents),
                Donations = donations,
                Donors = donors,
            };
        }
    }
}

/// <summary>What each donor gave in a calendar year as a CSV, with birth dates: what an Austrian club reports to the tax office.</summary>
[AuditedRead]
public record ExportDonors(int ClubId, int Year) : IQuery<AccountingFile>
{
    public class Handler(AppDbContext context, IMediator mediator, IUserLanguageAccessor languageAccessor) : IRequestHandler<ExportDonors, AccountingFile>
    {
        public async Task<AccountingFile> Handle(ExportDonors request, CancellationToken cancellationToken)
        {
            var donations = await mediator.Send(new GetDonations(request.ClubId, request.Year), cancellationToken);
            var german = languageAccessor.GetCultureInfo().TwoLetterISOLanguageName == "de";
            var csv = new AccountingCsv(await context.GetAccountingRegion(request.ClubId, cancellationToken), german);
            csv.Row(german
                ? ["Name", "Vorname", "Nachname", "Geburtsdatum", "Anzahl", "Summe", "Vollständig"]
                : ["Name", "First name", "Last name", "Birth date", "Donations", "Total", "Complete"]);
            foreach (var donor in donations.Donors)
            {
                csv.Row([donor.Name, donor.FirstName, donor.LastName, donor.Birthday is { } birthday ? csv.Date(birthday) : "", csv.Number(donor.Count), csv.Amount(donor.TotalCents),
                    donor.IsComplete ? german ? "ja" : "yes" : german ? "nein" : "no"], amounts: [5]);
            }
            return new AccountingFile(csv.ToBytes(), "text/csv", $"{(german ? "Spender" : "Donors")} {request.Year}.csv");
        }
    }
}

/// <summary>
/// Issues the official certificate for a donation (German clubs only): numbered, with the notice of the tax office that is valid today. The PDF
/// is kept as it was issued. One valid certificate per donation.
/// </summary>
public record IssueDonationCertificate(int ClubId, int UserId, IssueDonationCertificateModel Model, DateTimeOffset Now) : ICommand<DonationCertificateDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<IssueDonationCertificate, DonationCertificateDto>
    {
        public async Task<DonationCertificateDto> Handle(IssueDonationCertificate request, CancellationToken cancellationToken)
        {
            await context.LockAccounting(request.ClubId, cancellationToken);
            var region = await context.GetAccountingRegion(request.ClubId, cancellationToken);
            var settings = await context.DonationSettings.AsNoTracking().SingleOrDefaultAsync(s => s.ClubId == request.ClubId, cancellationToken);
            if (settings is null || region.Country != Country.Germany)
                throw new PreconditionException(AccountingErrorCode.AccountingDonationSettingsInvalid, "The donation certificates are not set up.");

            var today = region.Today(request.Now);
            settings.EnsureValidOn(today);
            var entry = await context.AccountingEntries.AsNoTracking().Include(e => e.Lines)
                .SingleRequiredAsync(e => e.Id == request.Model.EntryId && e.ClubId == request.ClubId, cancellationToken);
            var amount = entry.Status != AccountingEntryStatus.Active ? 0
                : Donation.AmountCents(entry.Lines.Select(l => (l.CategoryId, l.AmountCents)), await Donation.CategoryIds(context, request.ClubId, cancellationToken));
            await Donation.EnsureNotCertified(context, entry.Id, cancellationToken);

            var sequence = 1 + (await context.DonationCertificates.Where(c => c.ClubId == request.ClubId && c.Year == today.Year).MaxAsync(c => (int?)c.Sequence, cancellationToken) ?? 0);
            var certificate = new DonationCertificate(request.ClubId, today.Year, sequence,
                new DonationCertificate.CertificateData(entry.Id, entry.CounterpartyMemberId, request.Model.DonorName, request.Model.DonorAddress, amount, entry.Date, request.Model.WaivedExpenses),
                await context.GetClubMemberId(request.UserId, request.ClubId, cancellationToken), request.Now);
            var clubName = await context.Clubs.Where(c => c.Id == request.ClubId).Select(c => c.Name).SingleAsync(cancellationToken);
            certificate.SetPdf(DonationCertificatePdf.Render(certificate, settings, clubName, today));
            context.Add(certificate);
            await context.SaveChangesAsync(cancellationToken);
            return Donation.ToDto(certificate);
        }
    }
}

/// <summary>Takes a certificate back (wrong name): it keeps its number and its PDF, and the donation can be certified again.</summary>
public record CancelDonationCertificate(int ClubId, int CertificateId, DateTimeOffset Now) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<CancelDonationCertificate>
    {
        public async Task<Unit> Handle(CancelDonationCertificate request, CancellationToken cancellationToken)
        {
            await context.LockAccounting(request.ClubId, cancellationToken);
            var certificate = await context.DonationCertificates.SingleRequiredAsync(c => c.Id == request.CertificateId && c.ClubId == request.ClubId, cancellationToken);
            certificate.Cancel(request.Now);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>The PDF as it was issued.</summary>
[AuditedRead]
public record GetDonationCertificatePdf(int ClubId, int CertificateId) : IQuery<AccountingFile>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetDonationCertificatePdf, AccountingFile>
    {
        public async Task<AccountingFile> Handle(GetDonationCertificatePdf request, CancellationToken cancellationToken)
        {
            var certificate = await context.DonationCertificates.AsNoTracking().Include(c => c.Content)
                .SingleRequiredAsync(c => c.Id == request.CertificateId && c.ClubId == request.ClubId, cancellationToken);
            return new AccountingFile(certificate.Content.Data, "application/pdf", $"Zuwendungsbestätigung-{certificate.Number}.pdf");
        }
    }
}

internal static class Donation
{
    public static Task<List<int>> CategoryIds(AppDbContext context, int clubId, CancellationToken cancellationToken)
        => context.AccountingCategories.Where(c => c.ClubId == clubId && c.IsDonation).Select(c => c.Id).ToListAsync(cancellationToken);

    /// <summary>The part of an entry that is a donation.</summary>
    public static long AmountCents(IEnumerable<(int CategoryId, int AmountCents)> lines, IReadOnlyCollection<int> donationCategoryIds)
        => lines.Where(l => donationCategoryIds.Contains(l.CategoryId)).Sum(l => (long)l.AmountCents);

    public static async Task EnsureNotCertified(AppDbContext context, int entryId, CancellationToken cancellationToken)
    {
        if (await context.DonationCertificates.AnyAsync(c => c.EntryId == entryId && c.CancelledAt == null, cancellationToken))
            throw new PreconditionException(AccountingErrorCode.AccountingDonationCertified, "There is a valid certificate for the donation.");
    }

    /// <summary>
    /// The donor has a certificate over this amount and day: the entry can't say something else until the certificate is taken back.
    /// </summary>
    public static async Task EnsureCertificateStillTrue(AppDbContext context, AccountingEntry entry, AccountingEntry.EntryData data, CancellationToken cancellationToken)
    {
        var certificate = await context.DonationCertificates.AsNoTracking().SingleOrDefaultAsync(c => c.EntryId == entry.Id && c.CancelledAt == null, cancellationToken);
        if (certificate is null)
            return;

        var amount = AmountCents(data.Lines.Select(l => (l.CategoryId, l.AmountCents)), await CategoryIds(context, entry.ClubId, cancellationToken));
        if (amount != certificate.AmountCents || data.Date != certificate.DonationDate)
            throw new PreconditionException(AccountingErrorCode.AccountingDonationCertified, "The certificate says something else.");
    }

    public static DonationCertificateDto ToDto(DonationCertificate certificate) => new()
    {
        Id = certificate.Id,
        Number = certificate.Number,
        DonorName = certificate.DonorName,
        AmountCents = certificate.AmountCents,
        IssuedAt = certificate.IssuedAt,
        CancelledAt = certificate.CancelledAt,
    };
}
