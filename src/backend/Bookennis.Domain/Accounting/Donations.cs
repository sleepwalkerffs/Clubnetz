using System.Globalization;
using Bookennis.Domain.Base;
using Bookennis.Domain.Exceptions;

namespace Bookennis.Domain.Accounting;

/// <summary>
/// The notice of the tax office that allows a German club to certify donations (§ 63 Abs. 5 AO).
/// Keep in sync with <c>Bookennis.Shared.Controller.Accounting.DonationNoticeKind</c>.
/// </summary>
public enum DonationNoticeKind
{
    /// <summary>Freistellungsbescheid (or the annex to the corporation tax assessment): valid for 5 years.</summary>
    Exemption = 0,

    /// <summary>The statutes were checked (§ 60a AO), for new clubs: valid for 3 years.</summary>
    Statutes = 1,
}

/// <summary>What a German donation certificate says about the club. No row = not set up.</summary>
public class DonationSettings : TenantDomainEntity, IAggregateRoot
{
    public const int MaxAddressLength = 300;
    public const int MaxTextLength = 120;
    public const int MaxPurposesLength = 200;

#pragma warning disable CS8618
    private DonationSettings() { }

    public DonationSettings(int clubId, SettingsData data)
    {
        ClubId = clubId;
        Change(data);
    }
#pragma warning restore CS8618

    /// <summary><c>FeesDeductible</c>: membership fees can be deducted too (never for sports clubs, § 10b Abs. 1 Satz 8 EStG).</summary>
    public record SettingsData(string? Address, string? Place, string? TaxOffice, string? TaxNumber, DonationNoticeKind NoticeKind, DateOnly NoticeDate,
        string? AssessmentPeriod, string? Purposes, bool FeesDeductible);

    public string Address { get; private set; }

    /// <summary>The town in "town, date and signature".</summary>
    public string Place { get; private set; }

    public string TaxOffice { get; private set; }
    public string TaxNumber { get; private set; }
    public DonationNoticeKind NoticeKind { get; private set; }
    public DateOnly NoticeDate { get; private set; }

    /// <summary>The last assessment period the exemption is for ("2022 bis 2024"); not for <see cref="DonationNoticeKind.Statutes"/>.</summary>
    public string? AssessmentPeriod { get; private set; }

    /// <summary>The tax-privileged purposes, as in the notice ("des Sports").</summary>
    public string Purposes { get; private set; }

    public bool FeesDeductible { get; private set; }

    /// <summary>The last day a certificate may be issued with this notice.</summary>
    public DateOnly ValidUntil => NoticeDate.AddYears(NoticeKind == DonationNoticeKind.Exemption ? 5 : 3);

    public void Change(SettingsData data)
    {
        if (!Enum.IsDefined(data.NoticeKind) || data.NoticeDate.Year < 2000)
            throw Invalid();

        Address = Text(data.Address, MaxAddressLength);
        if (Address.Count(c => c == '\n') >= DonationCertificate.MaxAddressLines)
            throw Invalid();
        Place = Text(data.Place, MaxTextLength);
        TaxOffice = Text(Without(data.TaxOffice, "Finanzamt"), MaxTextLength);
        TaxNumber = Text(data.TaxNumber, MaxTextLength);
        Purposes = Text(Without(Without(data.Purposes, "zur"), "Förderung"), MaxPurposesLength);
        NoticeKind = data.NoticeKind;
        NoticeDate = data.NoticeDate;
        AssessmentPeriod = data.NoticeKind == DonationNoticeKind.Exemption ? Text(data.AssessmentPeriod, MaxTextLength) : null;
        FeesDeductible = data.FeesDeductible;
    }

    /// <summary>A certificate with an old notice is void, and the board is liable for the lost tax.</summary>
    public void EnsureValidOn(DateOnly day)
    {
        if (day > ValidUntil || day < NoticeDate)
            throw new PreconditionException(AccountingErrorCode.AccountingDonationNoticeExpired, [ValidUntil.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)], "The notice of the tax office is too old.");
    }

    /// <summary>The certificate writes "des Finanzamtes ..." and "Förderung ..." itself: who copies the whole phrase must not get the word twice.</summary>
    private static string? Without(string? value, string word)
        => value?.Trim() is { } text && text.StartsWith(word + " ", StringComparison.OrdinalIgnoreCase) ? text[(word.Length + 1)..] : value;

    private static string Text(string? value, int maxLength)
    {
        var text = value?.Trim().Replace("\r\n", "\n", StringComparison.Ordinal);
        return string.IsNullOrEmpty(text) || text.Length > maxLength ? throw Invalid() : text;
    }

    private static PreconditionException Invalid() => new(AccountingErrorCode.AccountingDonationSettingsInvalid, "Something is missing for the donation certificates.");
}

