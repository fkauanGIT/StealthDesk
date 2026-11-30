using MessagePack;

namespace StealthDesk.Contracts.Devices;

/// <summary>One of the agent's own log files, named exactly as it must be sent back to download it.</summary>
[MessagePackObject(keyAsPropertyName: true)]
public sealed record LogFileEntry(string Name, long SizeBytes, DateTimeOffset ModifiedAt);

/// <summary>Log files grouped by what wrote them: the agent service itself, or a desktop client session.</summary>
[MessagePackObject(keyAsPropertyName: true)]
public sealed record LogFileGroup(string Source, IReadOnlyList<LogFileEntry> Files);
