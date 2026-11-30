using StealthDesk.Agent.Core.LogFiles;
using StealthDesk.Agent.Core.Settings;

namespace StealthDesk.Agent.Tests;

/// <summary>Lists and resolves the agent's own log files, all kept in one folder next to its settings.</summary>
public class LogFilesTests : IDisposable
{
  private readonly string _root = Path.Combine(Path.GetTempPath(), $"sd-logfiles-{Guid.NewGuid():N}");

  [Fact]
  public void List_GroupsFiles_ByWhatWroteThem()
  {
    WriteLogFile("agent.log");
    WriteLogFile("agent20261128.log");
    WriteLogFile("desktop-client-session3.log");
    var logs = Build();

    var groups = logs.List();

    Assert.Equal(["Agent", "Desktop client"], groups.Select(x => x.Source));
    Assert.Equal(["agent.log", "agent20261128.log"], groups.Single(x => x.Source == "Agent").Files.Select(x => x.Name).Order());
    Assert.Equal(["desktop-client-session3.log"], groups.Single(x => x.Source == "Desktop client").Files.Select(x => x.Name));
  }

  [Fact]
  public void List_IgnoresFiles_ThatAreNotLogs()
  {
    WriteLogFile("agent.log");
    File.WriteAllText(Path.Combine(LogsDirectory(), "agent-settings.json"), "{}");
    var logs = Build();

    var groups = logs.List();

    Assert.Equal(["agent.log"], Assert.Single(groups).Files.Select(x => x.Name));
  }

  [Fact]
  public void List_IsEmpty_WhenTheLogsFolderDoesntExistYet()
  {
    var logs = Build();

    Assert.Empty(logs.List());
  }

  [Fact]
  public void PrepareDownload_Accepts_AFileTheListingNamed()
  {
    WriteLogFile("agent.log", "hello");
    var logs = Build();

    var prepared = logs.PrepareDownload("agent.log");

    Assert.True(prepared.Exists);
    Assert.Equal("agent.log", prepared.FileName);
    Assert.Equal(5, prepared.SizeBytes);
  }

  [Theory]
  [InlineData("not-a-log-file.log")]
  [InlineData("../agent-settings.json")]
  [InlineData(@"..\agent-settings.json")]
  public void PrepareDownload_Refuses_AnythingNotInTheListing(string fileName)
  {
    WriteLogFile("agent.log");
    var logs = Build();

    var prepared = logs.PrepareDownload(fileName);

    Assert.False(prepared.Exists);
  }

  [Fact]
  public async Task ReadFile_Works_WhileTheLoggerStillHasItOpenToAppend()
  {
    WriteLogFile("agent.log", "hello ");
    var logs = Build();
    var path = Path.Combine(LogsDirectory(), "agent.log");
    // The same sharing the agent's own Serilog file sink opens with: without matching it, a plainer read collides
    // and throws instead of reading what's already there.
    await using (var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
    {
      writer.Seek(0, SeekOrigin.End);
      await writer.WriteAsync("world"u8.ToArray(), TestContext.Current.CancellationToken);
      await writer.FlushAsync(TestContext.Current.CancellationToken);

      var chunks = new List<byte>();
      await foreach (var chunk in logs.ReadFile(path, TestContext.Current.CancellationToken))
      {
        chunks.AddRange(chunk);
      }

      Assert.Equal("hello world", System.Text.Encoding.UTF8.GetString([.. chunks]));
    }
  }

  private AgentLogFiles Build() => new(new AgentPaths("tests", isDebugBuild: true, _root));

  private string LogsDirectory() => Path.Combine(_root, "StealthDesk", "Debug", "tests", "logs");

  private void WriteLogFile(string name, string content = "x")
  {
    Directory.CreateDirectory(LogsDirectory());
    File.WriteAllText(Path.Combine(LogsDirectory(), name), content);
  }

  public void Dispose()
  {
    try
    {
      Directory.Delete(_root, recursive: true);
    }
    catch (IOException)
    {
    }
    catch (UnauthorizedAccessException)
    {
    }
  }
}
