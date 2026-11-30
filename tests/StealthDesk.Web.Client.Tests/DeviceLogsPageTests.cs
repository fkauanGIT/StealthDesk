using System.Net;
using Microsoft.Extensions.DependencyInjection;
using StealthDesk.Contracts;
using StealthDesk.Contracts.Devices;
using StealthDesk.Web.Client.Devices;
using StealthDesk.Web.Client.Pages;

namespace StealthDesk.Web.Client.Tests;

public class DeviceLogsPageTests : BunitContext
{
  private readonly FakeApi _api = new();
  private readonly FakeDeviceHub _hub = new();
  private readonly FakeLiveUpdates _live = new();
  private readonly Guid _deviceId = Guid.NewGuid();

  public DeviceLogsPageTests()
  {
    Services.AddSingleton(_api.CreateClient());
    Services.AddSingleton<DeviceStore>();
    Services.AddSingleton<ILiveUpdates>(_live);
    Services.AddSingleton<IDeviceHub>(_hub);
    AddAuthorization();
    _live.Become(LiveState.Live);
  }

  [Fact]
  public void OpenedDirectly_ListsTheGroupsAndTheirFiles()
  {
    _api.RespondWith(Device());
    _api.RespondWith(new[]
    {
      new LogFileGroup("Agent", [new LogFileEntry("agent.log", 2048, DateTimeOffset.UtcNow)]),
      new LogFileGroup("Desktop client", [new LogFileEntry("desktop-client-session3.log", 512, DateTimeOffset.UtcNow)]),
    });

    var page = Render<DeviceLogsPage>(x => x.Add(p => p.Id, _deviceId));

    page.WaitForAssertion(() => Assert.Contains("agent.log", page.Markup));
    Assert.Contains("desktop-client-session3.log", page.Markup);
    Assert.Contains("Agent", page.Markup);
    Assert.Contains("Desktop client", page.Markup);
  }

  [Fact]
  public void NoLogFilesYet_ShowsAnEmptyState()
  {
    _api.RespondWith(Device());
    _api.RespondWith(Array.Empty<LogFileGroup>());

    var page = Render<DeviceLogsPage>(x => x.Add(p => p.Id, _deviceId));

    page.WaitForAssertion(() => Assert.Contains("No log files", page.Markup));
  }

  [Fact]
  public void ClickingAFile_LoadsAndShowsItsContent()
  {
    _api.RespondWith(Device());
    _api.RespondWith(new[] { new LogFileGroup("Agent", [new LogFileEntry("agent.log", 10, DateTimeOffset.UtcNow)]) });
    var page = Render<DeviceLogsPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.Contains("agent.log", page.Markup));

    _api.RespondWithText("line one\nline two\n");
    page.FindAll("button").Single(x => x.TextContent.Trim() == "agent.log").Click();

    page.WaitForAssertion(() => Assert.Contains("line one", page.Markup));
    Assert.Contains("line two", page.Markup);
  }

  [Fact]
  public void FilteringTheContent_KeepsOnlyMatchingLines()
  {
    _api.RespondWith(Device());
    _api.RespondWith(new[] { new LogFileGroup("Agent", [new LogFileEntry("agent.log", 10, DateTimeOffset.UtcNow)]) });
    var page = Render<DeviceLogsPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.Contains("agent.log", page.Markup));
    _api.RespondWithText("hello world\ngoodbye world\n");
    page.FindAll("button").Single(x => x.TextContent.Trim() == "agent.log").Click();
    page.WaitForAssertion(() => Assert.Contains("hello world", page.Markup));

    page.Find("input[type=search]").Input("goodbye");

    page.WaitForAssertion(() => Assert.DoesNotContain("hello world", page.Markup));
    Assert.Contains("goodbye world", page.Markup);
  }

  [Fact]
  public void TheDownloadLink_PointsToTheFilesOwnDownloadRoute()
  {
    _api.RespondWith(Device());
    _api.RespondWith(new[] { new LogFileGroup("Agent", [new LogFileEntry("agent.log", 10, DateTimeOffset.UtcNow)]) });
    var page = Render<DeviceLogsPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.Contains("agent.log", page.Markup));
    _api.RespondWithText("hello");
    page.FindAll("button").Single(x => x.TextContent.Trim() == "agent.log").Click();
    page.WaitForAssertion(() => Assert.Contains("hello", page.Markup));

    var link = page.FindAll("a").Single(x => x.GetAttribute("href")?.Contains("/logs/download") == true);

    Assert.Equal(Routes.DeviceLogDownload(_deviceId, "agent.log"), link.GetAttribute("href"));
  }

  [Fact]
  public void WhenTheListingFails_ShowsAnError()
  {
    _api.RespondWith(Device());
    _api.Respond(HttpStatusCode.NotFound);

    var page = Render<DeviceLogsPage>(x => x.Add(p => p.Id, _deviceId));

    page.WaitForAssertion(() => Assert.Contains("Could not load the log files", page.Markup));
  }

  private DeviceSummary Device() => new()
  {
    Id = _deviceId,
    Name = "FRONT-DESK",
    IsOnline = true,
  };
}
