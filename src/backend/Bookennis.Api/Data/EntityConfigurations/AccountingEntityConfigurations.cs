using System.Text.Json;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Members;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Bookennis.Api.Data.EntityConfigurations;

public class AccountingSettingsEntityConfiguration : IEntityTypeConfiguration<AccountingSettings>
{
    public void Configure(EntityTypeBuilder<AccountingSettings> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasIndex(x => x.ClubId).IsUnique();

        // The money accounts of the automatic entries
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.OnlineMoneyAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.BankMoneyAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.CashMoneyAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.CardMoneyAccountId).OnDelete(DeleteBehavior.NoAction);

        // Lists the club edits as a whole
        builder.Property(x => x.TaxLimits).HasColumnType("jsonb").HasConversion(new JsonConverter<List<TaxLimit>?>(), new JsonComparer<List<TaxLimit>?>());
        builder.Property(x => x.TaxLimitValues).HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb")
               .HasConversion(new JsonConverter<List<TaxLimitValue>>(), new JsonComparer<List<TaxLimitValue>>());
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed class JsonConverter<T>() : ValueConverter<T, string>(
        value => JsonSerializer.Serialize(value, JsonOptions),
        json => JsonSerializer.Deserialize<T>(json, JsonOptions)!);

    /// <summary>The lists are replaced, never changed in place: comparing their JSON finds every change.</summary>
    private sealed class JsonComparer<T>() : ValueComparer<T>(
        (a, b) => JsonSerializer.Serialize(a, JsonOptions) == JsonSerializer.Serialize(b, JsonOptions),
        value => JsonSerializer.Serialize(value, JsonOptions).GetHashCode(StringComparison.Ordinal),
        value => value);
}

public class ExpenseClaimEntityConfiguration : IEntityTypeConfiguration<ExpenseClaim>
{
    public void Configure(EntityTypeBuilder<ExpenseClaim> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasOne<AccountingEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.NoAction);

        // The club's record: the name stays when the member leaves
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.DecidedByMemberId).OnDelete(DeleteBehavior.SetNull);

        builder.Property(x => x.MemberName).HasMaxLength(ExpenseClaim.MaxMemberNameLength);
        builder.Property(x => x.Purpose).HasMaxLength(ExpenseClaim.MaxPurposeLength);
        builder.Property(x => x.Iban).HasMaxLength(34);
        builder.Property(x => x.Note).HasMaxLength(ExpenseClaim.MaxNoteLength);
        builder.Ignore(x => x.IsOpenForMember);
        builder.Ignore(x => x.IsOpenForTreasurer);

        builder.HasIndex(x => new { x.ClubId, x.Status });
        builder.HasIndex(x => x.EntryId).IsUnique().HasFilter("\"EntryId\" IS NOT NULL");
    }
}

public class BudgetLineEntityConfiguration : IEntityTypeConfiguration<BudgetLine>
{
    public void Configure(EntityTypeBuilder<BudgetLine> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasOne<FiscalYear>().WithMany().HasForeignKey(x => x.FiscalYearId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AccountingCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CostCenter>().WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => new { x.FiscalYearId, x.CategoryId, x.CostCenterId }).IsUnique().AreNullsDistinct(false);
    }
}

public class DonationSettingsEntityConfiguration : IEntityTypeConfiguration<DonationSettings>
{
    public void Configure(EntityTypeBuilder<DonationSettings> builder)
    {
        builder.ConfigureTenantRelation();
        builder.Property(x => x.Address).HasMaxLength(DonationSettings.MaxAddressLength);
        builder.Property(x => x.Place).HasMaxLength(DonationSettings.MaxTextLength);
        builder.Property(x => x.TaxOffice).HasMaxLength(DonationSettings.MaxTextLength);
        builder.Property(x => x.TaxNumber).HasMaxLength(DonationSettings.MaxTextLength);
        builder.Property(x => x.AssessmentPeriod).HasMaxLength(DonationSettings.MaxTextLength);
        builder.Property(x => x.Purposes).HasMaxLength(DonationSettings.MaxPurposesLength);
        builder.Ignore(x => x.ValidUntil);
        builder.HasIndex(x => x.ClubId).IsUnique();
    }
}

