using Bookennis.Api.Data;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Families;
using Bookennis.Domain.Members;
using Bookennis.Domain.Members.Import;
using Bookennis.Domain.User;
using Bookennis.Shared.Controller.Members;
using MemberImportRowStatus = Bookennis.Domain.Members.Import.MemberImportRowStatus;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Members.Import;

/// <summary>
/// Adds the members of a list another system exported (rows planned by <see cref="MemberImportPlanner"/>, the plan is made again here):
/// <list type="bullet">
/// <item>adults without an account get one without a password: they set it with the club's invitation (<see cref="SendMemberInvitations"/>) or "Forgot password";</item>
/// <item>people with an account are not added: they get a <see cref="ClubJoinInvitation"/> and join the club themselves, so the club learns nothing
/// about their account without their consent (and the result does not tell them apart from new members);</item>
/// <item>children get an account without login that belongs to their parent, in the parent's family (a new one, or the family the parent has);
/// children of a parent who first has to join wait: importing the file again once the parent is a member adds them;</item>
/// <item>optionally everybody added is enrolled in the active season, without the welcome email.</item>
/// </list>
/// Members of the club and skipped rows are not touched. The whole import is one transaction.
/// </summary>
public record ImportMembers(int ClubId, MemberImportRequest Request) : ICommand<ImportMembersResult>
{
    public class Handler(AppDbContext context, ILookupNormalizer normalizer) : IRequestHandler<ImportMembers, ImportMembersResult>
    {
        public async Task<ImportMembersResult> Handle(ImportMembers request, CancellationToken cancellationToken)
        {
            if (!request.Request.ConfirmedProcessingAllowed)
                throw new PreconditionException(MemberImportErrorCode.MemberImportProcessingNotConfirmed, "The club has to confirm it may process the members' data.");

            var planning = await MemberImportPlanning.Load(context, request.ClubId, request.Request.Rows, request.Request.DefaultGender, cancellationToken);
            var rows = planning.Rows;
            if (!rows.Any(r => r.IsImported))
                throw new PreconditionException(MemberImportErrorCode.MemberImportNothingToImport, "No row adds a member.");
            if (request.Request.EnrollInActiveSeason && planning.ActiveSeason is null)
                throw new PreconditionException(MemberImportErrorCode.MemberImportNoActiveSeason, "The club has no active season.");

            var country = planning.Region.Country;
            var language = country == Country.UnitedStates ? Language.English : Language.German;

            // Adults without an account: new accounts first (their ids are needed for the roles and members)
            // The user name is the email, unless an account already has it as its user name (user names can differ from the email)
            var newEmails = rows.Where(r => r.Status == MemberImportRowStatus.New).Select(r => normalizer.NormalizeName(r.Email!)).ToList();
            var takenUserNames = (await context.Users.Where(u => newEmails.Contains(u.NormalizedUserName!)).Select(u => u.NormalizedUserName!).ToListAsync(cancellationToken)).ToHashSet();
            var newAccounts = rows
                .Where(r => r.Status == MemberImportRowStatus.New)
                .ToDictionary(r => r.RowNumber, r => NewAccount(r, country, language, takenUserNames.Contains(normalizer.NormalizeName(r.Email!))));
            context.Users.AddRange(newAccounts.Values);
            await context.SaveChangesAsync(cancellationToken);

            context.UserRoles.AddRange(newAccounts.Values.Select(u => new IdentityUserRole<int> { UserId = u.Id, RoleId = (int)UserRoles.User }));
            var newMembers = newAccounts.ToDictionary(a => a.Key, a => new ClubMember(a.Value.Id, request.ClubId, [MemberRole.User]));
            foreach (var member in newMembers.Values)
                member.MarkImported();
            context.ClubMembers.AddRange(newMembers.Values);

            // Adults with an account: invited to join
            var invitedUserIds = rows.Where(r => r.Status == MemberImportRowStatus.ExistingAccount).Select(r => r.Account!.UserId).ToList();
            var alreadyInvited = await context.ClubJoinInvitations
                .Where(i => i.ClubId == request.ClubId && invitedUserIds.Contains(i.UserId))
                .Select(i => i.UserId)
                .ToListAsync(cancellationToken);
            context.ClubJoinInvitations.AddRange(invitedUserIds.Except(alreadyInvited).Select(userId => new ClubJoinInvitation(request.ClubId, userId)));
            await context.SaveChangesAsync(cancellationToken);

            // Who a child can belong to: the adults of the file that are members now, and the members of the club
            var parentByRow = rows
                .Where(r => r.Account?.MemberId is not null)
                .ToDictionary(r => r.RowNumber, r => (UserId: r.Account!.UserId, MemberId: r.Account.MemberId!.Value));
            foreach (var (row, member) in newMembers)
                parentByRow[row] = (member.UserId, member.Id);

            // Children: the account belongs to the parent
            var children = new List<(int ParentMemberId, User User)>();
            foreach (var row in rows.Where(r => r.Status == MemberImportRowStatus.NewChild))
            {
                var parent = row.Parent!;
                (int UserId, int MemberId)? found = parent.RowNumber is { } parentRow
                    ? parentByRow.TryGetValue(parentRow, out var p) ? p : null
                    : (parent.UserId!.Value, parent.MemberId!.Value);
                // The parent was invited to join: the child is added by importing the file again once the parent is a member
                if (found is not { } owner)
                    continue;

                children.Add((owner.MemberId, new User(row.FirstName, row.LastName, row.Birthday!.Value, row.Gender, owner.UserId, row.Street, row.City, row.ZipCode, country, language)));
            }

            context.Users.AddRange(children.Select(c => c.User));
            await context.SaveChangesAsync(cancellationToken);

            var childMembers = children.ConvertAll(c => (c.ParentMemberId, Member: new ClubMember(c.User.Id, request.ClubId, [MemberRole.User])));
            context.ClubMembers.AddRange(childMembers.Select(c => c.Member));
            await context.SaveChangesAsync(cancellationToken);

            await AddToFamilies(request.ClubId, childMembers.Select(c => (c.ParentMemberId, c.Member.Id)).ToList(), cancellationToken);

            var addedMemberIds = newMembers.Values.Select(m => m.Id).Concat(childMembers.Select(c => c.Member.Id)).ToList();
            if (request.Request.EnrollInActiveSeason)
                context.MemberSeasons.AddRange(addedMemberIds.Select(id => MemberSeason.Imported(id, planning.ActiveSeason!.Id)));

            await context.SaveChangesAsync(cancellationToken);

            // Counted as planned, like the preview: a count of what really happened would tell the club which addresses have an account
            return new ImportMembersResult(
                rows.Count(r => r.Status is MemberImportRowStatus.New or MemberImportRowStatus.ExistingAccount),
                rows.Count(r => r.Status == MemberImportRowStatus.NewChild),
                request.Request.EnrollInActiveSeason,
                rows.Count(r => r.IsSkipped));
        }

