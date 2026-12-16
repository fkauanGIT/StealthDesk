using StealthDesk.Web.Server.Devices;
using StealthDesk.Web.Server.Persistence;

namespace StealthDesk.Server.Tests;

/// <summary>Turning a stored device into the summary the API returns: the failed update and whether the agent is behind.</summary>
public class DeviceSummaryTests
{
  [Fact]
  public void CarriesTheFailedUpdate_WhenOneIsStored()
  {
    var at = DateTimeOffset.UtcNow.AddMinutes(-5);
    var summary = DeviceEndpoints.ToSummary(new DeviceRecord
    {
      AgentVersion = "1.5.0",
      FailedUpdateVersion = "1.6.0",
      FailedUpdateReason = "The build wasn't signed by a trusted key.",
      FailedUpdateAt = at,
    });

    Assert.NotNull(summary.FailedUpdate);
    Assert.Equal("1.6.0", summary.FailedUpdate.Version);
    Assert.Equal("The build wasn't signed by a trusted key.", summary.FailedUpdate.Reason);
    Assert.Equal(at, summary.FailedUpdate.At);
  }

  [Fact]
  public void HasNoFailedUpdate_WhenNoneIsStored()
  {
    var summary = DeviceEndpoints.ToSummary(new DeviceRecord { AgentVersion = "1.5.0" });

    Assert.Null(summary.FailedUpdate);
  }

  [Fact]
  public void IsOutdated_WhenTheAgentIsOlderThanThisServersBuild()
  {
    // 0.0.1 is below any real product version, so this device always reads as behind.
    var summary = DeviceEndpoints.ToSummary(new DeviceRecord { AgentVersion = "0.0.1" });

    Assert.True(summary.IsOutdated);
  }

  [Fact]
  public void IsNotOutdated_WhenTheAgentIsAtLeastAsNewAsTheServer()
  {
    // Far above any product version, so this device is never behind.
    var summary = DeviceEndpoints.ToSummary(new DeviceRecord { AgentVersion = "9999.0.0" });

    Assert.False(summary.IsOutdated);
  }

  [Fact]
  public void IsNotOutdated_WhenTheVersionIsUnknown()
  {
    // A device that hasn't reported a version yet shouldn't be flagged as behind.
    var summary = DeviceEndpoints.ToSummary(new DeviceRecord { AgentVersion = "" });

    Assert.False(summary.IsOutdated);
  }
}
