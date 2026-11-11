namespace XADatabase.Models;

public sealed class BlockedCharacterEntry
{
    public ulong ContentId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string World { get; init; } = string.Empty;
    public string BlockedUtc { get; init; } = string.Empty;
}
