using Bookennis.Api.Data;
using Bookennis.Domain.Support;
using Bookennis.Shared.Controller.Admin.Support;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;
using SharedType = Bookennis.Shared.Controller.Support.SupportRequestType;

namespace Bookennis.Api.Business.Admin;

/// <summary>
/// The support requests of all clubs (<see cref="Support.ContactSupport"/>) for the platform administrators: open ones or done ones, newest
/// first, at most <see cref="MaxRequests"/>.
/// </summary>
public record GetAdminSupportRequests(SupportRequestFilter Filter) : IQuery<AdminSupportRequestList>
{
    public const int MaxRequests = 200;

    public class Handler(AppDbContext context) : IRequestHandler<GetAdminSupportRequests, AdminSupportRequestList>
    {
        public async Task<AdminSupportRequestList> Handle(GetAdminSupportRequests request, CancellationToken cancellationToken)
        {
            // Admin routes have no club, so no tenant filter; the filters are ignored to be sure all clubs are listed
            var all = context.SupportRequests.IgnoreQueryFilters();
            var filtered = request.Filter switch
            {
                SupportRequestFilter.Open => all.Where(r => r.DoneAt == null),
                SupportRequestFilter.Done => all.Where(r => r.DoneAt != null),
                _ => all,
            };

            var requests = await (
                from supportRequest in filtered
                join club in context.Clubs.IgnoreQueryFilters() on supportRequest.ClubId equals club.Id
                join user in context.Users on supportRequest.UserId equals user.Id
                orderby supportRequest.Id descending
                select new AdminSupportRequestItem(
                    supportRequest.Id,
                    supportRequest.Metadata.Created,
                    (SharedType)supportRequest.Type,
                    supportRequest.Subject,
                    club.Id,
                    club.Name,
                    user.Id,
                    (user.FirstName + " " + user.LastName).Trim(),
                    user.Email,
                    supportRequest.DoneAt)
            ).Take(MaxRequests).ToListAsync(cancellationToken);

            var openCount = await all.CountAsync(r => r.DoneAt == null, cancellationToken);
            var doneCount = await all.CountAsync(r => r.DoneAt != null, cancellationToken);
            return new AdminSupportRequestList(requests, openCount, doneCount);
        }
    }
}

/// <summary>One support request with its message and context.</summary>
public record GetAdminSupportRequest(int Id) : IQuery<AdminSupportRequestDetail>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetAdminSupportRequest, AdminSupportRequestDetail>
    {
        public async Task<AdminSupportRequestDetail> Handle(GetAdminSupportRequest request, CancellationToken cancellationToken)
            => await (
                   from supportRequest in context.SupportRequests.IgnoreQueryFilters()
                   join club in context.Clubs.IgnoreQueryFilters() on supportRequest.ClubId equals club.Id
                   join user in context.Users on supportRequest.UserId equals user.Id
                   join doneBy in context.Users on supportRequest.DoneByUserId equals doneBy.Id into doneByUsers
                   from doneBy in doneByUsers.DefaultIfEmpty()
                   where supportRequest.Id == request.Id
                   select new AdminSupportRequestDetail(
                       supportRequest.Id,
                       supportRequest.Metadata.Created,
                       (SharedType)supportRequest.Type,
                       supportRequest.Subject,
                       supportRequest.Message,
                       club.Id,
                       club.Name,
                       user.Id,
                       (user.FirstName + " " + user.LastName).Trim(),
                       user.Email,
                       supportRequest.Page,
                       supportRequest.Browser,
                       supportRequest.AppVersion,
                       supportRequest.DoneAt,
                       doneBy == null ? null : (doneBy.FirstName + " " + doneBy.LastName).Trim())
               ).SingleOrDefaultAsync(cancellationToken)
               ?? throw new EntityNotFoundException(typeof(SupportRequest), request.Id);
    }
}

/// <summary>A platform administrator marks a support request as done, or opens it again.</summary>
public record SetAdminSupportRequestDone(int Id, int UserId, bool Done) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<SetAdminSupportRequestDone>
    {
        public async Task<Unit> Handle(SetAdminSupportRequestDone request, CancellationToken cancellationToken)
        {
            var supportRequest = await context.SupportRequests.IgnoreQueryFilters().SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken)
                                 ?? throw new EntityNotFoundException(typeof(SupportRequest), request.Id);
            if (request.Done)
                supportRequest.MarkDone(request.UserId, DateTime.UtcNow);
            else
                supportRequest.Reopen();
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}
