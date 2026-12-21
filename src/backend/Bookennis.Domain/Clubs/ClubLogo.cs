using Bookennis.Domain.Base;

namespace Bookennis.Domain.Clubs;

/// <summary>The club's own logo (at most one), shown instead of the club's initials. Resized and re-encoded on upload.</summary>
public class ClubLogo : TenantDomainEntity, IAggregateRoot
{
    public const int MaxContentTypeLength = 50;

    private ClubLogo() { }

    public ClubLogo(int clubId, byte[] data, string contentType, DateTimeOffset now)
    {
        ClubId = clubId;
        Update(data, contentType, now);
    }

    public byte[] Data { get; private set; } = [];
    public string ContentType { get; private set; } = "";

    /// <summary>Part of the logo's url, so a new logo is loaded although browsers keep the old one.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    public void Update(byte[] data, string contentType, DateTimeOffset now)
    {
        Data = data;
        ContentType = contentType;
        UpdatedAt = now.ToUniversalTime();
    }
}
