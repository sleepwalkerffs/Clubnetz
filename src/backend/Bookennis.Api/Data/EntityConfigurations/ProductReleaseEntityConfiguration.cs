using Bookennis.Domain.WhatsNew;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bookennis.Api.Data.EntityConfigurations;

public class ProductReleaseEntityConfiguration : IEntityTypeConfiguration<ProductRelease>
{
    public void Configure(EntityTypeBuilder<ProductRelease> builder)
    {
        builder.Property(x => x.Version).HasMaxLength(ProductRelease.MaxVersionLength);
        builder.HasIndex(x => x.Version).IsUnique();
        builder.Ignore(x => x.IsPublished);
        builder.Ignore(x => x.IsUnreleased);
        builder.Ignore(x => x.IncludedEntries);

        builder.HasMany(x => x.Entries)
            .WithOne()
            .HasForeignKey(x => x.ReleaseId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class ProductReleaseEntryEntityConfiguration : IEntityTypeConfiguration<ProductReleaseEntry>
{
    public void Configure(EntityTypeBuilder<ProductReleaseEntry> builder)
    {
        builder.ToTable("ProductReleaseEntries");
        builder.Property(x => x.Key).HasMaxLength(ProductReleaseEntry.MaxKeyLength);
        // An entry moves from "unreleased" to its version, so its key is unique over all releases
        builder.HasIndex(x => x.Key).IsUnique();
        builder.Property(x => x.Permissions).HasMaxLength(ProductReleaseEntry.MaxPermissionsLength);
        builder.Property(x => x.Module).HasMaxLength(ProductReleaseEntry.MaxModuleLength);
        builder.Property(x => x.Link).HasMaxLength(ProductReleaseEntry.MaxLinkLength);
        builder.Property(x => x.TitleEn).HasMaxLength(ProductReleaseEntry.MaxTitleLength);
        builder.Property(x => x.TitleDe).HasMaxLength(ProductReleaseEntry.MaxTitleLength);
        builder.Property(x => x.TextEn).HasMaxLength(ProductReleaseEntry.MaxTextLength);
        builder.Property(x => x.TextDe).HasMaxLength(ProductReleaseEntry.MaxTextLength);
    }
}
