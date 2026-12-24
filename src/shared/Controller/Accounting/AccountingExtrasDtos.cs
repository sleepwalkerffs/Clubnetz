using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Shared.Controller.Accounting;

// ---------- options ----------

/// <summary>What the club switched on in its accounting.</summary>
public record AccountingOptionsDto
{
    /// <summary>VAT rates on categories, entries and invoices, and the VAT report.</summary>
    public bool ChargesVat { get; init; }

    /// <summary>The treasurer lets an AI model read receipts.</summary>
    public bool ReadsReceipts { get; init; }

    /// <summary>This server can read receipts at all (it is set up for it).</summary>
    public bool CanReadReceipts { get; init; }

    /// <summary>The number of the tax adviser at DATEV.</summary>
    public int? DatevConsultantNumber { get; init; }

    /// <summary>The number of the club at its tax adviser.</summary>
    public int? DatevClientNumber { get; init; }
}

/// <summary>Body of <c>PUT Accounting/options</c>.</summary>
public record SaveAccountingOptionsModel
{
    public bool ChargesVat { get; init; }
    public bool ReadsReceipts { get; init; }
    public int? DatevConsultantNumber { get; init; }
    public int? DatevClientNumber { get; init; }
}

// ---------- tax limits ----------

/// <summary>Keep in sync with <c>Bookennis.Domain.Accounting.TaxLimitKind</c>.</summary>
public enum TaxLimitKind
{
    Custom = 0,
    AustriaHarmfulTurnover = 1,
    AustriaCanteenTurnover = 2,
    AustriaCanteenDays = 3,
    AustriaPartyHours = 4,
    AustriaProfit = 5,
    AustriaSmallBusiness = 6,
    AustriaDoubleEntry = 7,
    GermanyBusinessIncome = 20,
    GermanySportsEvents = 21,
    GermanySmallBusinessNextYear = 22,
    GermanySmallBusiness = 23,
    SwitzerlandVatTurnover = 40,
    SwitzerlandProfit = 41,
}

/// <summary>Keep in sync with <c>Bookennis.Domain.Accounting.TaxLimitMeasure</c>.</summary>
public enum TaxLimitMeasure
{
    Income = 0,
    Profit = 1,
    IncomeOrExpense = 2,
    Days = 3,
    Hours = 4,
}

/// <summary>Keep in sync with <c>Bookennis.Domain.Accounting.TaxLimitPeriod</c>.</summary>
public enum TaxLimitPeriod
{
    FiscalYear = 0,
    CalendarYear = 1,
}

/// <summary>Keep in sync with <c>Bookennis.Domain.Accounting.TaxLimitState</c>.</summary>
public enum TaxLimitState
{
    Ok = 0,
    Near = 1,
    Reached = 2,
}

/// <summary>A tax limit as the club keeps it.</summary>
public record TaxLimitModel
{
    /// <summary>Stays the same when the limit is changed. A new own limit gets a new one.</summary>
    public string Key { get; init; } = "";

    public TaxLimitKind Kind { get; init; }

    /// <summary>Only for <see cref="TaxLimitKind.Custom"/>, the others are named by the app.</summary>
    public string? Name { get; init; }

    /// <summary>Cents, or days/hours.</summary>
    public long Limit { get; init; }

    public int WarnPercent { get; init; } = 80;
    public TaxLimitMeasure Measure { get; init; }
    public TaxLimitPeriod Period { get; init; }
    public bool IsActive { get; init; } = true;

    /// <summary>The categories that count: all of these spheres and <see cref="CategoryIds"/>.</summary>
    public List<TaxSphere> Spheres { get; init; } = [];

    public List<int> CategoryIds { get; init; } = [];

    /// <summary>2: only matters when it is passed two years in a row.</summary>
    public int ConsecutiveYears { get; init; } = 1;
}

