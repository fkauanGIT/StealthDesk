using System.Net;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using StealthDesk.Contracts.Devices;
using StealthDesk.Contracts.Messaging;
using StealthDesk.Web.Client.Devices;
using StealthDesk.Web.Client.Pages;

namespace StealthDesk.Web.Client.Tests;

public class FileManagerPageTests : BunitContext
{
  private readonly FakeApi _api = new();
  private readonly FakeDeviceHub _hub = new();
  private readonly FakeLiveUpdates _live = new();
  private readonly FakeUploadStreaming _streaming = new();
  private readonly Guid _deviceId = Guid.NewGuid();

  public FileManagerPageTests()
  {
    Services.AddSingleton(_api.CreateClient());
    Services.AddSingleton(new FileUploadClient(_api.CreateClient()));
    Services.AddSingleton<DeviceStore>();
    Services.AddSingleton<ILiveUpdates>(_live);
    Services.AddSingleton<IDeviceHub>(_hub);
    Services.AddSingleton<IUploadStreaming>(_streaming);
    AddAuthorization();
    _live.Become(LiveState.Live);
  }

  [Fact]
  public void OpenedDirectly_ListsTheRootsEntries()
  {
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true,
    [
      new FileSystemEntry("Users", IsDirectory: true, SizeBytes: 0, DateTimeOffset.UtcNow),
      new FileSystemEntry("notes.txt", IsDirectory: false, SizeBytes: 2048, DateTimeOffset.UtcNow),
    ]));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));

    page.WaitForAssertion(() => Assert.Contains("Users", page.Markup));
    Assert.Contains("notes.txt", page.Markup);
    Assert.Contains("2 KB", page.Markup);
  }

  [Fact]
  public void ClickingAFolder_LoadsItsContents()
  {
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true,
      [new FileSystemEntry("Users", IsDirectory: true, SizeBytes: 0, DateTimeOffset.UtcNow)]));
    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.Contains("Users", page.Markup));

    _api.RespondWith(new DirectoryListing(@"C:\Users", Exists: true,
      [new FileSystemEntry("fkauan", IsDirectory: true, SizeBytes: 0, DateTimeOffset.UtcNow)]));
    page.FindAll("button").Single(x => x.TextContent.Trim() == "Users").Click();

    page.WaitForAssertion(() => Assert.Contains("fkauan", page.Markup));
    Assert.Contains(_api.Requests, x => x.Contains(Uri.EscapeDataString(@"C:\Users")));
  }

  [Fact]
  public void AFile_HasAPlainDownloadLink_AFolder_HasAZipOne()
  {
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true,
    [
      new FileSystemEntry("Users", IsDirectory: true, SizeBytes: 0, DateTimeOffset.UtcNow),
      new FileSystemEntry("notes.txt", IsDirectory: false, SizeBytes: 2048, DateTimeOffset.UtcNow),
    ]));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));

    page.WaitForAssertion(() => Assert.Contains("notes.txt", page.Markup));
    var links = page.FindAll("a").Where(x => x.GetAttribute("href")?.Contains("/files/download") == true).ToList();
    Assert.Equal(2, links.Count);

    var fileLink = links.Single(x => x.GetAttribute("href")!.Contains(Uri.EscapeDataString(@"C:\notes.txt")));
    Assert.Equal("Download", fileLink.TextContent.Trim());

    var folderLink = links.Single(x => x.GetAttribute("href")!.Contains(Uri.EscapeDataString(@"C:\Users")));
    Assert.Equal("Download as zip", folderLink.TextContent.Trim());
  }

  [Fact]
  public void TheUploadControl_ShowsOnlyWithThePermission()
  {
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, BrowseFiles: true, UploadFiles: false));
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));

    page.WaitForAssertion(() => Assert.Contains("Empty", page.Markup));
    Assert.Empty(page.FindAll("input[type=file]"));
  }

  [Fact]
  public void SelectingAFile_UploadsItToTheCurrentFolder_AndReloadsTheListing()
  {
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, BrowseFiles: true, UploadFiles: true));
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("input[type=file]")));

    _api.Respond(HttpStatusCode.OK);
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true,
      [new FileSystemEntry("note.txt", IsDirectory: false, SizeBytes: 5, DateTimeOffset.UtcNow)]));

    page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("hello", "note.txt"));

    page.WaitForAssertion(() => Assert.Contains("note.txt", page.Markup));
    Assert.Contains(_api.Requests, x => x.StartsWith("POST", StringComparison.Ordinal) && x.Contains("/files/upload"));
  }

  [Fact]
  public void AnUpload_StreamsStraightToTheServer_WhenTheBrowserSupportsIt()
  {
    _streaming.CanStream = true;
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, BrowseFiles: true, UploadFiles: true));
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("input[type=file]")));

    _api.Respond(HttpStatusCode.OK);
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));
    page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("hello", "note.txt"));

    page.WaitForAssertion(() => Assert.Contains(_api.Requests, x => x.Contains("/files/upload")));
    var upload = _api.Requests.Zip(_api.Streamed).Single(x => x.First.Contains("/files/upload"));
    Assert.True(upload.Second); // the request opted into browser streaming, so the file isn't buffered whole first
  }

  [Fact]
  public void AnUpload_BuffersAsBefore_WhenTheBrowserCannotStream()
  {
    _streaming.CanStream = false;
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, BrowseFiles: true, UploadFiles: true));
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("input[type=file]")));

    _api.Respond(HttpStatusCode.OK);
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));
    page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("hello", "note.txt"));

    page.WaitForAssertion(() => Assert.Contains(_api.Requests, x => x.Contains("/files/upload")));
    var upload = _api.Requests.Zip(_api.Streamed).Single(x => x.First.Contains("/files/upload"));
    Assert.False(upload.Second);
  }

  [Fact]
  public void AnUploadThatTimesOut_ShowsAMessage_InsteadOfLettingTheExceptionEscape()
  {
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, BrowseFiles: true, UploadFiles: true));
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("input[type=file]")));

    // The default HttpClient aborts at 100 s; the runtime surfaces that as a TaskCanceledException.
    _api.Fail(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing."));

    page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("hello", "big.bin"));

    page.WaitForAssertion(() => Assert.Contains("took too long", page.Markup));
    Assert.Contains(_api.Requests, x => x.StartsWith("POST", StringComparison.Ordinal) && x.Contains("/files/upload"));
  }

  [Fact]
  public void AnUploadTheDeviceRefuses_ShowsTheDevicesOwnReason_NotAGuessFromTheStatus()
  {
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, BrowseFiles: true, UploadFiles: true));
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("input[type=file]")));

    // The device refused the upload: the server relays its reason as a 409 ProblemDetails, which the page shows
    // verbatim instead of the old fixed "a file with that name already exists" it guessed from the status.
    _api.Respond(HttpStatusCode.Conflict, new { detail = "That name is reserved by Windows." });
    page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("hi", "whatever.txt"));

    page.WaitForAssertion(() => Assert.Contains("That name is reserved by Windows.", page.Markup));
    Assert.DoesNotContain("a file with that name already exists", page.Markup.ToLowerInvariant());
  }

  [Fact]
  public void AnUploadTheServerAnswers404_DoesNotClaimTheDeviceWentOffline_NorThatTheNameExists()
  {
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, BrowseFiles: true, UploadFiles: true));
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("input[type=file]")));

    // A 404 here carries no problem details: the device is unknown or off-limits, not offline. The page must not
    // dress it up as "went offline" or as the old fixed "a file with that name already exists".
    _api.Respond(HttpStatusCode.NotFound);
    page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("hi", "note.txt"));

    page.WaitForAssertion(() => Assert.Contains("isn't available", page.Markup));
    Assert.DoesNotContain("went offline", page.Markup);
    Assert.DoesNotContain("a file with that name already exists", page.Markup.ToLowerInvariant());
  }

  [Fact]
  public void TheNewFolderButton_ShowsOnlyWithTheUploadPermission()
  {
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, BrowseFiles: true, UploadFiles: false));
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));

    page.WaitForAssertion(() => Assert.Contains("Empty", page.Markup));
    Assert.DoesNotContain("New folder", page.Markup);
  }

  [Fact]
  public void CreatingANewFolder_PostsItsName_AndReloadsTheListing()
  {
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, BrowseFiles: true, UploadFiles: true));
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.Contains("New folder", page.Markup));
    page.FindAll("button").Single(x => x.TextContent.Trim() == "New folder").Click();

    page.Find("#new-folder-name").Input("Reports");
    _api.Respond(HttpStatusCode.OK);
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true,
      [new FileSystemEntry("Reports", IsDirectory: true, SizeBytes: 0, DateTimeOffset.UtcNow)]));
    page.FindAll("button").Single(x => x.TextContent.Trim() == "Create").Click();

    page.WaitForAssertion(() => Assert.Contains("Reports", page.Markup));
    Assert.Contains(_api.Requests, x =>
      x.StartsWith("POST", StringComparison.Ordinal) && x.Contains("/files/directories") && x.Contains(Uri.EscapeDataString("Reports")));
  }

  [Fact]
  public void CreatingAFolderTheDeviceRefuses_ShowsTheDevicesOwnReason_NotAGuessFromTheStatus()
  {
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, BrowseFiles: true, UploadFiles: true));
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.Contains("New folder", page.Markup));
    page.FindAll("button").Single(x => x.TextContent.Trim() == "New folder").Click();
    page.Find("#new-folder-name").Input("CON");

    _api.Respond(HttpStatusCode.Conflict, new { detail = "That name is reserved by Windows." });
    page.FindAll("button").Single(x => x.TextContent.Trim() == "Create").Click();

    page.WaitForAssertion(() => Assert.Contains("That name is reserved by Windows.", page.Markup));
    Assert.DoesNotContain("already exists, or the folder", page.Markup);
  }

  [Fact]
  public void TheDeleteButton_ShowsOnlyWithTheUploadPermission()
  {
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, BrowseFiles: true, UploadFiles: false));
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true,
      [new FileSystemEntry("notes.txt", IsDirectory: false, SizeBytes: 5, DateTimeOffset.UtcNow)]));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));

    page.WaitForAssertion(() => Assert.Contains("notes.txt", page.Markup));
    Assert.DoesNotContain("Delete", page.Markup);
  }

  [Fact]
  public void DeletingAnEntry_AsksForConfirmation_AndOnlyDeletesWhenConfirmed()
  {
    _hub.Actions = GatewayReply.Accept(new DeviceActions(UseTerminal: false, BrowseFiles: true, UploadFiles: true));
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true,
      [new FileSystemEntry("notes.txt", IsDirectory: false, SizeBytes: 5, DateTimeOffset.UtcNow)]));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.Contains("notes.txt", page.Markup));
    page.FindAll("button").Single(x => x.TextContent.Trim() == "Delete").Click();

    page.WaitForAssertion(() => Assert.Contains("Delete this?", page.Markup));
    page.Find(".sd-dialog").QuerySelectorAll("button").Single(x => x.TextContent.Trim() == "Cancel").Click();
    page.WaitForAssertion(() => Assert.DoesNotContain("Delete this?", page.Markup));
    Assert.DoesNotContain(_api.Requests, x => x.StartsWith("DELETE", StringComparison.Ordinal));

    page.FindAll("button").Single(x => x.TextContent.Trim() == "Delete").Click();
    page.WaitForAssertion(() => Assert.Contains("Delete this?", page.Markup));
    _api.Respond(HttpStatusCode.OK);
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));
    page.Find(".sd-dialog").QuerySelectorAll("button").Single(x => x.TextContent.Trim() == "Delete").Click();

    page.WaitForAssertion(() => Assert.Contains("Empty", page.Markup));
    Assert.Contains(_api.Requests, x =>
      x.StartsWith("DELETE", StringComparison.Ordinal) && x.Contains(Uri.EscapeDataString(@"C:\notes.txt")));
  }

  [Fact]
  public void AMissingFolder_SaysNotFound()
  {
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\gone", Exists: false, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));

    page.WaitForAssertion(() => Assert.Contains("Not found", page.Markup));
  }

  [Fact]
  public void TheDrivePicker_ListsTheDevicesDrives_AndOpensOneOnClick()
  {
    _api.RespondWith(DeviceWithDrives());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.Contains("Empty", page.Markup));
    // Both drives from the device's inventory show, labelled with their free space.
    Assert.Contains("120 GB free", page.Markup);
    Assert.Contains("D: Data", page.Markup);

    _api.RespondWith(new DirectoryListing(@"D:\", Exists: true,
      [new FileSystemEntry("Projects", IsDirectory: true, SizeBytes: 0, DateTimeOffset.UtcNow)]));
    page.FindAll("button.sd-chip").Single(x => x.TextContent.Contains("D:")).Click();

    page.WaitForAssertion(() => Assert.Contains("Projects", page.Markup));
    Assert.Contains(_api.Requests, x => x.Contains(Uri.EscapeDataString(@"D:\")));
  }

  [Fact]
  public void ThePathBox_OpensATypedPath()
  {
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true, []));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.Contains("Empty", page.Markup));

    // A path the drive picker would never list (a USB stick): the box reaches it all the same.
    _api.RespondWith(new DirectoryListing(@"E:\usb", Exists: true,
      [new FileSystemEntry("photo.jpg", IsDirectory: false, SizeBytes: 10, DateTimeOffset.UtcNow)]));
    page.Find("#path-box").Input(@"E:\usb");
    page.Find("form.sd-path-box").Submit();

    page.WaitForAssertion(() => Assert.Contains("photo.jpg", page.Markup));
    Assert.Contains(_api.Requests, x => x.Contains(Uri.EscapeDataString(@"E:\usb")));
  }

  [Fact]
  public void TheOpenFolderIsTakenFromTheUrl_SoAReloadReturnsToIt()
  {
    var nav = Services.GetRequiredService<NavigationManager>();
    nav.NavigateTo($"devices/{_deviceId}/files?path={Uri.EscapeDataString(@"C:\Users")}");

    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\Users", Exists: true,
      [new FileSystemEntry("fkauan", IsDirectory: true, SizeBytes: 0, DateTimeOffset.UtcNow)]));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));

    // The page opens straight at the folder the URL names, not the root.
    page.WaitForAssertion(() => Assert.Contains("fkauan", page.Markup));
    Assert.Contains(_api.Requests, x => x.Contains(Uri.EscapeDataString(@"C:\Users")));
  }

  [Fact]
  public void OpeningAFolder_PutsItInTheUrl()
  {
    _api.RespondWith(Device());
    _api.RespondWith(new DirectoryListing(@"C:\", Exists: true,
      [new FileSystemEntry("Users", IsDirectory: true, SizeBytes: 0, DateTimeOffset.UtcNow)]));

    var page = Render<FileManagerPage>(x => x.Add(p => p.Id, _deviceId));
    page.WaitForAssertion(() => Assert.Contains("Users", page.Markup));

    _api.RespondWith(new DirectoryListing(@"C:\Users", Exists: true, []));
    page.FindAll("button").Single(x => x.TextContent.Trim() == "Users").Click();

    var nav = Services.GetRequiredService<NavigationManager>();
    page.WaitForAssertion(() => Assert.Contains(Uri.EscapeDataString(@"C:\Users"), nav.Uri));
  }

  private DeviceSummary Device() => new()
  {
    Id = _deviceId,
    Name = "FRONT-DESK",
    IsOnline = true,
  };

  private DeviceSummary DeviceWithDrives() => new()
  {
    Id = _deviceId,
    Name = "FRONT-DESK",
    IsOnline = true,
    Disks =
    [
      new DiskInfo { Name = @"C:\", Label = "", Format = "NTFS", SizeGb = 256, FreeGb = 120 },
      new DiskInfo { Name = @"D:\", Label = "Data", Format = "NTFS", SizeGb = 1024, FreeGb = 50 },
    ],
  };

  private sealed class FakeUploadStreaming : IUploadStreaming
  {
    public bool CanStream { get; set; }

    public Task<bool> CanStreamAsync() => Task.FromResult(CanStream);
  }
}