public class DonationCertificateEntityConfiguration : IEntityTypeConfiguration<DonationCertificate>
{
    public void Configure(EntityTypeBuilder<DonationCertificate> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasOne<AccountingEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.DonorMemberId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.IssuedByMemberId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(x => x.Content)
               .WithOne()
               .HasForeignKey<DonationCertificateContent>(x => x.DonationCertificateId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.Property(x => x.DonorName).HasMaxLength(DonationCertificate.MaxDonorNameLength);
        builder.Property(x => x.DonorAddress).HasMaxLength(DonationCertificate.MaxDonorAddressLength);
        builder.Ignore(x => x.Number);
        builder.Ignore(x => x.IsActive);

        builder.HasIndex(x => new { x.ClubId, x.Year, x.Sequence }).IsUnique();
        // One valid certificate per donation: a second one would certify the same money twice
        builder.HasIndex(x => x.EntryId).IsUnique().HasFilter("\"CancelledAt\" IS NULL");
    }
}

public class DonationCertificateContentEntityConfiguration : IEntityTypeConfiguration<DonationCertificateContent>
{
    public void Configure(EntityTypeBuilder<DonationCertificateContent> builder)
    {
        builder.ToTable("DonationCertificateContents");
        builder.HasKey(x => x.DonationCertificateId);
    }
}

public class FiscalYearEntityConfiguration : IEntityTypeConfiguration<FiscalYear>
{
    public void Configure(EntityTypeBuilder<FiscalYear> builder)
    {
        builder.ConfigureTenantRelation();

        // The records of the club: they stay without the person when the member leaves
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.ClosedByMemberId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.AuditedByMemberId).OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(x => x.OpeningBalances)
               .WithOne()
               .HasForeignKey(x => x.FiscalYearId)
               .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.OpeningBalances).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Property(x => x.AuditComment).HasMaxLength(FiscalYear.MaxAuditCommentLength);
        builder.Ignore(x => x.IsOpen);
        builder.Ignore(x => x.Label);

        builder.HasIndex(x => new { x.ClubId, x.StartDate }).IsUnique();
    }
}

public class FiscalYearOpeningBalanceEntityConfiguration : IEntityTypeConfiguration<FiscalYearOpeningBalance>
{
    public void Configure(EntityTypeBuilder<FiscalYearOpeningBalance> builder)
    {
        builder.ToTable("FiscalYearOpeningBalances");
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.MoneyAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => new { x.FiscalYearId, x.MoneyAccountId }).IsUnique();
    }
}

public class MoneyAccountEntityConfiguration : IEntityTypeConfiguration<MoneyAccount>
{
    public void Configure(EntityTypeBuilder<MoneyAccount> builder)
    {
        builder.ConfigureTenantRelation();
        builder.Property(x => x.Name).HasMaxLength(MoneyAccount.MaxNameLength);
        builder.Property(x => x.Iban).HasMaxLength(34);
        builder.Property(x => x.AccountNumber).HasMaxLength(UsBankAccount.MaxLength);
        builder.Property(x => x.RoutingNumber).HasMaxLength(AbaRoutingNumber.Length);
        builder.Property(x => x.LedgerNumber).HasMaxLength(MoneyAccount.MaxLedgerNumberLength);
        builder.HasIndex(x => new { x.ClubId, x.Name }).IsUnique();
    }
}

public class AccountingCategoryEntityConfiguration : IEntityTypeConfiguration<AccountingCategory>
{
    public void Configure(EntityTypeBuilder<AccountingCategory> builder)
    {
        builder.ConfigureTenantRelation();
        builder.Property(x => x.Name).HasMaxLength(AccountingCategory.MaxNameLength);
        builder.Property(x => x.Number).HasMaxLength(AccountingCategory.MaxNumberLength);
        builder.HasIndex(x => new { x.ClubId, x.Kind, x.Name }).IsUnique();
    }
}