/// <summary>A tax limit with where the club stands.</summary>
public record TaxLimitDto : TaxLimitModel
{
    /// <summary>Cents, days or hours in the period.</summary>
    public required long Value { get; init; }

    /// <summary>The year before, for a limit that counts two years in a row.</summary>
    public long? PreviousValue { get; init; }

    /// <summary>"2026" or "2025/26".</summary>
    public required string PeriodLabel { get; init; }

    /// <summary>The calendar year days and hours are entered for.</summary>
    public required int ValueYear { get; init; }

    public required TaxLimitState State { get; init; }
}

/// <summary>Answer of <c>GET Accounting/fiscal-years/{id}/tax-limits</c>.</summary>
public record TaxLimitsDto
{
    /// <summary>The club changed the limits: they no longer follow the defaults of the country.</summary>
    public required bool IsCustomized { get; init; }

    public List<TaxLimitDto> Limits { get; init; } = [];

    /// <summary>Canteen categories that are still an auxiliary operation: the treasurer should check them (empty once dismissed).</summary>
    public List<int> CanteenHintCategoryIds { get; init; } = [];
}

/// <summary>Body of <c>PUT Accounting/tax-limits</c>: the whole list, <c>null</c> for the defaults of the country.</summary>
public record SaveTaxLimitsModel
{
    public List<TaxLimitModel>? Limits { get; init; }
}

/// <summary>Body of <c>PUT Accounting/tax-limits/value</c>: days or hours of a calendar year.</summary>
public record SetTaxLimitValueModel
{
    public string Key { get; init; } = "";
    public int Year { get; init; }
    public int Value { get; init; }
}

// ---------- receipts from members ----------

/// <summary>Keep in sync with <c>Bookennis.Domain.Accounting.ExpenseClaimStatus</c>.</summary>
public enum ExpenseClaimStatus
{
    Submitted = 0,
    Question = 1,
    Approved = 2,
    Booked = 3,
    Rejected = 4,
}

/// <summary>Keep in sync with <c>Bookennis.Domain.Accounting.ExpensePaidBy</c>.</summary>
public enum ExpensePaidBy
{
    Member = 0,
    Club = 1,
}

public record ExpenseClaimDto
{
    public required int Id { get; init; }

    /// <summary><c>null</c> once the member left the club.</summary>
    public int? MemberId { get; init; }

    public required string MemberName { get; init; }
    public required string Purpose { get; init; }
    public required int AmountCents { get; init; }
    public required DateOnly ReceiptDate { get; init; }
    public required ExpensePaidBy PaidBy { get; init; }

    /// <summary>Where the member wants the money, without spaces.</summary>
    public string? Iban { get; init; }

    public required ExpenseClaimStatus Status { get; init; }
    public required DateTimeOffset SubmittedAt { get; init; }

    /// <summary>The question or the reason of the treasurer.</summary>
    public string? Note { get; init; }

    public DateTimeOffset? DecidedAt { get; init; }

    /// <summary>The entry that books it (only for the treasurer).</summary>
    public int? EntryId { get; init; }

    public int? EntryNumber { get; init; }
    public List<AccountingReceiptDto> Files { get; init; } = [];
}

/// <summary>Answer of <c>GET ExpenseClaims</c>: the own receipts of a member, newest first.</summary>
public record MyExpenseClaimsDto
{
    /// <summary>The club keeps its books here: receipts can be sent.</summary>
    public required bool IsAvailable { get; init; }

    public Country Country { get; init; }

    /// <summary>ISO 4217 code in lower case.</summary>
    public string Currency { get; init; } = "eur";

    public List<ExpenseClaimDto> Claims { get; init; } = [];
}

/// <summary>The fields of <c>POST|PUT ExpenseClaims</c> (multipart, next to the files).</summary>
public record SaveExpenseClaimModel
{
    public string? Purpose { get; init; }
    public int AmountCents { get; init; }
    public DateOnly ReceiptDate { get; init; }
    public ExpensePaidBy PaidBy { get; init; }
    public string? Iban { get; init; }

