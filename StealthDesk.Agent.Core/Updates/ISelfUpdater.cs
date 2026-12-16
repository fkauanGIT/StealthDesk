namespace StealthDesk.Agent.Core.Updates;

/// <summary>Lets the server ask the agent to check for an update right now, past the limit on repeated attempts.</summary>
public interface ISelfUpdater
{
  /// <summary>
  /// Checks the server for a newer build and installs it at once, ignoring how many times this version was tried.
  /// True when an update was started (the agent is being replaced); false when there was nothing newer to install.
  /// </summary>
  Task<bool> RetryNowAsync(CancellationToken cancellationToken);
}

/// <summary>When nothing updates this agent — a console run, a debug build, or an unsupported platform.</summary>
public sealed class NoSelfUpdater : ISelfUpdater
{
  public Task<bool> RetryNowAsync(CancellationToken cancellationToken) => Task.FromResult(false);
}
