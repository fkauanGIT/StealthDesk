using System.Net;
using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using StealthDesk.Contracts;
using StealthDesk.Contracts.Devices;
using StealthDesk.Contracts.Onboarding;
using StealthDesk.Contracts.Permissions;
using StealthDesk.Web.Client.Accounts;
using StealthDesk.Web.Client.Devices;
using StealthDesk.Web.Client.Pages;

namespace StealthDesk.Web.Client.Tests;

public class HomeTests : BunitContext
{
  private readonly FakeApi _api = new();
  private readonly FakeLiveUpdates _live = new();
  private readonly Bunit.TestDoubles.BunitAuthorizationContext _auth;

  public HomeTests()
  {
    _auth = AddAuthorization();
    _auth.SetAuthorized("tech@example.com");
    Services.AddSingleton(_api.CreateClient());
    Services.AddSingleton<DeviceStore>();
    Services.AddSingleton<StealthDesk.Web.Client.DeviceGroups.DeviceGroupApi>();
    Services.AddSingleton<StealthDesk.Web.Client.Onboarding.OnboardingApi>();
    Services.AddSingleton<ILiveUpdates>(_live);
  }

  private DeviceStore Store => Services.GetRequiredService<DeviceStore>();

  [Fact]
  public void WhileWaitingForTheServer_ShowsLoading()
  {
    var page = Render<Home>();

    Assert.Contains("Loading devices", page.Markup);
    Assert.Empty(page.FindAll(".sd-device-card"));
  }

