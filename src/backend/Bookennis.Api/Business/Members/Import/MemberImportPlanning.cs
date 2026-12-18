using System.Globalization;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Domain.Members.Import;
using Bookennis.Domain.User;
using Bookennis.Shared.Controller.Members;
using Microsoft.EntityFrameworkCore;
using DomainImportRow = Bookennis.Domain.Members.Import.MemberImportRow;
using SharedGender = Bookennis.Shared.Controller.Shared.Gender;
using MemberImportRowStatus = Bookennis.Domain.Members.Import.MemberImportRowStatus;

namespace Bookennis.Api.Business.Members.Import;

/// <summary>What <see cref="PreviewMemberImport"/> and <see cref="ImportMembers"/> both need: the plan of the rows and the active season.</summary>
public record MemberImportPlanning(IReadOnlyList<MemberImportPlanRow> Rows, Season? ActiveSeason, ClubRegion Region)
{
    /// <summary>Loads the accounts of the emails in the file and the children of the club, then plans every row (<see cref="MemberImportPlanner"/>).</summary>
    public static async Task<MemberImportPlanning> Load(AppDbContext context, int clubId, IReadOnlyList<MemberImportRowModel> rows, SharedGender defaultGender, CancellationToken cancellationToken)
    {
        if (rows.Count > MemberImportPlanner.MaxRows)
            throw new PreconditionException(MemberImportErrorCode.MemberImportTooManyRows, [MemberImportPlanner.MaxRows.ToString(CultureInfo.InvariantCulture)], "Too many rows.");

        var region = await context.GetClubRegion(clubId, cancellationToken);
        var today = region.Today();

        var emails = rows
            .SelectMany(r => new[] { r.Email, r.ParentEmail })
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => MemberImportPlanner.NormalizeEmail(e!))
            .Distinct()
            .ToList();

        var accounts = await (
            from user in context.Users
            where user.NormalizedEmail != null && emails.Contains(user.NormalizedEmail)
            select new
            {
                user.Id,
                user.NormalizedEmail,
                user.FullName,
                MemberId = context.ClubMembers.Where(m => m.ClubId == clubId && m.UserId == user.Id).OrderBy(m => m.Id).Select(m => (int?)m.Id).FirstOrDefault(),
            }).ToListAsync(cancellationToken);

        var accountsByEmail = accounts.ToDictionary(a => a.NormalizedEmail!, a => new MemberImportAccount(a.Id, a.FullName, a.MemberId), StringComparer.Ordinal);

        // Members without an own email are children: a second import must not add them again
        var children = await (
            from member in context.ClubMembers
            join user in context.Users on member.UserId equals user.Id
            where member.ClubId == clubId && user.Email == null
            select new MemberImportExistingChild(member.Id, user.FirstName, user.LastName, user.Birthday)
        ).ToListAsync(cancellationToken);

        var domainRows = rows
            .Select(r => new DomainImportRow(r.RowNumber, r.FirstName, r.LastName, r.Email, r.Birthday, r.Gender, r.Street, r.ZipCode, r.City, r.ParentEmail, r.ParentRowNumber))
            .ToList();

        var plan = MemberImportPlanner.Plan(domainRows, (Gender)defaultGender, today, region.Country == Country.UnitedStates, accountsByEmail, children);
        var activeSeason = await context.GetActiveSeason(clubId, cancellationToken);
        return new MemberImportPlanning(plan, activeSeason, region);
    }

    /// <summary>
    /// What the admin sees. Whether an email has an account outside the club is never shown (no <see cref="MemberImportRowStatus.ExistingAccount"/>,
    /// no name of such an account): an import must not tell which addresses are registered.
    /// </summary>
    public MemberImportPreviewResult ToPreview()
        => new(
            Rows.Select(r => new MemberImportPreviewRow(
                r.RowNumber,
                Shown(r.Status),
                r.Issues.Select(i => (Bookennis.Shared.Controller.Members.MemberImportIssue)i).ToList(),
                r.FirstName,
                r.LastName,
                r.Email,
                r.Birthday,
                (SharedGender)r.Gender,
                r.IsChild,
                r.Account?.MemberId is null ? null : r.Account.FullName,
                r.Parent?.RowNumber,
                r.Parent?.Name,
                r.OtherRowNumber)).ToList(),
            ActiveSeason is null ? null : new MemberImportSeason(ActiveSeason.Id, ActiveSeason.Period.From, ActiveSeason.Period.To));

    private static Bookennis.Shared.Controller.Members.MemberImportRowStatus Shown(MemberImportRowStatus status) => status switch
    {
        MemberImportRowStatus.New or MemberImportRowStatus.ExistingAccount => Bookennis.Shared.Controller.Members.MemberImportRowStatus.New,
        MemberImportRowStatus.AlreadyMember => Bookennis.Shared.Controller.Members.MemberImportRowStatus.AlreadyMember,
        MemberImportRowStatus.NewChild => Bookennis.Shared.Controller.Members.MemberImportRowStatus.NewChild,
        _ => Bookennis.Shared.Controller.Members.MemberImportRowStatus.Skipped,
    };
}