    /// <summary>The files sent before that stay (only when it is changed).</summary>
    public List<int> KeptFileIds { get; init; } = [];
}

/// <summary>Body of <c>POST Accounting/expense-claims/{id}/approve|ask|reject</c>.</summary>
public record DecideExpenseClaimModel
{
    public string? Note { get; init; }

    /// <summary>When the receipt was sent, as shown to the treasurer: a newer version is not decided unseen.</summary>
    public DateTimeOffset? SubmittedAt { get; init; }
}

// ---------- budget ----------

/// <summary>What the club planned for a fiscal year next to what happened (Voranschlag).</summary>
public record BudgetDto
{
    public required int FiscalYearId { get; init; }

    /// <summary>The fiscal year before, if the club has it here.</summary>
    public int? PreviousFiscalYearId { get; init; }

    /// <summary>Something is planned for the year.</summary>
    public required bool HasBudget { get; init; }

    /// <summary>Every category with a plan or an amount in one of the two years, income first.</summary>
    public List<BudgetCategoryDto> Categories { get; init; } = [];

    public required long BudgetIncomeCents { get; init; }
    public required long BudgetExpenseCents { get; init; }
    public required long ActualIncomeCents { get; init; }
    public required long ActualExpenseCents { get; init; }
    public long? PreviousIncomeCents { get; init; }
    public long? PreviousExpenseCents { get; init; }
}

public record BudgetCategoryDto
{
    public required int CategoryId { get; init; }
    public required AccountingCategoryKind Kind { get; init; }

    /// <summary>The sum of <see cref="Lines"/>.</summary>
    public required long BudgetCents { get; init; }

    public required long ActualCents { get; init; }
    public long? PreviousActualCents { get; init; }

    /// <summary>What is planned: one line, or one per cost center (the line without one is the rest).</summary>
    public List<BudgetLineDto> Lines { get; init; } = [];
}

public record BudgetLineDto
{
    public int? CostCenterId { get; init; }
    public required int BudgetCents { get; init; }
    public required long ActualCents { get; init; }
}

/// <summary>Body of <c>PUT Accounting/fiscal-years/{id}/budget</c>: the whole plan of the year.</summary>
public record SaveBudgetModel
{
    public List<SaveBudgetLineModel> Lines { get; init; } = [];
}

public record SaveBudgetLineModel
{
    public int CategoryId { get; init; }
    public int? CostCenterId { get; init; }
    public int AmountCents { get; init; }
}

// ---------- reading receipts ----------

/// <summary>What was read from a receipt. Everything is a suggestion the treasurer checks; <c>null</c> = not found.</summary>
public record ReceiptSuggestionDto
{
    public DateOnly? Date { get; init; }
    public int? AmountCents { get; init; }
    public string? Supplier { get; init; }

    /// <summary>What was bought, as the text of the entry.</summary>
    public string? Text { get; init; }

    /// <summary>Basis points, only when the club charges VAT and the receipt has one rate.</summary>
    public int? VatRateBp { get; init; }

    public int? CategoryId { get; init; }
}

// ---------- VAT ----------

/// <summary>The VAT of a period, by the dates the money moved (Ist-Besteuerung).</summary>
public record VatReportDto
{
    public required DateOnly From { get; init; }
    public required DateOnly To { get; init; }

    /// <summary>By direction and rate, income first.</summary>
    public List<VatReportRowDto> Rows { get; init; } = [];

    public required long OutputVatCents { get; init; }
    public required long InputVatCents { get; init; }

    /// <summary>Output minus input VAT: positive = to pay.</summary>
    public required long PayableCents { get; init; }

    /// <summary>Lines without a rate: the treasurer may have forgotten one.</summary>
    public required int LinesWithoutRate { get; init; }
}

public record VatReportRowDto
{
    public required AccountingCategoryKind Kind { get; init; }

