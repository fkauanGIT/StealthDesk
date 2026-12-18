using System.Net;
using Microsoft.Extensions.DependencyInjection;
using StealthDesk.Contracts;
using StealthDesk.Contracts.Devices;
using StealthDesk.Contracts.Messaging;
using StealthDesk.Web.Client.Devices;
using StealthDesk.Web.Client.Pages;

namespace StealthDesk.Web.Client.Tests;

public class DeviceDetailsTests : BunitContext
{
  private readonly FakeApi _api = new();
  private readonly FakeDeviceHub _hub = new();
  private readonly FakeLiveUpdates _live = new();

  public DeviceDetailsTests()
  {
    Services.AddSingleton(_api.CreateClient());
    Services.AddSingleton<DeviceStore>();
    Services.AddSingleton<ILiveUpdates>(_live);
    Services.AddSingleton<IDeviceHub>(_hub);
    Services.AddSingleton<StealthDesk.Web.Client.DeviceGroups.DeviceGroupApi>();
    AddAuthorization();
    _live.Become(LiveState.Live);
  }

  private DeviceStore Store => Services.GetRequiredService<DeviceStore>();

  [Fact]
  public void OpenedDirectly_ShowsTheDeviceFromTheServer()
  {
    var device = Detailed();
    _api.RespondWith(device);

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Equal("FRONT-DESK", page.Find("h1").TextContent));
    var text = page.Markup;
    Assert.Contains("front-desk.corp.local", text);
    Assert.Contains("0.2.0", text);
    Assert.Contains("10.0.0.20", text);
    Assert.Contains("203.0.113.7", text);
    Assert.Contains("00155D012345, 00155D067890", text);
    var disk = page.FindAll(".disks tbody td").Select(x => x.TextContent.Trim()).ToList();
    Assert.Equal([@"C:\", "System", "NTFS", "210 / 512 GB", "302 GB"], disk);
  }

  [Fact]
  public async Task OpenedFromTheList_UsesTheDeviceAlreadyLoaded()
  {
    var device = Detailed();
    _api.RespondWith(new[] { device });
    await Store.LoadAsync();

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    // No second answer was queued: a request would leave the page loading.
    page.WaitForAssertion(() => Assert.Equal("FRONT-DESK", page.Find("h1").TextContent));
  }

  [Fact]
  public void UnknownDevice_SaysNotFound()
  {
    _api.Respond(HttpStatusCode.NotFound);

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, Guid.NewGuid()));

