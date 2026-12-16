using System.Text.Json;
using StealthDesk.Agent.Core.Settings;
using StealthDesk.Contracts.Devices;

namespace StealthDesk.Agent.Core.Updates;

/// <summary>
/// What the agent remembers about updating itself, kept in the instance's data folder so it survives restarts: how many
/// times it has tried the version it is on, and the last attempt that failed. Reads return defaults when the file is
/// missing or unreadable, so a lost file only means starting the count over.
/// </summary>
public sealed class UpdateStateStore(IAgentPaths paths)
{
  private string Folder => Path.Combine(paths.InstanceFolder, "update");
  private string File => Path.Combine(Folder, "state.json");

  public UpdateState Read()
  {
    try
    {
      return System.IO.File.Exists(File)
        ? JsonSerializer.Deserialize<UpdateState>(System.IO.File.ReadAllText(File)) ?? UpdateState.Empty
        : UpdateState.Empty;
    }
    catch (Exception ex) when (ex is IOException or JsonException)
    {
      return UpdateState.Empty;
    }
  }

  public void Write(UpdateState state)
  {
    Directory.CreateDirectory(Folder);
    System.IO.File.WriteAllText(File, JsonSerializer.Serialize(state));
  }
}

/// <param name="AttemptVersion">The version last attempted, or null.</param>
/// <param name="AttemptCount">How many times that version has been attempted.</param>
/// <param name="Failure">The last attempt that failed, reported to the server, or null.</param>
public sealed record UpdateState(string? AttemptVersion, int AttemptCount, UpdateFailure? Failure)
{
  public static readonly UpdateState Empty = new(null, 0, null);
}