    /// <summary>Basis points; <c>null</c> = no rate given.</summary>
    public int? RateBp { get; init; }

    public required long GrossCents { get; init; }
    public required long NetCents { get; init; }
    public required long VatCents { get; init; }
}

// ---------- donations ----------

/// <summary>Keep in sync with <c>Bookennis.Domain.Accounting.DonationNoticeKind</c>.</summary>
public enum DonationNoticeKind
{
    Exemption = 0,
    Statutes = 1,
}

/// <summary>What a German donation certificate says about the club.</summary>
public record DonationSettingsDto
{
    public required bool IsSetUp { get; init; }
    public string? Address { get; init; }
    public string? Place { get; init; }
    public string? TaxOffice { get; init; }
    public string? TaxNumber { get; init; }
    public DonationNoticeKind NoticeKind { get; init; }
    public DateOnly? NoticeDate { get; init; }
    public string? AssessmentPeriod { get; init; }
    public string? Purposes { get; init; }
    public bool FeesDeductible { get; init; }

    /// <summary>The last day certificates may be issued with this notice.</summary>
    public DateOnly? ValidUntil { get; init; }
}

/// <summary>Body of <c>PUT Accounting/donation-settings</c>.</summary>
public record SaveDonationSettingsModel
{
    public string? Address { get; init; }
    public string? Place { get; init; }
    public string? TaxOffice { get; init; }
    public string? TaxNumber { get; init; }
    public DonationNoticeKind NoticeKind { get; init; }
    public DateOnly NoticeDate { get; init; }
    public string? AssessmentPeriod { get; init; }
    public string? Purposes { get; init; }
    public bool FeesDeductible { get; init; }
}

/// <summary>The donations of a calendar year.</summary>
public record DonationsDto
{
    public required int Year { get; init; }

    /// <summary>The club is in Germany: it can issue certificates.</summary>
    public required bool CanCertify { get; init; }

    /// <summary>The club is in Austria: donors are reported to the tax office with their birth date.</summary>
    public required bool ReportsDonors { get; init; }

    public required long TotalCents { get; init; }

    /// <summary>Newest first.</summary>
    public List<DonationDto> Donations { get; init; } = [];

    /// <summary>By donor, by name.</summary>
    public List<DonorDto> Donors { get; init; } = [];
}

public record DonationDto
{
    public required int EntryId { get; init; }
    public required int EntryNumber { get; init; }
    public required DateOnly Date { get; init; }
    public required string Text { get; init; }
    public int? DonorMemberId { get; init; }
    public string? DonorName { get; init; }

    /// <summary>The address of the member, to prefill a certificate.</summary>
    public string? DonorAddress { get; init; }

    public required long AmountCents { get; init; }

    /// <summary>Issued certificates, also cancelled ones, newest first.</summary>
    public List<DonationCertificateDto> Certificates { get; init; } = [];
}

public record DonationCertificateDto
{
    public required int Id { get; init; }
    public required string Number { get; init; }
    public required string DonorName { get; init; }
    public required long AmountCents { get; init; }
    public required DateTimeOffset IssuedAt { get; init; }
    public DateTimeOffset? CancelledAt { get; init; }
}

public record DonorDto
{
    public int? MemberId { get; init; }

    /// <summary>As written in the entries; "" for donations without a name.</summary>
    public required string Name { get; init; }

    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public DateOnly? Birthday { get; init; }
    public required int Count { get; init; }
    public required long TotalCents { get; init; }

    /// <summary>First name, last name and birth date are known: the donor can be reported.</summary>
    public required bool IsComplete { get; init; }
}

/// <summary>Body of <c>POST Accounting/donation-certificates</c>.</summary>
public record IssueDonationCertificateModel
{
    public int EntryId { get; init; }
    public string? DonorName { get; init; }
    public string? DonorAddress { get; init; }

    /// <summary>The donor gave up the money the club owed them for expenses.</summary>
    public bool WaivedExpenses { get; init; }
}
