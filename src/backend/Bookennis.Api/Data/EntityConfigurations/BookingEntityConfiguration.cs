using Bookennis.Domain.Bookings;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bookennis.Api.Data.EntityConfigurations;

public class BookingEntityConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        builder.ConfigureTenantRelation();
        builder.OwnsDateTimeOffsetInterval(n => n.Interval);

        // A deleted team takes its upcoming practices with it (DeleteTeam), the past ones stay as normal bookings for the statistics
        builder.HasOne<Bookennis.Domain.Teams.Team>()
               .WithMany()
               .HasForeignKey(x => x.TeamId)
               .OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(x => x.TeamId);
        builder.Ignore(x => x.IsTeamPractice);

        // The courts of a team match; a match is only deleted when it has not started (its bookings are removed with it) or with its team
        builder.HasOne<Bookennis.Domain.Teams.TeamMatch>()
               .WithMany()
               .HasForeignKey(x => x.TeamMatchId)
               .OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(x => x.TeamMatchId);
        builder.Ignore(x => x.IsTeamMatch);

        builder.HasOne<PlayMode>()
               .WithMany()
               .HasForeignKey(n => n.PlayModeId);

        builder.HasOne<Court>()
               .WithMany()
               .HasForeignKey(n => n.CourtId);

        builder.HasOne(n => n.RecurringBookingSeries)
               .WithMany()
               .HasForeignKey(n => n.RecurringBookingSeriesId)
               .OnDelete(DeleteBehavior.SetNull);
    }
}
