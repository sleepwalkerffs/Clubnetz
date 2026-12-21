using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Utils;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Exceptions;
using Bookennis.Shared.Controller.Club;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace Bookennis.Api.Business.Clubs;

public static class ClubLogoUrl
{
    /// <summary>The url of the club's logo, <c>null</c> without one. It changes with every upload, so the picture can be cached.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(updatedAt))]
    public static string? For(int clubId, DateTimeOffset? updatedAt)
        => updatedAt is null ? null : $"/api/Profile/ClubLogo/{clubId}?v={updatedAt.Value.ToUnixTimeMilliseconds()}";

    public static async Task<string?> GetClubLogoUrl(this AppDbContext context, int clubId, CancellationToken cancellationToken)
        => For(clubId, await context.ClubLogos.IgnoreQueryFilters().Where(l => l.ClubId == clubId).Select(l => (DateTimeOffset?)l.UpdatedAt).FirstOrDefaultAsync(cancellationToken));
}

/// <summary>
/// The logo of any club that has one. Every signed-in user may see it: the clubs to join are listed with name and logo, before the user is a member.
/// </summary>
public record GetClubLogo(int ClubId) : IQuery<GetClubLogo.Result?>
{
    public record Result(byte[] Data, string ContentType);

    public class Handler(AppDbContext context) : IRequestHandler<GetClubLogo, Result?>
    {
        public Task<Result?> Handle(GetClubLogo request, CancellationToken cancellationToken)
            => context.ClubLogos
                .IgnoreQueryFilters()
                .Where(l => l.ClubId == request.ClubId)
                .Select(l => new Result(l.Data, l.ContentType))
                .FirstOrDefaultAsync(cancellationToken);
    }
}

/// <summary>Sets the club's logo. It is stored as PNG, so a transparent background stays transparent.</summary>
public record UploadClubLogo(int ClubId, IFormFile File) : ICommand<UploadClubLogoResult>
{
    public enum ErrorCode
    {
        UnsupportedImageType = 0,
        FileTooLarge = 1,
        CouldNotDecodeImage = 2
    }

    private static readonly HashSet<string> AllowedContentTypes = ["image/jpeg", "image/png", "image/webp", "image/gif"];
    private const int MaxFileSizeBytes = 5 * 1024 * 1024;
    public const int MaxDimension = 256;

    public class Handler(AppDbContext context) : IRequestHandler<UploadClubLogo, UploadClubLogoResult>
    {
        public async Task<UploadClubLogoResult> Handle(UploadClubLogo request, CancellationToken cancellationToken)
        {
            if (!AllowedContentTypes.Contains(request.File.ContentType))
                throw new PreconditionException(ErrorCode.UnsupportedImageType, "Unsupported image type. Allowed: JPEG, PNG, WebP, GIF.");

            if (request.File.Length > MaxFileSizeBytes)
                throw new PreconditionException(ErrorCode.FileTooLarge, "File is too large. Maximum allowed size is 5 MB.");

            await using var inputStream = request.File.OpenReadStream();
            using var ms = new MemoryStream();
            await inputStream.CopyToAsync(ms, cancellationToken);

            using var original = UploadedImage.Decode(ms.ToArray())
                ?? throw new PreconditionException(ErrorCode.CouldNotDecodeImage, "Could not decode the uploaded image.");

            var scale = Math.Min(1d, (double)MaxDimension / Math.Max(original.Width, original.Height));
            var size = new SKImageInfo(Math.Max(1, (int)Math.Round(original.Width * scale)), Math.Max(1, (int)Math.Round(original.Height * scale)));
            using var resized = original.Resize(size, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
                ?? throw new PreconditionException(ErrorCode.CouldNotDecodeImage, "Could not decode the uploaded image.");
            using var image = SKImage.FromBitmap(resized);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            var data = encoded.ToArray();

            var logo = await context.ClubLogos.FirstOrDefaultAsync(l => l.ClubId == request.ClubId, cancellationToken);
            if (logo is null)
            {
                logo = new ClubLogo(request.ClubId, data, "image/png", DateTimeOffset.UtcNow);
                context.ClubLogos.Add(logo);
            }
            else
            {
                logo.Update(data, "image/png", DateTimeOffset.UtcNow);
            }

            await context.SaveChangesAsync(cancellationToken);
            return new UploadClubLogoResult(ClubLogoUrl.For(request.ClubId, logo.UpdatedAt));
        }
    }
}

/// <summary>Removes the club's logo: the initials are shown again. Nothing happens without a logo.</summary>
public record DeleteClubLogo(int ClubId) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<DeleteClubLogo>
    {
        public async Task<Unit> Handle(DeleteClubLogo request, CancellationToken cancellationToken)
        {
            context.ClubLogos.RemoveRange(await context.ClubLogos.Where(l => l.ClubId == request.ClubId).ToListAsync(cancellationToken));
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}
