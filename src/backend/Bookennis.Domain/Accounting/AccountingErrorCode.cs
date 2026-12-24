namespace Bookennis.Domain.Accounting;

/// <summary>
/// The rules of the club's accounting that are broken by invalid input. The names are the error codes the client localizes
/// (<c>BackendErrorCodeLocale</c>), so never rename or renumber them.
/// </summary>
public enum AccountingErrorCode
{
    /// <summary>The treasurer has not set up the accounting of the club yet.</summary>
    AccountingNotSetUp = 0,

    AccountingAlreadySetUp = 1,

    /// <summary>The first month of the fiscal year is 1-12, the first year is not far in the past or the future.</summary>
    AccountingFiscalYearStartInvalid = 2,

    /// <summary>Details: the maximum length.</summary>
    AccountingNameInvalid = 3,

    /// <summary>Another account, category or cost center already has this name. Details: the name.</summary>
    AccountingNameTaken = 4,

    AccountingIbanInvalid = 5,

    /// <summary>Details: the maximum length.</summary>
    AccountingCategoryNumberInvalid = 6,

    /// <summary>The fiscal year is closed: nothing in it can be changed. Details: the label of the year.</summary>
    AccountingFiscalYearClosed = 7,

    /// <summary>No fiscal year contains the date. Details: the date (yyyy-MM-dd).</summary>
    AccountingFiscalYearMissing = 8,

    /// <summary>An entry stays in its fiscal year: its date can't move to another one. Details: the label of the year.</summary>
    AccountingDateOutsideFiscalYear = 9,

    /// <summary>Details: the maximum length.</summary>
    AccountingTextInvalid = 10,

    /// <summary>An amount is 0 or larger than allowed. Details: the largest amount in euros.</summary>
    AccountingAmountInvalid = 11,

    /// <summary>An income or expense needs at least one line. Details: the maximum number of lines.</summary>
    AccountingLinesInvalid = 12,

    /// <summary>A transfer goes from one money account to another one, with a positive amount and no lines.</summary>
    AccountingTransferInvalid = 13,

    /// <summary>The money account, category or cost center is archived and can't be used for new entries. Details: its name.</summary>
    AccountingArchived = 14,

    /// <summary>The entry was cancelled: it can't be changed any more.</summary>
    AccountingEntryCancelled = 15,

    /// <summary>Details: the maximum length of the name.</summary>
    AccountingCounterpartyInvalid = 16,

    /// <summary>A fiscal year is closed after the year before it. Details: the label of that year.</summary>
    AccountingPreviousYearOpen = 17,

    /// <summary>A year can only be opened again while the year after it is open. Details: the label of that year.</summary>
    AccountingNextYearClosed = 18,

    /// <summary>Only a closed fiscal year can be audited or opened again.</summary>
    AccountingFiscalYearNotClosed = 19,

    /// <summary>The opening balances were carried over from the closed year before: change that year instead.</summary>
    AccountingOpeningBalancesCarried = 20,

    /// <summary>It is used by entries or opening balances: archive it instead. Details: its name.</summary>
    AccountingInUse = 21,

    /// <summary>A category that is used can't change from income to expense or back. Details: its name.</summary>
    AccountingCategoryKindInUse = 22,

    /// <summary>Details: the maximum size in MB.</summary>
    AccountingReceiptTooLarge = 23,

    /// <summary>Details: the allowed file types.</summary>
    AccountingReceiptTypeNotAllowed = 24,

    /// <summary>The receipt belongs to another entry. Details: the number of that entry.</summary>
    AccountingReceiptAlreadyBooked = 25,

    /// <summary>Nobody audits the books they keep: the auditor must not also be a treasurer or an admin of the club.</summary>
    AccountingAuditorIsTreasurer = 26,

    /// <summary>Only a member with the role auditor records an audit (not in support mode).</summary>
    AccountingAuditorRequired = 27,

    /// <summary>The next fiscal year can only be created when it starts within a year. Details: the start date (yyyy-MM-dd).</summary>
    AccountingFiscalYearTooFarAhead = 28,

    /// <summary>Details: the maximum length.</summary>
    AccountingCommentInvalid = 29,

    /// <summary>Details: the maximum number of receipts of an entry.</summary>
    AccountingTooManyReceipts = 30,

    /// <summary>A category used in a closed fiscal year keeps its tax sphere: the reports of that year must not change. Details: the name.</summary>
    AccountingCategorySphereInUse = 31,

    /// <summary>A source of automatic entries that is on needs its category and the money accounts its payments go to.</summary>
    AccountingAutomationIncomplete = 32,

    /// <summary>The suggestion was booked or dismissed already.</summary>
    AccountingProposalNotOpen = 33,

    /// <summary>The file is no bank statement that can be read (camt.053, MT940 or CSV), or larger than 5 MB.</summary>
    AccountingBankFileInvalid = 34,

    /// <summary>The bank line was matched or ignored already.</summary>
    AccountingBankTransactionNotOpen = 35,

    /// <summary>The entry does not put the amount of the bank line on its money account. Details: the amount of the line.</summary>
    AccountingBankTransactionAmountMismatch = 36,

    /// <summary>A bank rule needs a text or an IBAN to look for.</summary>
    AccountingBankRuleInvalid = 37,

    /// <summary>The CSV columns don't fit the file: no line could be read with them.</summary>
    AccountingBankCsvLayoutInvalid = 38,

    /// <summary>The entry is matched with a bank line already.</summary>
    AccountingEntryAlreadyMatched = 39,