        /// <summary>
        /// Puts the children into the family of their parent: the family the parent is a parent of, otherwise a new one. A parent who is
        /// a child in a family (an adult child of other members) can't found one: their children stay without a family, the account
        /// still belongs to the parent. Returns the number of families created.
        /// </summary>
        private async Task<int> AddToFamilies(int clubId, List<(int ParentMemberId, int ChildMemberId)> children, CancellationToken cancellationToken)
        {
            if (children.Count == 0)
                return 0;

            var parentIds = children.Select(c => c.ParentMemberId).Distinct().ToList();
            var memberships = await context.FamilyMembers
                .Where(fm => parentIds.Contains(fm.MemberId))
                .Select(fm => new { fm.MemberId, fm.FamilyId, IsParent = fm is ParentFamilyMember })
                .ToListAsync(cancellationToken);

            var familyIds = memberships.Where(m => m.IsParent).Select(m => m.FamilyId).Distinct().ToList();
            var existingFamilies = await context.Families.Where(f => f.ClubId == clubId && familyIds.Contains(f.Id)).ToListAsync(cancellationToken);

            var created = 0;
            foreach (var group in children.GroupBy(c => c.ParentMemberId))
            {
                var childIds = group.Select(c => c.ChildMemberId).ToList();
                var membership = memberships.Where(m => m.MemberId == group.Key).OrderByDescending(m => m.IsParent).FirstOrDefault();
                if (membership is null)
                {
                    context.Families.Add(new Family(clubId, [group.Key], childIds));
                    created++;
                }
                else if (membership.IsParent && existingFamilies.FirstOrDefault(f => f.Id == membership.FamilyId) is { } family)
                    family.AddChildren(childIds);
            }

            return created;
        }

        private User NewAccount(MemberImportPlanRow row, Country country, Language language, bool userNameTaken)
        {
            var email = row.Email!;
            // Sign-in is by email, the user name is never shown
            var userName = userNameTaken ? $"member-{Guid.NewGuid():N}" : email;
            var user = new User(userName, email, row.FirstName, row.LastName, row.Birthday!.Value, row.Gender, row.Street, row.City, row.ZipCode, country, language);
            // Like UserManager.CreateAsync without a password: the member sets it with the invitation or "Forgot password"
            user.NormalizedEmail = normalizer.NormalizeEmail(user.Email);
            user.NormalizedUserName = normalizer.NormalizeName(user.UserName);
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            user.ConcurrencyStamp = Guid.NewGuid().ToString();
            user.LockoutEnabled = true;
            return user;
        }
    }
}