/// <summary>
/// A donation certificate (Zuwendungsbestätigung) a German club issued for a donation in the books. Kept with its PDF as it was issued
/// (§ 50 Abs. 7 EStDV), also after it was cancelled.
/// </summary>
public class DonationCertificate : TenantDomainEntity, IAggregateRoot
{
    public const int MaxDonorNameLength = 120;
    public const int MaxDonorAddressLength = 300;

    /// <summary>More would push the binding text and the signature off the page of the certificate, and it is kept as issued.</summary>
    public const int MaxAddressLines = 5;

#pragma warning disable CS8618
    private DonationCertificate() { }
#pragma warning restore CS8618

    public DonationCertificate(int clubId, int year, int sequence, CertificateData data, int? byMemberId, DateTimeOffset now)
    {
        var name = data.DonorName?.Trim();
        var address = data.DonorAddress?.Trim().Replace("\r\n", "\n", StringComparison.Ordinal);
        if (string.IsNullOrEmpty(name) || name.Length > MaxDonorNameLength || name.Contains('\n') || string.IsNullOrEmpty(address)
            || address.Length > MaxDonorAddressLength || address.Count(c => c == '\n') >= MaxAddressLines)
            throw new PreconditionException(AccountingErrorCode.AccountingDonorInvalid, "The donor needs a name and an address.");
        if (data.AmountCents <= 0)
            throw new PreconditionException(AccountingErrorCode.AccountingNotADonation, "Only a donation can be certified.");

        ClubId = clubId;
        Year = year;
        Sequence = sequence;
        EntryId = data.EntryId;
        DonorMemberId = data.DonorMemberId;
        DonorName = name;
        DonorAddress = address;
        AmountCents = data.AmountCents;
        DonationDate = data.DonationDate;
        WaivedExpenses = data.WaivedExpenses;
        IssuedAt = now;
        IssuedByMemberId = byMemberId;
        Content = new DonationCertificateContent();
    }

    /// <summary><c>WaivedExpenses</c>: the donor gave up the money the club owed them for expenses.</summary>
    public record CertificateData(int EntryId, int? DonorMemberId, string? DonorName, string? DonorAddress, long AmountCents, DateOnly DonationDate, bool WaivedExpenses);

    /// <summary>The year it was issued, and its number in that year.</summary>
    public int Year { get; private set; }

    public int Sequence { get; private set; }
    public string Number => $"{Year.ToString(CultureInfo.InvariantCulture)}-{Sequence.ToString("000", CultureInfo.InvariantCulture)}";
    public int EntryId { get; private set; }

    /// <summary><c>null</c> for somebody from outside and once the member left the club.</summary>
    public int? DonorMemberId { get; private set; }

    public string DonorName { get; private set; }
    public string DonorAddress { get; private set; }
    public long AmountCents { get; private set; }
    public DateOnly DonationDate { get; private set; }
    public bool WaivedExpenses { get; private set; }
    public DateTimeOffset IssuedAt { get; private set; }
    public int? IssuedByMemberId { get; private set; }

    /// <summary>Taken back (wrong name or amount): a new one can be issued for the donation.</summary>
    public DateTimeOffset? CancelledAt { get; private set; }

    public bool IsActive => CancelledAt is null;

    /// <summary>Only loaded when it is included explicitly.</summary>
    public DonationCertificateContent Content { get; private set; }

    /// <summary>The PDF as issued: set once.</summary>
    public void SetPdf(byte[] pdf) => Content.Set(pdf);

    public void Cancel(DateTimeOffset now) => CancelledAt ??= now;
}

/// <summary>The PDF of a <see cref="DonationCertificate"/>, in its own table so lists don't load it.</summary>
public class DonationCertificateContent
{
    public int DonationCertificateId { get; private set; }
    public byte[] Data { get; private set; } = [];

    internal void Set(byte[] data)
    {
        if (Data.Length > 0)
            throw new InvalidOperationException("The certificate was issued already.");
        Data = data;
    }
}