    page.WaitForAssertion(() => Assert.Contains("Device not found", page.Markup));
  }

  [Fact]
  public void ServerError_ShowsAnError()
  {
    _api.Respond(HttpStatusCode.InternalServerError);

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, Guid.NewGuid()));

    page.WaitForAssertion(() => Assert.Single(page.FindAll(".sd-alert--danger")));
    Assert.DoesNotContain("Device not found", page.Markup);
  }

  [Fact]
  public void PushedChange_UpdatesTheDetailsLive()
  {
    var device = Detailed();
    _api.RespondWith(device);
    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));
    page.WaitForAssertion(() => Assert.Equal("Online", page.Find(".device-status").TextContent));

    Store.Apply(device with { IsOnline = false, LastSeen = device.LastSeen.AddMinutes(1) });

    page.WaitForAssertion(() => Assert.Equal("Offline", page.Find(".device-status").TextContent));
  }

  [Fact]
  public void WithThePermission_TheDesktopPreview_IsShown()
  {
    var device = Detailed();
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, SeeDesktopPreview: true));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Contains("sd-desktop-preview", page.Markup));
    var image = page.Find("img.sd-desktop-preview");
    Assert.Equal(Routes.DeviceDesktopPreview(device.Id), image.GetAttribute("src"));
  }

  [Fact]
  public void WithoutThePermission_TheDesktopPreview_IsNotShown()
  {
    var device = Detailed();
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, SeeDesktopPreview: false));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Equal("FRONT-DESK", page.Find("h1").TextContent));
    Assert.DoesNotContain("sd-desktop-preview", page.Markup);
  }

  [Fact]
  public void WithThePermission_ButOffline_TheDesktopPreview_IsStillRendered()
  {
    // Not conditioned on IsOnline: a live push flipping it would tear the element down and fetch again. An offline
    // device's request just answers 404; the image is then hidden by the bundled desktop-preview.js, not an inline
    // handler the Content-Security-Policy would block.
    var device = Detailed() with { IsOnline = false };
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, SeeDesktopPreview: true));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Contains("sd-desktop-preview", page.Markup));
  }

  [Fact]
  public void DesktopPreview_HasNoInlineErrorHandler_WhichTheCspWouldBlock()
  {
    // The server sends a Content-Security-Policy with no 'unsafe-inline' for scripts, so an inline onerror attribute
    // never runs. The image must hide itself through the bundled script instead, so it carries no inline handler.
    var device = Detailed();
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, SeeDesktopPreview: true));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Contains("sd-desktop-preview", page.Markup));
    var image = page.Find("img.sd-desktop-preview");
    Assert.False(image.HasAttribute("onerror"));
  }

  [Fact]
  public async Task APushThatFlipsOnlineStatus_LeavesTheDesktopPreview_Rendered()
  {
    var device = Detailed();
    _api.RespondWith(new[] { device });
    await Store.LoadAsync();
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, SeeDesktopPreview: true));
    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));
    page.WaitForAssertion(() => Assert.Contains("sd-desktop-preview", page.Markup));

    Store.Apply(device with { IsOnline = false, LastSeen = device.LastSeen.AddMinutes(1) });
    Store.Apply(device with { IsOnline = true, LastSeen = device.LastSeen.AddMinutes(2) });

    page.WaitForAssertion(() => Assert.Contains("sd-desktop-preview", page.Markup));
  }

  [Fact]
  public async Task PushedChangeForAnotherDevice_LeavesThePageAlone()
  {
    var device = Detailed();
    var other = SampleDevices.Sample("OTHER-PC");
    _api.RespondWith(new[] { device, other });
    await Store.LoadAsync();
    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));
    page.WaitForAssertion(() => Assert.Equal("FRONT-DESK", page.Find("h1").TextContent));

    Store.Apply(other with { IsOnline = false, LastSeen = other.LastSeen.AddMinutes(1) });

    Assert.Equal("FRONT-DESK", page.Find("h1").TextContent);
    Assert.Equal("Online", page.Find(".device-status").TextContent);
  }

  [Fact]
  public void WithThePermissionAndOnline_ThePowerButtons_AreShown()
  {
    var device = Detailed();
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, ManagePower: true));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Contains(page.FindAll("button"), x => x.TextContent.Trim() == "Restart"));
    Assert.Contains(page.FindAll("button"), x => x.TextContent.Trim() == "Shutdown");
  }

  [Fact]
  public void WithoutThePermission_ThePowerButtons_AreNotShown()
  {
    var device = Detailed();
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, ManagePower: false));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Equal("FRONT-DESK", page.Find("h1").TextContent));
    Assert.DoesNotContain(page.FindAll("button"), x => x.TextContent.Trim() is "Restart" or "Shutdown");
  }

  [Fact]
  public void WithThePermission_ButOffline_ThePowerButtons_AreNotShown()
  {
    var device = Detailed() with { IsOnline = false };
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, ManagePower: true));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Equal("FRONT-DESK", page.Find("h1").TextContent));
    Assert.DoesNotContain(page.FindAll("button"), x => x.TextContent.Trim() is "Restart" or "Shutdown");
  }

  [Fact]
  public void RestartingTheDevice_AsksForConfirmation_ThenSendsTheCommand()
  {
    var device = Detailed();
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, ManagePower: true));
    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));
    page.WaitForAssertion(() => Assert.Contains(page.FindAll("button"), x => x.TextContent.Trim() == "Restart"));

    Button(page, "Restart").Click();

    Assert.Contains("Restart device", page.Markup);
    Assert.Single(_api.Requests); // only the device's own load so far

    _api.Respond(HttpStatusCode.OK);
    page.FindAll(".sd-dialog button").Single(x => x.TextContent.Trim() == "Restart").Click();

    page.WaitForAssertion(() => Assert.DoesNotContain("Restart device", page.Markup));
    Assert.Equal($"POST /api/v1/devices/{device.Id}/power?action=Restart", _api.Requests[1]);
  }

  [Fact]
  public void AFailedUpdate_IsShown_WithTheTryAgainButton_WhenAllowed()
  {
    var device = Detailed() with
    {
      FailedUpdate = new UpdateFailure { Version = "1.6.0", Reason = "The build wasn't signed by a trusted key.", At = DateTimeOffset.UtcNow },
    };
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, ManageUpdates: true));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Contains("couldn't update to 1.6.0", page.Markup));
    Assert.Contains("The build wasn't signed by a trusted key.", page.Markup);
    Assert.Contains(page.FindAll("button"), x => x.TextContent.Trim() == "Try again");
  }

  [Fact]
  public void AFailedUpdate_IsShown_ButWithoutTheButton_WhenNotAllowed()
  {
    var device = Detailed() with
    {
      FailedUpdate = new UpdateFailure { Version = "1.6.0", Reason = "x", At = DateTimeOffset.UtcNow },
    };
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, ManageUpdates: false));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Contains("couldn't update to 1.6.0", page.Markup));
    Assert.DoesNotContain(page.FindAll("button"), x => x.TextContent.Trim() == "Try again");
  }

  [Fact]
  public void TryingAgain_PostsToTheRetryRoute()
  {
    var device = Detailed() with
    {
      FailedUpdate = new UpdateFailure { Version = "1.6.0", Reason = "x", At = DateTimeOffset.UtcNow },
    };
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, ManageUpdates: true));
    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));
    page.WaitForAssertion(() => Assert.Contains(page.FindAll("button"), x => x.TextContent.Trim() == "Try again"));

    _api.Respond(HttpStatusCode.OK);
    Button(page, "Try again").Click();

    page.WaitForAssertion(() => Assert.Equal($"POST /api/v1/devices/{device.Id}/update/retry", _api.Requests[1]));
    Assert.Contains("Asked the agent to try the update again", page.Markup);
  }

  [Fact]
  public void CancelingThePowerDialog_SendsNothing()
  {
    var device = Detailed();
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, ManagePower: true));
    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));
    page.WaitForAssertion(() => Assert.Contains(page.FindAll("button"), x => x.TextContent.Trim() == "Shutdown"));

    Button(page, "Shutdown").Click();
    Assert.Contains("Shut down device", page.Markup);

    page.FindAll(".sd-dialog button").Single(x => x.TextContent.Trim() == "Cancel").Click();

    Assert.DoesNotContain("Shut down device", page.Markup);
    Assert.Single(_api.Requests); // only the device's own load; nothing was sent
  }

  [Fact]
  public void WhenTheServerRefusesThePowerCommand_ShowsAnError()
  {
    var device = Detailed();
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, ManagePower: true));
    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));
    page.WaitForAssertion(() => Assert.Contains(page.FindAll("button"), x => x.TextContent.Trim() == "Shutdown"));
    Button(page, "Shutdown").Click();

    _api.Respond(HttpStatusCode.NotFound);
    page.FindAll(".sd-dialog button").Single(x => x.TextContent.Trim() == "Shut down").Click();

    page.WaitForAssertion(() => Assert.Contains("you may not manage its power", page.Markup));
  }

  [Fact]
  public void WithThePermissionOfflineAndAKnownMac_TheWakeButton_IsShown()
  {
    var device = Detailed() with { IsOnline = false };
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, SendWake: true));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Contains(page.FindAll("button"), x => x.TextContent.Trim() == "Wake"));
  }

  [Fact]
  public void WithoutThePermission_TheWakeButton_IsNotShown()
  {
    var device = Detailed() with { IsOnline = false };
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, SendWake: false));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Equal("FRONT-DESK", page.Find("h1").TextContent));
    Assert.DoesNotContain(page.FindAll("button"), x => x.TextContent.Trim() == "Wake");
  }

  [Fact]
  public void WithThePermission_ButOnline_TheWakeButton_IsNotShown()
  {
    var device = Detailed();
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, SendWake: true));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Equal("FRONT-DESK", page.Find("h1").TextContent));
    Assert.DoesNotContain(page.FindAll("button"), x => x.TextContent.Trim() == "Wake");
  }

  [Fact]
  public void WithThePermissionOffline_ButNoKnownMac_TheWakeButton_IsNotShown()
  {
    var device = Detailed() with { IsOnline = false, MacAddresses = [] };
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, SendWake: true));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Equal("FRONT-DESK", page.Find("h1").TextContent));
    Assert.DoesNotContain(page.FindAll("button"), x => x.TextContent.Trim() == "Wake");
  }

  [Fact]
  public void ClickingWake_SendsTheCommand_AndShowsConfirmation()
  {
    var device = Detailed() with { IsOnline = false };
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, SendWake: true));
    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));
    page.WaitForAssertion(() => Assert.Contains(page.FindAll("button"), x => x.TextContent.Trim() == "Wake"));

    _api.Respond(HttpStatusCode.OK);
    Button(page, "Wake").Click();

    page.WaitForAssertion(() => Assert.Contains("Wake packet sent", page.Markup));
    Assert.Equal($"POST /api/v1/devices/{device.Id}/wake", _api.Requests[1]);
  }

  [Fact]
  public void WhenTheServerRefusesTheWakeCommand_ShowsAnError()
  {
    var device = Detailed() with { IsOnline = false };
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, SendWake: true));
    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));
    page.WaitForAssertion(() => Assert.Contains(page.FindAll("button"), x => x.TextContent.Trim() == "Wake"));

    _api.Respond(HttpStatusCode.Conflict);
    Button(page, "Wake").Click();

    page.WaitForAssertion(() => Assert.Contains("No device on the same network is online", page.Markup));
    Assert.DoesNotContain("Wake packet sent", page.Markup);
  }

  [Fact]
  public void WithThePermissionAndOnline_TheLogsLink_IsShown()
  {
    var device = Detailed();
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, ReadLogs: true));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Contains(page.FindAll("a"), x => x.TextContent.Trim() == "Logs"));
  }

  [Fact]
  public void WithoutThePermission_TheLogsLink_IsNotShown()
  {
    var device = Detailed();
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, ReadLogs: false));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Equal("FRONT-DESK", page.Find("h1").TextContent));
    Assert.DoesNotContain("Logs", page.Markup);
  }

  [Fact]
  public void WithThePermission_ButOffline_TheLogsAreDisabled()
  {
    var device = Detailed() with { IsOnline = false };
    _api.RespondWith(device);
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, ReadLogs: true));

    var page = Render<DeviceDetails>(x => x.Add(p => p.Id, device.Id));

    page.WaitForAssertion(() => Assert.Contains(page.FindAll("button"), x => x.TextContent.Trim() == "Logs"));
    Assert.DoesNotContain(page.FindAll("a"), x => x.TextContent.Trim() == "Logs");
  }

  private static AngleSharp.Dom.IElement Button(IRenderedComponent<DeviceDetails> page, string text) =>
    page.FindAll("button").First(x => x.TextContent.Trim() == text);

  private static DeviceSummary Detailed() => SampleDevices.Sample("FRONT-DESK") with
  {
    DnsName = "front-desk.corp.local",
    AgentVersion = "0.2.0",
    LocalIpV4 = "10.0.0.20",
    PublicIpV4 = "203.0.113.7",
    MacAddresses = ["00155D012345", "00155D067890"],
    Disks = [new DiskInfo { Name = @"C:\", Label = "System", Format = "NTFS", SizeGb = 512, FreeGb = 302 }],
  };
}
