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
