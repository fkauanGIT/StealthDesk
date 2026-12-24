using MessagePack;

namespace StealthDesk.Contracts.Devices;

/// <summary>One file or folder in a directory the file manager listed.</summary>
[MessagePackObject(keyAsPropertyName: true)]
public sealed record FileSystemEntry(string Name, bool IsDirectory, long SizeBytes, DateTimeOffset ModifiedAt);

/// <summary>
/// A directory's immediate contents, in the device's own file separator. <paramref name="Exists"/> is false for a
/// path that doesn't exist or isn't a directory, with <paramref name="Entries"/> empty, rather than an error: the
/// viewer may have followed a folder that was since renamed or deleted.
/// </summary>
[MessagePackObject(keyAsPropertyName: true)]
public sealed record DirectoryListing(string Path, bool Exists, IReadOnlyList<FileSystemEntry> Entries);

/// <summary>
/// What starting a file download answers with: its name, and its size when known, so the browser can show them
/// before the bytes arrive. <paramref name="SizeBytes"/> is null when the size isn't known up front — a folder the
/// agent zips on the fly, whose size only exists once it's built — and the server enforces its limit as the bytes
/// stream instead. <paramref name="Exists"/> is false for a path that isn't something the agent can read (gone or
/// denied), with nothing else meaningful; no bytes follow for it.
/// </summary>
[MessagePackObject(keyAsPropertyName: true)]
public sealed record FileDownloadInfo(bool Exists, string FileName, long? SizeBytes);
