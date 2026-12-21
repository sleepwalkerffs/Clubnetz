using Bookennis.Domain.Clubs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bookennis.Api.Data.EntityConfigurations;

public class ClubLogoEntityConfiguration : IEntityTypeConfiguration<ClubLogo>
{
    public void Configure(EntityTypeBuilder<ClubLogo> builder)
    {
        builder.ConfigureTenantRelation();

        builder.Property(x => x.ContentType).HasMaxLength(ClubLogo.MaxContentTypeLength);

        builder.HasIndex(x => x.ClubId).IsUnique();
    }
}
