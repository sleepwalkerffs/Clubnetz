using System.Text.Json;
using System.Text.Json.Serialization;
using Bookennis.Domain.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bookennis.Api.Data.EntityConfigurations;

internal static class BillingJson
{
    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>A list stored as one jsonb value, compared by its JSON.</summary>
    internal static PropertyBuilder<List<T>> AsJsonList<T>(this PropertyBuilder<List<T>> property)
        => property
           .HasColumnType("jsonb")
           .HasConversion(
               list => JsonSerializer.Serialize(list, Options),
               json => JsonSerializer.Deserialize<List<T>>(json, Options) ?? new List<T>(),
               new ValueComparer<List<T>>(
                   (a, b) => JsonSerializer.Serialize(a, Options) == JsonSerializer.Serialize(b, Options),
                   list => JsonSerializer.Serialize(list, Options).GetHashCode(),
                   list => JsonSerializer.Deserialize<List<T>>(JsonSerializer.Serialize(list, Options), Options)!));
}

public class ClubModuleGrantEntityConfiguration : IEntityTypeConfiguration<ClubModuleGrant>
{
    public void Configure(EntityTypeBuilder<ClubModuleGrant> builder)
    {
        builder.ConfigureTenantRelation();
        builder.Property(x => x.Note).HasMaxLength(ClubModuleGrant.MaxNoteLength);
        builder.HasIndex(x => new { x.ClubId, x.Module });
        builder.HasOne<ClubSubscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.SetNull);
    }
}

public class BillingPriceListEntityConfiguration : IEntityTypeConfiguration<BillingPriceList>
{
    public void Configure(EntityTypeBuilder<BillingPriceList> builder)
    {
        builder.HasIndex(x => x.ValidFrom).IsUnique();
        builder.Property(x => x.Currency).HasMaxLength(3);
        builder.Property(x => x.CourtTiers).AsJsonList();
        builder.Property(x => x.ModulePrices).AsJsonList();
        builder.Property(x => x.Packages).AsJsonList();
    }
}

public class ClubSubscriptionEntityConfiguration : IEntityTypeConfiguration<ClubSubscription>
{
    public void Configure(EntityTypeBuilder<ClubSubscription> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasIndex(x => x.ClubId).IsUnique();
        builder.HasOne<BillingPriceList>().WithMany().HasForeignKey(x => x.PriceListId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(x => x.Modules).AsJsonList();
        builder.Property(x => x.StripeCustomerId).HasMaxLength(ClubBillingInvoice.MaxStripeIdLength);
        builder.HasIndex(x => x.StripeCustomerId).IsUnique();
        builder.OwnsOne(x => x.Contact, contact =>
        {
            contact.Property(c => c.Name).HasMaxLength(BillingContact.MaxLength);
            contact.Property(c => c.Email).HasMaxLength(BillingContact.MaxLength);
            contact.Property(c => c.Street).HasMaxLength(BillingContact.MaxLength);
            contact.Property(c => c.ZipCode).HasMaxLength(BillingContact.MaxLength);
            contact.Property(c => c.City).HasMaxLength(BillingContact.MaxLength);
            contact.Property(c => c.CountryCode).HasMaxLength(2);
            contact.Property(c => c.VatId).HasMaxLength(BillingContact.MaxLength);
        });
        builder.Navigation(x => x.Contact).IsRequired();
    }
}

public class ClubBillingInvoiceEntityConfiguration : IEntityTypeConfiguration<ClubBillingInvoice>
{
    public void Configure(EntityTypeBuilder<ClubBillingInvoice> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasOne<ClubSubscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<BillingPriceList>().WithMany().HasForeignKey(x => x.PriceListId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(x => x.Lines).AsJsonList();
        builder.Property(x => x.Currency).HasMaxLength(3);
        builder.Property(x => x.StripeInvoiceId).HasMaxLength(ClubBillingInvoice.MaxStripeIdLength);
        builder.Property(x => x.Number).HasMaxLength(ClubBillingInvoice.MaxStripeIdLength);
        builder.Property(x => x.HostedUrl).HasMaxLength(ClubBillingInvoice.MaxUrlLength);
        builder.Property(x => x.PdfUrl).HasMaxLength(ClubBillingInvoice.MaxUrlLength);
        builder.HasIndex(x => x.StripeInvoiceId).IsUnique();
        builder.HasIndex(x => new { x.ClubId, x.Year });
    }
}

public class ClubUsageSnapshotEntityConfiguration : IEntityTypeConfiguration<ClubUsageSnapshot>
{
    public void Configure(EntityTypeBuilder<ClubUsageSnapshot> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasIndex(x => new { x.ClubId, x.Day }).IsUnique();
    }
}
