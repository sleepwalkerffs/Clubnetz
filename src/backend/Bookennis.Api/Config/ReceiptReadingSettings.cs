namespace Bookennis.Api.Config;

/// <summary>
/// Reading receipts with Claude on Amazon Bedrock. Off without a <see cref="Region"/>. Use a region in the EU that processes requests itself
/// (eu-west-1 or eu-north-1), so receipts stay in the EU. The AWS credentials are not a setting: they come from the environment
/// (AWS_BEARER_TOKEN_BEDROCK, or the usual AWS variables).
/// </summary>
public class ReceiptReadingSettings
{
    public string? Region { get; set; }

    public string Model { get; set; } = "anthropic.claude-haiku-5-5";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Region);
}
