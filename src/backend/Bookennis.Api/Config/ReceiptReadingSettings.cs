namespace Bookennis.Api.Config;

/// <summary>
/// Reading receipts with Claude on Amazon Bedrock. Off without a <see cref="Region"/>. Use an EU region (e.g. eu-north-1 or eu-central-1)
/// with the EU geo profile in <see cref="Model"/> ("eu." prefix), so receipts are only processed in EU regions; "global." would route them
/// anywhere. The AWS credentials are not a setting: they come from the environment (AWS_BEARER_TOKEN_BEDROCK, or the usual AWS variables).
/// </summary>
public class ReceiptReadingSettings
{
    public string? Region { get; set; }

    /// <summary>
    /// Haiku 4.5: AWS opens newer models (5.5) only to accounts with months of usage. Moving on is this setting alone,
    /// e.g. "eu.anthropic.claude-haiku-5-5".
    /// </summary>
    public string Model { get; set; } = "eu.anthropic.claude-haiku-4-5-20251001-v1:0";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Region);
}
