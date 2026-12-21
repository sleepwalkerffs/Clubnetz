using Bookennis.Domain.Bookings;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Members;
using Bookennis.Domain.Teams;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bookennis.Api.Data.EntityConfigurations;

public class TeamEntityConfiguration : IEntityTypeConfiguration<Team>
{
    public void Configure(EntityTypeBuilder<Team> builder)
    {
        builder.ConfigureTenantRelation();

        builder.HasOne<Season>()
               .WithMany()
               .HasForeignKey(x => x.SeasonId)
               .OnDelete(DeleteBehavior.Cascade);

        // The captain is a member of the team: when the member is deleted the team has no captain
        builder.HasOne<Member>()
               .WithMany()
               .HasForeignKey(x => x.CaptainMemberId)
               .OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(x => x.Members)
               .WithOne(x => x.Team)
               .HasForeignKey(x => x.TeamId)
               .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Members).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(x => x.PracticeWindows)
               .WithOne(x => x.Team)
               .HasForeignKey(x => x.TeamId)
               .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.PracticeWindows).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Property(x => x.Name).HasMaxLength(Team.MaxNameLength);

        builder.HasIndex(x => new { x.ClubId, x.SeasonId, x.SortOrder });
        builder.HasIndex(x => x.CaptainMemberId);
    }
}

public class TeamMemberEntityConfiguration : IEntityTypeConfiguration<TeamMember>
{
    public void Configure(EntityTypeBuilder<TeamMember> builder)
    {
        builder.HasOne<Member>()
               .WithMany()
               .HasForeignKey(x => x.MemberId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.TeamId, x.MemberId }).IsUnique();
        // "My teams"
        builder.HasIndex(x => x.MemberId);
    }
}

public class TeamPracticeWindowEntityConfiguration : IEntityTypeConfiguration<TeamPracticeWindow>
{
    public void Configure(EntityTypeBuilder<TeamPracticeWindow> builder)
    {
        // A play mode in use by practice time is not deleted (DeletePlayMode checks it); NO ACTION still lets a whole club be deleted
        builder.HasOne<PlayMode>()
               .WithMany()
               .HasForeignKey(x => x.PlayModeId)
               .OnDelete(DeleteBehavior.NoAction);

        builder.Property(x => x.CourtIds).HasDefaultValueSql("'{}'::integer[]");
    }
}

public class TeamMatchEntityConfiguration : IEntityTypeConfiguration<TeamMatch>
{
    public void Configure(EntityTypeBuilder<TeamMatch> builder)
    {
        builder.ConfigureTenantRelation();

        // Upcoming matches are cancelled with their courts before a team is deleted (DeleteTeam); past ones go with the team, their bookings
        // stay as normal bookings for the statistics (Booking.TeamMatchId and Booking.TeamId are set null)
        builder.HasOne<Team>()
               .WithMany()
               .HasForeignKey(x => x.TeamId)
               .OnDelete(DeleteBehavior.Cascade);

        // A play mode with bookings is not deleted (DeletePlayMode); the platform admin's delete leaves the match without one
        builder.HasOne<PlayMode>()
               .WithMany()
               .HasForeignKey(x => x.PlayModeId)
               .OnDelete(DeleteBehavior.SetNull);

        builder.Property(x => x.Opponent).HasMaxLength(TeamMatch.MaxOpponentLength);
        builder.Property(x => x.Round).HasMaxLength(TeamMatch.MaxRoundLength);
        builder.Property(x => x.Location).HasMaxLength(TeamMatch.MaxLocationLength);
        builder.Property(x => x.Comment).HasMaxLength(TeamMatch.MaxCommentLength);
        builder.Property(x => x.CourtIds).HasDefaultValueSql("'{}'::integer[]");
        // Read with the match only, never queried: one jsonb value
        builder.Property(x => x.CourtTimes).AsJsonList().HasDefaultValueSql("'[]'::jsonb");

        builder.HasMany(x => x.Availabilities)
               .WithOne(x => x.TeamMatch)
               .HasForeignKey(x => x.TeamMatchId)
               .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Availabilities).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(x => x.Lineup)
               .WithOne(x => x.TeamMatch)
               .HasForeignKey(x => x.TeamMatchId)
               .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Lineup).UsePropertyAccessMode(PropertyAccessMode.Field);

        // The matches of a week in the club, the matches of a team
        builder.HasIndex(x => new { x.ClubId, x.StartsAt });
        builder.HasIndex(x => new { x.TeamId, x.StartsAt });
    }
}

public class TeamMatchAvailabilityEntityConfiguration : IEntityTypeConfiguration<TeamMatchAvailability>
{
    public void Configure(EntityTypeBuilder<TeamMatchAvailability> builder)
    {
        builder.HasOne<Member>()
               .WithMany()
               .HasForeignKey(x => x.MemberId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.TeamMatchId, x.MemberId }).IsUnique();
        builder.HasIndex(x => x.MemberId);
    }
}

public class TeamMatchLineupEntryEntityConfiguration : IEntityTypeConfiguration<TeamMatchLineupEntry>
{
    public void Configure(EntityTypeBuilder<TeamMatchLineupEntry> builder)
    {
        builder.HasOne<Member>()
               .WithMany()
               .HasForeignKey(x => x.MemberId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.TeamMatchId, x.MemberId }).IsUnique();
        builder.HasIndex(x => x.MemberId);
    }
}
