using System.Net.Http.Json;
using StealthDesk.Contracts;
using StealthDesk.Contracts.Onboarding;

namespace StealthDesk.Web.Client.Onboarding;

/// <summary>The tenant's getting-started progress, for the devices page's onboarding. A nicety: a failure just leaves the steps open.</summary>
public sealed class OnboardingApi(HttpClient http)
{
  public async Task<OnboardingStatus?> StatusAsync(Guid tenantId)
  {
    try
    {
      using var response = await http.GetAsync($"{Routes.Onboarding}?tenantId={tenantId}");
      return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<OnboardingStatus>() : null;
    }
    catch
    {
      return null;
    }
  }
}