    /// <summary>The statement is about another bank account. Details: the IBAN of the file.</summary>
    AccountingBankFileOtherAccount = 40,

    /// <summary>The BIC (8 or 11 characters), the number prefix (letters, digits, - / _) or the payment term (0-365 days) is invalid.</summary>
    AccountingInvoiceSettingsInvalid = 41,

    /// <summary>A text of an invoice is missing or too long. Details: the maximum length.</summary>
    AccountingInvoiceTextInvalid = 42,

    /// <summary>Only a draft can be changed, issued or deleted. Details: the number of the invoice.</summary>
    AccountingInvoiceNotDraft = 43,

    /// <summary>The invoice is paid or cancelled already. Details: the number of the invoice.</summary>
    AccountingInvoiceNotOpen = 44,

    /// <summary>A draft has no number yet: issue it before sending or reminding.</summary>
    AccountingInvoiceNotIssued = 45,

    AccountingInvoiceEmailInvalid = 46,

    /// <summary>The due date is before the invoice date.</summary>
    AccountingInvoiceDueDateInvalid = 47,

    /// <summary>The quantity is above 0 with at most two decimals.</summary>
    AccountingInvoiceQuantityInvalid = 48,

    /// <summary>The club's details for invoices (address, bank account) are not set yet.</summary>
    AccountingInvoicingNotSetUp = 49,

    /// <summary>The invoice has no email address to send it to.</summary>
    AccountingInvoiceNoEmail = 50,

    /// <summary>The money account of the invoices needs an IBAN (for the payment details and the QR code).</summary>
    AccountingInvoiceAccountWithoutIban = 51,

    /// <summary>The file holds statements of several accounts: give the money account its IBAN, then only its statements are read.</summary>
    AccountingBankFileSeveralAccounts = 52,

    /// <summary>The ABA routing number of a US bank account is not 9 digits with a valid check digit (or the account number has none).</summary>
    AccountingRoutingNumberInvalid = 53,

    /// <summary>The number of a US bank account is not 4-17 digits (or the routing number has none). Arguments: the shortest and longest length.</summary>
    AccountingAccountNumberInvalid = 54,

    /// <summary>The money account of the invoices of a US club needs its account and routing number (or an IBAN).</summary>
    AccountingInvoiceAccountWithoutBankDetails = 55,

    /// <summary>Money paid online goes to an account of the kind "payment provider".</summary>
    AccountingOnlineAccountNotPaymentProvider = 56,

    /// <summary>A VAT rate is 0 to 30 percent. Argument: the highest rate.</summary>
    AccountingVatRateInvalid = 57,

    /// <summary>A tax limit needs a name (its own ones), an amount, a warning level of 1-100 % and categories that count. Argument: the longest name.</summary>
    AccountingTaxLimitInvalid = 58,

    /// <summary>The receipt a member sent was decided, booked or taken back already.</summary>
    AccountingExpenseClaimNotOpen = 59,

    /// <summary>A member sends 1 to 5 files. Argument: the maximum.</summary>
    AccountingExpenseClaimFilesInvalid = 60,

    /// <summary>A question or a rejection needs a text. Argument: the maximum length.</summary>
    AccountingExpenseClaimNoteInvalid = 61,

    /// <summary>The file belongs to a receipt a member sent that is still open: book that one.</summary>
    AccountingReceiptOfExpenseClaim = 62,

    /// <summary>A category (with its cost center) is in the budget once.</summary>
    AccountingBudgetInvalid = 63,

    /// <summary>Reading receipts is off for the club or not available on this server.</summary>
    AccountingReceiptReadingOff = 64,

    /// <summary>Nothing could be read from the receipt.</summary>
    AccountingReceiptNotReadable = 65,

    /// <summary>The ledger number of a money account is digits only. Argument: the most digits.</summary>
    AccountingLedgerNumberInvalid = 66,

    /// <summary>The DATEV consultant number is 1001-9999999, the client number 1-99999.</summary>
    AccountingDatevNumbersInvalid = 67,

    /// <summary>DATEV needs a number of the same length (4-8 digits) on every account and category that was used. Argument: the names without one.</summary>
    AccountingDatevAccountsInvalid = 68,

    /// <summary>Something is missing for the donation certificates.</summary>
    AccountingDonationSettingsInvalid = 69,

    /// <summary>The notice of the tax office is too old to certify donations. Argument: the day it was valid until.</summary>
    AccountingDonationNoticeExpired = 70,

    /// <summary>The donor needs a name and an address.</summary>
    AccountingDonorInvalid = 71,

    /// <summary>The entry has no (positive) amount in a donation category.</summary>
    AccountingNotADonation = 72,

    /// <summary>There is a valid certificate for the donation already: take it back first.</summary>
    AccountingDonationCertified = 73,

    /// <summary>The member has too many receipts waiting. Argument: the maximum.</summary>
    AccountingExpenseClaimTooMany = 74,

    /// <summary>The member sent the receipt again after the treasurer opened it: look at the new version first.</summary>
    AccountingExpenseClaimChanged = 75,

    /// <summary>The files of the member's receipts that are not booked take too much space. Argument: the maximum in MB.</summary>
    AccountingExpenseClaimStorageFull = 76,

    /// <summary>The files of all receipts of the club that are not booked take too much space. Argument: the maximum in MB.</summary>
    AccountingExpenseClaimClubStorageFull = 77,

    /// <summary>The club had enough receipts read today. Argument: the maximum per day.</summary>
    AccountingReceiptReadingLimit = 78,
}
