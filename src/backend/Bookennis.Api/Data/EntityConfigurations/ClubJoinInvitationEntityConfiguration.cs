using Bookennis.Domain.Clubs;
using Bookennis.Domain.Members.Import;
using Bookennis.Domain.User;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bookennis.Api.Data.EntityConfigurations;

public class ClubJoinInvitationEntityConfiguration : IEntityTypeConfiguration<ClubJoinInvitation>
{
    public void Configure(EntityTypeBuilder<ClubJoinInvitation> builder)
    {
        // One open invitation per person and club: importing the person again keeps it
        builder.HasIndex(x => new { x.ClubId, x.UserId }).IsUnique();
        builder.HasIndex(x => x.UserId);

        builder.HasOne<Club>()
            .WithMany()
            .HasForeignKey(x => x.ClubId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