public class CostCenterEntityConfiguration : IEntityTypeConfiguration<CostCenter>
{
    public void Configure(EntityTypeBuilder<CostCenter> builder)
    {
        builder.ConfigureTenantRelation();
        builder.Property(x => x.Name).HasMaxLength(CostCenter.MaxNameLength);
        builder.HasIndex(x => new { x.ClubId, x.Name }).IsUnique();
    }
}

public class AccountingEntryEntityConfiguration : IEntityTypeConfiguration<AccountingEntry>
{
    public void Configure(EntityTypeBuilder<AccountingEntry> builder)
    {
        builder.ConfigureTenantRelation();

        // Entries are never deleted: what they point to can't be deleted while they use it (archive it instead).
        // NO ACTION, not RESTRICT: deleting the whole club removes everything in one statement
        builder.HasOne<FiscalYear>().WithMany().HasForeignKey(x => x.FiscalYearId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.MoneyAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.ToMoneyAccountId).OnDelete(DeleteBehavior.NoAction);

        // The club's record: the name of the counterparty stays when the member leaves
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.CounterpartyMemberId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.CancelledByMemberId).OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(x => x.Lines)
               .WithOne()
               .HasForeignKey(x => x.AccountingEntryId)
               .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(x => x.Changes)
               .WithOne()
               .HasForeignKey(x => x.AccountingEntryId)
               .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Changes).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Property(x => x.Text).HasMaxLength(AccountingEntry.MaxTextLength);
        builder.Property(x => x.CounterpartyName).HasMaxLength(AccountingEntry.MaxCounterpartyLength);
        builder.Property(x => x.CancelReason).HasMaxLength(AccountingEntry.MaxCancelReasonLength);
        builder.Ignore(x => x.IsActive);

        // The number is the receipt number of the year: never twice
        builder.HasIndex(x => new { x.FiscalYearId, x.Number }).IsUnique();
        builder.HasIndex(x => new { x.ClubId, x.Date });
    }
}

public class AccountingEntryLineEntityConfiguration : IEntityTypeConfiguration<AccountingEntryLine>
{
    public void Configure(EntityTypeBuilder<AccountingEntryLine> builder)
    {
        builder.HasOne<AccountingCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CostCenter>().WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.NoAction);
    }
}

public class AccountingEntryChangeEntityConfiguration : IEntityTypeConfiguration<AccountingEntryChange>
{
    public void Configure(EntityTypeBuilder<AccountingEntryChange> builder)
    {
        builder.ToTable("AccountingEntryChanges");
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.ByMemberId).OnDelete(DeleteBehavior.SetNull);
    }
}

public class AccountingReceiptEntityConfiguration : IEntityTypeConfiguration<AccountingReceipt>
{
    public void Configure(EntityTypeBuilder<AccountingReceipt> builder)
    {
        builder.ConfigureTenantRelation();

        builder.HasOne<AccountingEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ExpenseClaim>().WithMany().HasForeignKey(x => x.ExpenseClaimId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.UploadedByMemberId).OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(x => x.Content)
               .WithOne()
               .HasForeignKey<AccountingReceiptContent>(x => x.AccountingReceiptId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.Property(x => x.FileName).HasMaxLength(AccountingReceipt.MaxFileNameLength);
        builder.Property(x => x.ContentType).HasMaxLength(100);
        builder.Ignore(x => x.IsImage);

        builder.HasIndex(x => new { x.ClubId, x.EntryId });
    }
}

public class AccountingReceiptContentEntityConfiguration : IEntityTypeConfiguration<AccountingReceiptContent>
{
    public void Configure(EntityTypeBuilder<AccountingReceiptContent> builder)
    {
        builder.ToTable("AccountingReceiptContents");
        builder.HasKey(x => x.AccountingReceiptId);
    }
}

public class AccountingSourceSettingEntityConfiguration : IEntityTypeConfiguration<AccountingSourceSetting>
{
    public void Configure(EntityTypeBuilder<AccountingSourceSetting> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasOne<AccountingCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.NoAction);
        builder.Ignore(x => x.IsOn);
        builder.HasIndex(x => new { x.ClubId, x.Source }).IsUnique();
    }
}

