using System.Net;
using Bookennis.Domain.Courts;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Security;

/// <summary>
/// Deleting a court: only the admin of the club, only a court of the own club, and never a court that has bookings
/// (the foreign keys would take the bookings with it).
/// </summary>
[Collection(ApiSecurityTestGroup.Name)]
public class CourtDeleteSecurityTests(ApiSecurityFixture app)
{
    private async Task<ApiResponse> Delete(string url, SeededUser user)
    {
        var cookie = await app.Login(user);
        return await app.Send(HttpMethod.Delete, url, configure: request => request.Headers.TryAddWithoutValidation("Cookie", cookie));
    }

    private static string CourtUrl(SeededClub club, int courtId) => $"/api/Clubs/{club.Id}/Courts/{courtId}";

    [Fact]
    public async Task MemberWithoutAdminRole_CannotDeleteACourt()
    {
        var courtId = await AddUnusedCourt(app.ClubA);
        try
        {
            var response = await Delete(CourtUrl(app.ClubA, courtId), app.MemberOfA);

            response.Status.Should().Be(HttpStatusCode.Forbidden);
            (await CourtExists(courtId)).Should().BeTrue();
        }
        finally
        {
            await RemoveCourt(courtId);
        }
    }

    [Fact]
    public async Task AdminOfAnotherClub_CannotDeleteACourtOfThisClub()
    {
        var courtId = await AddUnusedCourt(app.ClubA);
        try
        {
            var throughOtherClub = await Delete(CourtUrl(app.ClubA, courtId), app.ClubB.Admin);
            var throughOwnClub = await Delete(CourtUrl(app.ClubB, courtId), app.ClubB.Admin);

            throughOtherClub.Status.Should().Be(HttpStatusCode.Forbidden);
            throughOwnClub.Status.Should().Be(HttpStatusCode.NotFound);
            (await CourtExists(courtId)).Should().BeTrue();
        }
        finally
        {
            await RemoveCourt(courtId);
        }
    }

    [Fact]
    public async Task Admin_CannotDeleteACourtWithBookings()
    {
        var before = await app.Fingerprint(app.ClubA);

        var response = await Delete(CourtUrl(app.ClubA, app.ClubA.CourtId), app.ClubA.Admin);

        response.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        response.Body.Should().Contain(nameof(Court.ErrorCode.CourtHasBookings));
        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task Admin_DeletesAnUnusedCourtOfTheOwnClub()
    {
        var courtId = await AddUnusedCourt(app.ClubA);
        try
        {
            var response = await Delete(CourtUrl(app.ClubA, courtId), app.ClubA.Admin);

            response.Status.Should().Be(HttpStatusCode.OK);
            (await CourtExists(courtId)).Should().BeFalse();
        }
        finally
        {
            await RemoveCourt(courtId);
        }
    }

    private Task<int> AddUnusedCourt(SeededClub club) => app.Db(async context =>
    {
        var court = new Court(club.Id, $"Spare {Guid.NewGuid():N}", "S", 98);
        context.Courts.Add(court);
        await context.SaveChangesAsync();
        return court.Id;
    });

    private Task<bool> CourtExists(int courtId) => app.Db(context => context.Courts.IgnoreQueryFilters().AnyAsync(c => c.Id == courtId));

    private Task RemoveCourt(int courtId) => app.Db(context => context.Courts.IgnoreQueryFilters().Where(c => c.Id == courtId).ExecuteDeleteAsync());
}
