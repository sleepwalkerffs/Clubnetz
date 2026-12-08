using Bookennis.Domain.Clubs;
using Bookennis.Domain.Support;
using Bookennis.Domain.User;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bookennis.Api.Data.EntityConfigurations;

public class SupportRequestEntityConfiguration : IEntityTypeConfiguration<SupportRequest>
{
    public void Configure(EntityTypeBuilder<SupportRequest> builder)
    {
        builder.Property(x => x.Subject).HasMaxLength(SupportRequest.MaxSubjectLength);
        builder.Property(x => x.Message).HasMaxLength(SupportRequest.MaxMessageLength);
        builder.Property(x => x.Page).HasMaxLength(SupportRequest.MaxContextLength);
        builder.Property(x => x.Browser).HasMaxLength(SupportRequest.MaxContextLength);
        builder.Property(x => x.AppVersion).HasMaxLength(SupportRequest.MaxContextLength);
        builder.Ignore(x => x.IsDone);

        // The admin list shows the open requests first, newest first
        builder.HasIndex(x => new { x.DoneAt, x.Id });

        builder.HasOne<Club>()
            .WithMany()
            .HasForeignKey(x => x.ClubId)
            .OnDelete(DeleteBehavior.Cascade);

        // A request holds what a person wrote: it is gone with their account
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.DoneByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