public class AccountingProposalEntityConfiguration : IEntityTypeConfiguration<AccountingProposal>
{
    public void Configure(EntityTypeBuilder<AccountingProposal> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.MoneyAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.ToMoneyAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AccountingCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AccountingEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.CounterpartyMemberId).OnDelete(DeleteBehavior.SetNull);

        builder.Property(x => x.SourceKey).HasMaxLength(AccountingProposal.MaxSourceKeyLength);
        builder.Property(x => x.Text).HasMaxLength(AccountingEntry.MaxTextLength);
        builder.Property(x => x.CounterpartyName).HasMaxLength(AccountingEntry.MaxCounterpartyLength);
        builder.Property(x => x.Problem).HasMaxLength(AccountingProposal.MaxProblemLength);
        builder.Ignore(x => x.IsOpen);

        // A payment is suggested once
        builder.HasIndex(x => new { x.ClubId, x.SourceKey }).IsUnique();
        builder.HasIndex(x => new { x.ClubId, x.Status });
    }
}

public class BankStatementImportEntityConfiguration : IEntityTypeConfiguration<BankStatementImport>
{
    public void Configure(EntityTypeBuilder<BankStatementImport> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.MoneyAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.ImportedByMemberId).OnDelete(DeleteBehavior.SetNull);
        builder.Property(x => x.FileName).HasMaxLength(BankStatementImport.MaxFileNameLength);
        builder.HasIndex(x => new { x.ClubId, x.MoneyAccountId, x.ImportedAt });
    }
}

public class BankTransactionEntityConfiguration : IEntityTypeConfiguration<BankTransaction>
{
    public void Configure(EntityTypeBuilder<BankTransaction> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.MoneyAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<BankStatementImport>().WithMany().HasForeignKey(x => x.ImportId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AccountingEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.NoAction);

        builder.Property(x => x.CounterpartyName).HasMaxLength(BankTransaction.MaxNameLength);
        builder.Property(x => x.CounterpartyIban).HasMaxLength(34);
        builder.Property(x => x.Reference).HasMaxLength(BankTransaction.MaxReferenceLength);
        builder.Property(x => x.BankReference).HasMaxLength(BankTransaction.MaxBankReferenceLength);
        builder.Property(x => x.Fingerprint).HasMaxLength(BankTransaction.MaxFingerprintLength);
        builder.Ignore(x => x.IsOpen);

        // A line is imported once per money account, an entry books at most one line per money account (a transfer one on each side)
        builder.HasIndex(x => new { x.MoneyAccountId, x.Fingerprint }).IsUnique();
        builder.HasIndex(x => new { x.EntryId, x.MoneyAccountId }).IsUnique().HasFilter("\"EntryId\" IS NOT NULL");
        builder.HasIndex(x => new { x.ClubId, x.Status, x.BookingDate });
    }
}

public class BankRuleEntityConfiguration : IEntityTypeConfiguration<BankRule>
{
    public void Configure(EntityTypeBuilder<BankRule> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasOne<AccountingCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CostCenter>().WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.MoneyAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.Property(x => x.MatchText).HasMaxLength(BankRule.MaxMatchTextLength);
        builder.Property(x => x.MatchIban).HasMaxLength(34);
        builder.Property(x => x.Text).HasMaxLength(AccountingEntry.MaxTextLength);
    }
}

