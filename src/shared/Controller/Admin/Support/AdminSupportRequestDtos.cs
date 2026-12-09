using Bookennis.Shared.Controller.Support;

namespace Bookennis.Shared.Controller.Admin.Support;

/// <summary>Which support requests the admin list shows.</summary>
public enum SupportRequestFilter
{
    Open = 0,
    Done = 1,
    All = 2,
}

/// <summary>The support requests of all clubs for the platform administrators (<c>GET api/Admin/SupportRequests</c>), newest first.</summary>
public record AdminSupportRequestList(List<AdminSupportRequestItem> Requests, int OpenCount, int DoneCount);

public record AdminSupportRequestItem(
    int Id,
    DateTime Created,
    SupportRequestType Type,
    string Subject,
    int ClubId,
    string ClubName,
    int UserId,
    string SenderName,
    string? SenderEmail,
    DateTime? DoneAt);

/// <summary>One support request with its message and context (<c>GET api/Admin/SupportRequests/{id}</c>).</summary>
public record AdminSupportRequestDetail(
    int Id,
    DateTime Created,
    SupportRequestType Type,
    string Subject,
    string Message,
    int ClubId,
    string ClubName,
    int UserId,
    string SenderName,
    string? SenderEmail,
    string? Page,
    string? Browser,
    string? AppVersion,
    DateTime? DoneAt,
    string? DoneByName);
