using StealthDesk.Contracts.Agents;

namespace StealthDesk.Shared.Tests;

/// <summary>
/// Pins the one rule for comparing agent versions. The agent's self-update decision, the server's "outdated" badge and
/// its failed-update clearing all call <see cref="AgentVersion.Normalize"/>, so they must sort versions the same way.
/// A change here should be deliberate, not an accident in one of those three places.
/// </summary>
public sealed class AgentVersionTests
{
  [Fact]
  public void TwoAndFourPartForms_OfTheSameVersion_AreEqual()
  {
    Assert.Equal(AgentVersion.Normalize("1.5.0.0"), AgentVersion.Normalize("1.5"));
    Assert.Equal(AgentVersion.Normalize("1.5.0"), AgentVersion.Normalize("1.5"));
  }

  [Fact]
  public void TheRevision_IsIgnored()
  {
    Assert.Equal(AgentVersion.Normalize("1.5.0"), AgentVersion.Normalize("1.5.0.9"));
  }

  [Fact]
  public void AHigherBuild_SortsAbove()
  {
    Assert.True(AgentVersion.Normalize("1.6.1") > AgentVersion.Normalize("1.6.0"));
    Assert.True(AgentVersion.Normalize("1.6.0") > AgentVersion.Normalize("1.5.9"));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("not-a-version")]
  [InlineData("1")]
  public void AnythingUnparseable_IsTheLowestVersion(string? value)
  {
    Assert.Equal(new Version(0, 0, 0), AgentVersion.Normalize(value));
    // So it never looks newer than a real version.
    Assert.True(AgentVersion.Normalize(value) < AgentVersion.Normalize("1.0.0"));
  }
}
