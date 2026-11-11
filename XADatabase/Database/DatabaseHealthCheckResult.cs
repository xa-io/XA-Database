using XADatabase.Localization;
namespace XADatabase.Database;

public sealed class DatabaseHealthCheckResult
{
    public string DbPath { get; init; } = string.Empty;
    public string CheckedAtUtc { get; set; } = string.Empty;
    public bool ReadOk { get; set; }
    public bool WriteOk { get; set; }
    public bool IntegrityOk { get; set; }
    public bool Success { get; set; }
    public string Summary { get; set; } = string.Empty;
    internal UiMessage? SummaryMessage { get; private set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string SummaryDisplay => UiMessage.Resolve(SummaryMessage, Summary);

    internal void SetSummary(UiMessage message)
    {
        SummaryMessage = message;
        Summary = message.Original;
    }
    public string Error { get; set; } = string.Empty;
    internal UiMessage? ErrorMessage { get; private set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string ErrorDisplay => UiMessage.Resolve(ErrorMessage, Error);

    internal void SetError(UiMessage message)
    {
        ErrorMessage = message;
        Error = message.Original;
    }
}