public class BankCsvLayoutEntityConfiguration : IEntityTypeConfiguration<BankCsvLayout>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<BankCsvLayout> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.MoneyAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.Property(x => x.Columns)
               .HasColumnType("jsonb")
               .HasConversion(
                   columns => JsonSerializer.Serialize(columns, JsonOptions),
                   json => JsonSerializer.Deserialize<CsvColumns>(json, JsonOptions) ?? new CsvColumns(),
                   new ValueComparer<CsvColumns>(
                       (a, b) => JsonSerializer.Serialize(a, JsonOptions) == JsonSerializer.Serialize(b, JsonOptions),
                       c => JsonSerializer.Serialize(c, JsonOptions).GetHashCode(StringComparison.Ordinal),
                       c => c));
        builder.HasIndex(x => x.MoneyAccountId).IsUnique();
    }
}

public class InvoiceSettingsEntityConfiguration : IEntityTypeConfiguration<InvoiceSettings>
{
    public void Configure(EntityTypeBuilder<InvoiceSettings> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.MoneyAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.Property(x => x.Address).HasMaxLength(InvoiceSettings.MaxAddressLength);
        builder.Property(x => x.ZvrNumber).HasMaxLength(InvoiceSettings.MaxZvrLength);
        builder.Property(x => x.Contact).HasMaxLength(InvoiceSettings.MaxContactLength);
        builder.Property(x => x.Bic).HasMaxLength(InvoiceSettings.MaxBicLength);
        builder.Property(x => x.NumberPrefix).HasMaxLength(InvoiceSettings.MaxPrefixLength);
        builder.Property(x => x.Footer).HasMaxLength(InvoiceSettings.MaxFooterLength);
        builder.Property(x => x.VatNumber).HasMaxLength(InvoiceSettings.MaxVatNumberLength);
        builder.HasIndex(x => x.ClubId).IsUnique();
    }
}

public class InvoiceEntityConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.ConfigureTenantRelation();
        builder.HasOne<AccountingEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.NoAction);

        // The name and address stay on the invoice when the member leaves
        builder.HasOne<Member>().WithMany().HasForeignKey(x => x.RecipientMemberId).OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(x => x.Lines)
               .WithOne()
               .HasForeignKey(x => x.InvoiceId)
               .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Property(x => x.Number).HasMaxLength(Invoice.MaxNumberLength);
        builder.Property(x => x.RecipientName).HasMaxLength(Invoice.MaxNameLength);
        builder.Property(x => x.RecipientAddress).HasMaxLength(Invoice.MaxAddressLength);
        builder.Property(x => x.RecipientEmail).HasMaxLength(Invoice.MaxEmailLength);
        builder.Property(x => x.SentTo).HasMaxLength(Invoice.MaxEmailLength);
        builder.Property(x => x.Subject).HasMaxLength(Invoice.MaxSubjectLength);
        builder.Property(x => x.Notes).HasMaxLength(Invoice.MaxNotesLength);
        builder.Property(x => x.ServicePeriod).HasMaxLength(Invoice.MaxServicePeriodLength);
        builder.Property(x => x.CancelReason).HasMaxLength(Invoice.MaxCancelReasonLength);
        builder.Ignore(x => x.IsOpen);

        // A number is given once per year, also when the invoice is cancelled later
        builder.HasIndex(x => new { x.ClubId, x.NumberYear, x.NumberSequence }).IsUnique().HasFilter("\"NumberSequence\" IS NOT NULL");
        builder.HasIndex(x => new { x.ClubId, x.Status });
        builder.HasIndex(x => x.EntryId).IsUnique().HasFilter("\"EntryId\" IS NOT NULL");
    }
}

public class InvoiceLineEntityConfiguration : IEntityTypeConfiguration<InvoiceLine>
{
    public void Configure(EntityTypeBuilder<InvoiceLine> builder)
    {
        builder.ToTable("InvoiceLines");
        builder.HasOne<AccountingCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CostCenter>().WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.NoAction);
        builder.Property(x => x.Text).HasMaxLength(InvoiceLine.MaxTextLength);
        builder.Property(x => x.Quantity).HasPrecision(9, 2);
    }
}
