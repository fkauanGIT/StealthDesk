using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using StealthDesk.Contracts.Accounts;
using StealthDesk.Contracts.Devices;
using StealthDesk.Contracts.Onboarding;
using StealthDesk.Contracts.Permissions;
using StealthDesk.Web.Client.Accounts;
using StealthDesk.Web.Client.Devices;

namespace StealthDesk.Web.Client.Tests;

/// <summary>
/// The devices page's onboarding, once the server can tell it how far setup has come: finished steps show as done, the
/// line counts them, and the page can be skipped to the (still empty) device area.
/// </summary>
public class HomeOnboardingTests : AccountTestContext
{
  private static readonly Guid Tenant = Guid.NewGuid();

  public HomeOnboardingTests()
  {
    Services.AddSingleton<SessionGuard>();
    Services.AddSingleton<DeviceStore>();
    Services.AddSingleton<ILiveUpdates>(new FakeLiveUpdates());
    Services.AddSingleton<IDeviceHub>(new FakeDeviceHub());
    Services.AddSingleton(TimeProvider.System);
    JSInterop.Mode = JSRuntimeMode.Loose;
  }

  // Every step shown, but no right to read groups, so the page asks only for devices then onboarding.
  private static CurrentUser Me() => new()
  {
    Id = Guid.NewGuid(),
    Email = "admin@example.com",
    TenantId = Tenant,
    Permissions =
    [
      PermissionNames.DeviceRead,
      PermissionNames.AgentInstall,
      PermissionNames.TenantUsersWrite,
      PermissionNames.TenantPermissionsRead,
    ],
  };

  [Fact]
  public void AFinishedStep_ShowsAsDone_AndTheLineCountsIt()
  {
    Api.RespondWith(Me());
    Api.RespondWith(Array.Empty<DeviceSummary>());
    Api.RespondWith(new OnboardingStatus { HasDevice = true });

    var page = RenderPage<Pages.Home>();

    page.WaitForAssertion(() => Assert.Contains("1 of 3 steps done", page.Find(".sd-page-subtitle").TextContent));
    var done = Assert.Single(page.FindAll(".sd-step-done"));
    Assert.Equal("Done", done.TextContent.Trim());
    Assert.Contains("Add your first device", page.Find(".sd-onboarding-step--done").TextContent);
    // The two steps still open keep their buttons.
    Assert.Single(page.FindAll("a[href=invites]"));
    Assert.Single(page.FindAll("a[href=permissions]"));
  }

  [Fact]
  public void WithNothingDone_ItKeepsTheWelcomeLine()
  {
    Api.RespondWith(Me());
    Api.RespondWith(Array.Empty<DeviceSummary>());
    Api.RespondWith(new OnboardingStatus());

    var page = RenderPage<Pages.Home>();

    page.WaitForAssertion(() => Assert.Contains("No devices yet", page.Find(".sd-page-subtitle").TextContent));
    Assert.Empty(page.FindAll(".sd-step-done"));
    // The header's "Add device" and the first step's "Add a device" both point there.
    Assert.Equal(2, page.FindAll("a[href='devices/add']").Count);
  }

  [Fact]
  public void FinishLater_DropsTheOnboarding_AndShowsTheDeviceArea()
  {
    Api.RespondWith(Me());
    Api.RespondWith(Array.Empty<DeviceSummary>());
    Api.RespondWith(new OnboardingStatus { HasDevice = true });
    var page = RenderPage<Pages.Home>();
    page.WaitForAssertion(() => Assert.Single(page.FindAll(".sd-onboarding")));

    page.FindAll("button").Single(x => x.TextContent.Trim() == "Finish later and see devices").Click();

    Assert.Empty(page.FindAll(".sd-onboarding"));
    Assert.Single(page.FindAll(".sd-device-toolbar"));
    Assert.Contains("No devices connected yet", page.Markup);
  }

  private IRenderedComponent<CascadingAuthenticationState> RenderPage<TPage>()
    where TPage : Microsoft.AspNetCore.Components.IComponent =>
    Render<CascadingAuthenticationState>(x => x.AddChildContent<TPage>());
}
