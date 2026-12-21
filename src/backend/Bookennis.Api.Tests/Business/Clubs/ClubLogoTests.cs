using System.Text;
using Bookennis.Api.Business.ClubProfile;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Profile;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Exceptions;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Xunit;

namespace Bookennis.Api.Tests.Business.Clubs;

public class ClubLogoTests(TestFixture fixture) : TestBase(fixture)
{
    private const int ClubId = TestDataSeed.ClubId;

    [Fact]
    public async Task Upload_StoresASmallPng_KeepsFormatAndTransparency()
    {
        await SendAsync(new UploadClubLogo(ClubId, Picture(800, 400)));

        var logo = (await SendAsync(new GetClubLogo(ClubId)))!;
        logo.ContentType.Should().Be("image/png");
        using var decoded = SKBitmap.Decode(logo.Data);
        (decoded.Width, decoded.Height).Should().Be((UploadClubLogo.MaxDimension, UploadClubLogo.MaxDimension / 2));
        decoded.GetPixel(5, 5).Alpha.Should().Be(0, "the picture has a transparent background");
    }

    [Fact]
    public async Task Upload_SmallPicture_IsNotMadeBigger()
    {
        await SendAsync(new UploadClubLogo(ClubId, Picture(40, 30)));

        using var decoded = SKBitmap.Decode((await SendAsync(new GetClubLogo(ClubId)))!.Data);
        (decoded.Width, decoded.Height).Should().Be((40, 30));
    }

    [Fact]
    public async Task Upload_Again_ReplacesTheLogoAndItsUrl()
    {
        var first = await SendAsync(new UploadClubLogo(ClubId, Picture(40, 40)));
        await Task.Delay(5);
        var second = await SendAsync(new UploadClubLogo(ClubId, Picture(60, 60)));

        second.LogoUrl.Should().NotBe(first.LogoUrl, "browsers cache the picture by its url");
        Query(ctx => ctx.ClubLogos.Count()).Should().Be(1);
    }

    [Fact]
    public async Task Logo_IsInTheClubProfileTheOwnClubsAndTheClubsToJoin_UntilItIsRemoved()
    {
        (await Urls()).Should().AllBeEquivalentTo((string?)null);

        var logoUrl = (await SendAsync(new UploadClubLogo(ClubId, Picture(40, 40)))).LogoUrl;
        logoUrl.Should().StartWith($"/api/Profile/ClubLogo/{ClubId}?v=");
        (await Urls()).Should().AllBeEquivalentTo(logoUrl);

        await SendAsync(new DeleteClubLogo(ClubId));
        (await Urls()).Should().AllBeEquivalentTo((string?)null);
        (await SendAsync(new GetClubLogo(ClubId))).Should().BeNull();

        // Nothing to remove is fine too
        await SendAsync(new DeleteClubLogo(ClubId));
    }

    [Fact]
    public async Task Logo_OfAnotherClub_IsShownInTheClubsToJoin()
    {
        var otherClubId = await QueryAsync(async ctx =>
        {
            var club = new Club("Other club", new(new TimeOnly(7, 0), new TimeOnly(22, 0)), new(new TimeOnly(18, 0), new TimeOnly(20, 0)), []);
            ctx.Add(club);
            await ctx.SaveChangesAsync();
            ctx.Add(new ClubLogo(club.Id, [1, 2, 3], "image/png", DateTimeOffset.UtcNow));
            await ctx.SaveChangesAsync();
            return club.Id;
        });

        (await SendAsync(new GetClubLogo(otherClubId)))!.Data.Should().Equal(1, 2, 3);
        (await SendAsync(new GetClubLogo(ClubId))).Should().BeNull();
    }

    [Fact]
    public async Task Upload_NoUsablePicture_IsRejected()
    {
        await Rejected(File(Encoding.UTF8.GetBytes("<svg/>"), "image/svg+xml"), UploadClubLogo.ErrorCode.UnsupportedImageType);
        await Rejected(File(Encoding.UTF8.GetBytes("no picture"), "image/png"), UploadClubLogo.ErrorCode.CouldNotDecodeImage);
        await Rejected(File(new byte[5 * 1024 * 1024 + 1], "image/png"), UploadClubLogo.ErrorCode.FileTooLarge);
        Query(ctx => ctx.ClubLogos.Any()).Should().BeFalse();
    }

    private async Task Rejected(IFormFile file, UploadClubLogo.ErrorCode code)
    {
        var act = () => SendAsync(new UploadClubLogo(ClubId, file));
        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(code.ToString());
    }

    private async Task<string?[]> Urls()
    {
        return
        [
            (await SendAsync(new GetClubProfile(TestDataSeed.UserId))).LogoUrl,
            (await SendAsync(new GetUserProfile(TestDataSeed.UserId))).Clubs.Single(c => c.Id == ClubId).LogoUrl,
            (await SendAsync(new GetAvailableClubs())).Clubs.Single(c => c.Id == ClubId).LogoUrl,
        ];
    }

    /// <summary>A dot on a transparent background.</summary>
    private static IFormFile Picture(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = SKColors.Green };
            canvas.DrawCircle(width / 2f, height / 2f, Math.Min(width, height) / 4f, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return File(png.ToArray(), "image/png");
    }

    private static IFormFile File(byte[] data, string contentType)
        => new FormFile(new MemoryStream(data), 0, data.Length, "file", "logo") { Headers = new HeaderDictionary(), ContentType = contentType };
}