  [Fact]
  public void NoDevices_SaysSoInsteadOfAnEmptyGrid()
  {
    _api.RespondWith(Array.Empty<DeviceSummary>());

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Contains("No devices yet", page.Markup));
    Assert.Empty(page.FindAll(".sd-device-card"));
    Assert.Empty(page.FindAll("table"));
  }

  [Fact]
  public void NoDevices_GuidesTheFirstSteps_ThisUserMayTake()
  {
    _auth.SetPolicies(PermissionPolicies.For(PermissionNames.AgentInstall), PermissionPolicies.For(PermissionNames.TenantUsersWrite));
    _api.RespondWith(Array.Empty<DeviceSummary>());

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Contains("Get started", page.Markup));
    Assert.Equal(["Add your first device", "Bring in your team"], page.FindAll(".sd-onboarding-step strong").Select(x => x.TextContent));
    Assert.Equal(2, page.FindAll("a[href='devices/add']").Count);
    Assert.Single(page.FindAll("a[href=invites]"));
    Assert.Empty(page.FindAll("a[href=permissions]"));
  }

  [Fact]
  public void WithoutInstallingAgents_NoOneIsOfferedToAddADevice_ButCanStillInvite()
  {
    _auth.SetPolicies(PermissionPolicies.For(PermissionNames.TenantUsersWrite));
    _api.RespondWith(Array.Empty<DeviceSummary>());

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Contains("Ask someone who can install agents", page.Markup));
    Assert.Empty(page.FindAll("a[href='devices/add']"));
    Assert.Single(page.FindAll("a[href=invites]"));
  }

  [Fact]
  public void Devices_AreShownAsCards_WithTheirUsage()
  {
    _api.RespondWith(new[] { SampleDevices.Sample("FRONT-DESK") });

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Single(page.FindAll(".sd-device-card")));
    var card = page.Find(".sd-device-card");
    Assert.Equal("FRONT-DESK", page.Find(".sd-device-card-name").TextContent);
    Assert.Equal("Microsoft Windows 11 Pro", page.Find(".sd-device-card-os").TextContent);
    Assert.Contains("alice, bob", card.TextContent);
    Assert.Contains("8 / 16 GB", card.TextContent);
  }

  [Fact]
  public void TheView_CanSwitchFromCardsToATable()
  {
    _api.RespondWith(new[] { SampleDevices.Sample("FRONT-DESK") });
    var page = Render<Home>();
    page.WaitForAssertion(() => Assert.Single(page.FindAll(".sd-device-card")));

    page.FindAll(".sd-view-toggle button").Single(x => x.GetAttribute("aria-label") == "List view").Click();

    Assert.Single(page.FindAll("tbody tr"));
    Assert.Empty(page.FindAll(".sd-device-card"));
    Assert.Equal("FRONT-DESK", page.Find("tbody a").TextContent);
  }

  [Fact]
  public void Subtitle_SummarisesHowManyAreOnline_AndNeedUpdates()
  {
    var outdated = SampleDevices.Sample("OLD", isOnline: false) with { IsOutdated = true };
    _api.RespondWith(new[] { SampleDevices.Sample("A", isOnline: true), SampleDevices.Sample("B", isOnline: true), outdated });

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Contains("2 of 3 online", page.Find(".sd-page-subtitle").TextContent));
    Assert.Contains("1 need an update", page.Find(".sd-page-subtitle").TextContent);
  }

  [Fact]
  public void FilterChips_CarryTheirOwnCounts()
  {
    _api.RespondWith(new[] { SampleDevices.Sample("A", isOnline: true), SampleDevices.Sample("B", isOnline: true), SampleDevices.Sample("C", isOnline: false) });

    var page = Render<Home>();

    // Chips are All, Online, Offline, Needs update in that order.
    page.WaitForAssertion(() => Assert.Equal(["3", "2", "1", "0"], page.FindAll(".sd-filter-chip-count").Select(x => x.TextContent)));
  }

  [Fact]
  public void StatusChip_ShowsOnlyTheChosenDevices()
  {
    _api.RespondWith(new[] { SampleDevices.Sample("A-ONLINE", isOnline: true), SampleDevices.Sample("B-OFFLINE", isOnline: false) });
    var page = Render<Home>();
    page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".sd-device-card").Count));

    page.FindAll(".sd-filter-chip").Single(x => x.TextContent.StartsWith("Offline", StringComparison.Ordinal)).Click();

    Assert.Equal("B-OFFLINE", page.Find(".sd-device-card-name").TextContent);
    Assert.Single(page.FindAll(".sd-device-card"));
    Assert.Equal("true", page.FindAll(".sd-filter-chip").Single(x => x.TextContent.StartsWith("Offline", StringComparison.Ordinal)).GetAttribute("aria-pressed"));
  }

  [Theory]
  [InlineData("front")]
  [InlineData("bob")]
  [InlineData("10.0.0.20")]
  public void Search_MatchesNameUserOrAddress(string term)
  {
    var front = SampleDevices.Sample("FRONT-DESK") with { LocalIpV4 = "10.0.0.20", LoggedOnUsers = ["bob"] };
    var other = SampleDevices.Sample("BACK-OFFICE") with { LocalIpV4 = "10.0.0.30", LoggedOnUsers = ["carol"] };
    _api.RespondWith(new[] { front, other });
    var page = Render<Home>();
    page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".sd-device-card").Count));

    page.Find("#device-search").Input(term);

    Assert.Equal("FRONT-DESK", Assert.Single(page.FindAll(".sd-device-card-name")).TextContent);
  }

  [Fact]
  public void SearchWithoutMatches_SaysSo()
  {
    _api.RespondWith(new[] { SampleDevices.Sample("FRONT-DESK") });
    var page = Render<Home>();
    page.WaitForAssertion(() => Assert.Single(page.FindAll(".sd-device-card")));

    page.Find("#device-search").Input("nothing-like-this");

    Assert.Contains("No devices match", page.Markup);
    Assert.Empty(page.FindAll(".sd-device-card"));
  }

  [Fact]
  public void OfflineDevice_DoesNotShowStaleCpuAndMemory()
  {
    _api.RespondWith(new[] { SampleDevices.Sample("WAREHOUSE", isOnline: false) });

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Single(page.FindAll(".sd-device-card")));
    var meters = page.FindAll(".sd-device-card [role=meter]").Select(x => x.GetAttribute("aria-label")).ToList();
    Assert.Equal(["Storage use"], meters);
  }

  [Fact]
  public void DeviceName_LinksToItsDetails()
  {
    var device = SampleDevices.Sample("FRONT-DESK");
    _api.RespondWith(new[] { device });

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Equal($"devices/{device.Id}", page.Find(".sd-device-card-name").GetAttribute("href")));
  }

  [Fact]
  public void Status_IsShownWithTextNotOnlyColor()
  {
    _api.RespondWith(new[] { SampleDevices.Sample("A-ONLINE", isOnline: true), SampleDevices.Sample("B-OFFLINE", isOnline: false) });

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".sd-device-card-state").Count));
    var states = page.FindAll(".sd-device-card-state");
    Assert.Equal("Online", states[0].TextContent);
    Assert.Contains("sd-device-card-state--online", states[0].ClassList);
    Assert.Equal("Offline", states[1].TextContent);
    Assert.Contains("sd-device-card-state--offline", states[1].ClassList);
  }

  [Fact]
  public void AFailedUpdate_IsFlaggedOnTheCard()
  {
    var failed = SampleDevices.Sample("PC") with
    {
      FailedUpdate = new UpdateFailure { Version = "1.6.0", Reason = "The build wasn't signed by a trusted key.", At = DateTimeOffset.UtcNow },
    };
    _api.RespondWith(new[] { failed });

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Contains("Update failed", page.Find(".sd-device-card").TextContent));
  }

  [Fact]
  public void AnOutdatedAgent_IsFlaggedOnTheCard()
  {
    _api.RespondWith(new[] { SampleDevices.Sample("PC") with { IsOutdated = true } });

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Contains("Outdated", page.Find(".sd-device-card").TextContent));
  }

  [Fact]
  public void NeedsUpdateChip_ShowsOnlyDevicesToLookAt()
  {
    var failed = SampleDevices.Sample("FAILED") with
    {
      FailedUpdate = new UpdateFailure { Version = "1.6.0", Reason = "x", At = DateTimeOffset.UtcNow },
    };
    _api.RespondWith(new[] { SampleDevices.Sample("HEALTHY"), failed, SampleDevices.Sample("OLD") with { IsOutdated = true } });
    var page = Render<Home>();
    page.WaitForAssertion(() => Assert.Equal(3, page.FindAll(".sd-device-card").Count));

    page.FindAll(".sd-filter-chip").Single(x => x.TextContent.StartsWith("Needs update", StringComparison.Ordinal)).Click();

    Assert.Equal(2, page.FindAll(".sd-device-card").Count);
    Assert.DoesNotContain("HEALTHY", page.Find(".sd-device-grid").TextContent);
  }

  [Fact]
  public void SetupBanner_NudgesToFinish_WithoutShowingTheChecklistOnTheGrid()
  {
    _auth.SetClaims(new Claim(ServerAuthenticationState.TenantIdClaim, Guid.NewGuid().ToString()));
    _api.RespondWith(new[] { SampleDevices.Sample("PC") });
    _api.Respond(HttpStatusCode.OK, new OnboardingStatus { HasDevice = true });

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Single(page.FindAll(".sd-setup-banner")));
    Assert.Contains("1 of 3 done", page.Find(".sd-setup-banner").TextContent);
    // The devices screen stays: the checklist is on its own screen, not here.
    Assert.Single(page.FindAll(".sd-device-card"));
    Assert.Empty(page.FindAll(".sd-onboarding"));
  }

  [Fact]
  public void Continue_OpensTheOnboardingScreen_AndBackReturnsToDevices()
  {
    _auth.SetClaims(new Claim(ServerAuthenticationState.TenantIdClaim, Guid.NewGuid().ToString()));
    _api.RespondWith(new[] { SampleDevices.Sample("PC") });
    _api.Respond(HttpStatusCode.OK, new OnboardingStatus { HasDevice = true });
    var page = Render<Home>();
    page.WaitForAssertion(() => Assert.Single(page.FindAll(".sd-setup-banner")));

    page.Find(".sd-setup-banner-continue").Click();

    // Onboarding screen only: no devices, no banner.
    Assert.Single(page.FindAll(".sd-onboarding"));
    Assert.Empty(page.FindAll(".sd-device-card"));
    Assert.Empty(page.FindAll(".sd-setup-banner"));

    page.FindAll(".sd-onboarding-skip").Single(x => x.TextContent.Contains("Back to devices", StringComparison.Ordinal)).Click();

    Assert.Single(page.FindAll(".sd-device-card"));
    Assert.Empty(page.FindAll(".sd-onboarding"));
  }

  [Fact]
  public void SetupBanner_IsGone_OnceEveryStepIsDone()
  {
    _auth.SetClaims(new Claim(ServerAuthenticationState.TenantIdClaim, Guid.NewGuid().ToString()));
    _api.RespondWith(new[] { SampleDevices.Sample("PC") });
    _api.Respond(HttpStatusCode.OK, new OnboardingStatus { HasDevice = true, HasTeam = true, HasPermissions = true });

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Contains(_api.Requests, r => r.Contains("onboarding", StringComparison.Ordinal)));
    Assert.Empty(page.FindAll(".sd-setup-banner"));
    Assert.Empty(page.FindAll(".sd-onboarding"));
  }

  [Fact]
  public void SetupBanner_CanBeDismissed()
  {
    _auth.SetClaims(new Claim(ServerAuthenticationState.TenantIdClaim, Guid.NewGuid().ToString()));
    _api.RespondWith(new[] { SampleDevices.Sample("PC") });
    _api.Respond(HttpStatusCode.OK, new OnboardingStatus { HasDevice = true });
    var page = Render<Home>();
    page.WaitForAssertion(() => Assert.Single(page.FindAll(".sd-setup-banner")));

    page.Find(".sd-onboarding-dismiss").Click();

    Assert.Empty(page.FindAll(".sd-setup-banner"));
  }

  [Fact]
  public void ServerError_ShowsAnErrorInsteadOfLoadingForever()
  {
    _api.Respond(HttpStatusCode.NotFound);

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Single(page.FindAll(".sd-alert--danger")));
    Assert.DoesNotContain("Loading devices", page.Markup);
  }

  [Fact]
  public void ResponseThatIsNotJson_ShowsAnError()
  {
    _api.RespondWithHtml();

    var page = Render<Home>();

    page.WaitForAssertion(() => Assert.Single(page.FindAll(".sd-alert--danger")));
  }

  [Fact]
  public void Opening_StartsLiveUpdates()
  {
    Render<Home>();

    Assert.True(_live.Started);
  }

  [Fact]
  public void PushedChange_UpdatesTheCardWithoutReloading()
  {
    var device = SampleDevices.Sample("FRONT-DESK", isOnline: true);
    _api.RespondWith(new[] { device });
    var page = Render<Home>();
    page.WaitForAssertion(() => Assert.Equal("Online", page.Find(".sd-device-card-state").TextContent));

    Store.Apply(device with { IsOnline = false, LastSeen = device.LastSeen.AddMinutes(1) });

    page.WaitForAssertion(() => Assert.Equal("Offline", page.Find(".sd-device-card-state").TextContent));
    Assert.Single(page.FindAll(".sd-device-card"));
  }

  [Fact]
  public void PushedNewDevice_IsAddedToTheGrid()
  {
    _api.RespondWith(Array.Empty<DeviceSummary>());
    var page = Render<Home>();
    page.WaitForAssertion(() => Assert.Contains("No devices yet", page.Markup));

    Store.Apply(SampleDevices.Sample("NEW-PC"));

    page.WaitForAssertion(() => Assert.Single(page.FindAll(".sd-device-card")));
    Assert.Contains("NEW-PC", page.Find(".sd-device-grid").TextContent);
  }

  [Theory]
  [InlineData(LiveState.Connecting, "Connecting...", "sd-status--neutral")]
  [InlineData(LiveState.Live, "Live", "sd-status--live")]
  [InlineData(LiveState.Reconnecting, "Reconnecting...", "sd-status--warning")]
  public void Indicator_ShowsTheConnectionWithText(LiveState state, string text, string color)
  {
    var page = Render<Home>();

    _live.Become(state);

    page.WaitForAssertion(() => Assert.Equal(text, page.Find(".live-indicator").TextContent));
    Assert.Contains(color, page.Find(".live-indicator").ClassList);
  }
}
