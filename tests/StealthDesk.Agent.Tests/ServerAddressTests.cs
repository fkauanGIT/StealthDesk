using StealthDesk.Agent.Core.Connection;

namespace StealthDesk.Agent.Tests;

/// <summary>The rule for a server address: HTTPS anywhere, plain HTTP only to this machine.</summary>
public class ServerAddressTests
{
  [Theory]
  [InlineData("https://desk.example.com")]
  [InlineData("https://desk.example.com:8443/")]
  [InlineData("https://192.0.2.10")]
  [InlineData("http://localhost:5099")]
  [InlineData("http://127.0.0.1:8080")]
  [InlineData("http://[::1]:8080")]
  public void ASafeAddress_HasNoReason(string address)
  {
    Assert.Null(ServerAddress.InsecureReason(new Uri(address)));
  }

  [Theory]
  [InlineData("http://desk.example.com")]
  [InlineData("http://192.0.2.10:8080")]
  public void ARemotePlainHttpAddress_IsRefused_NamingHttpsAndTheAddress(string address)
  {
    var reason = ServerAddress.InsecureReason(new Uri(address));

    Assert.NotNull(reason);
    Assert.Contains("https", reason, StringComparison.Ordinal);
    Assert.Contains(address, reason, StringComparison.Ordinal);
  }

  [Fact]
  public void ANonWebAddress_IsRefused()
  {
    Assert.NotNull(ServerAddress.InsecureReason(new Uri("ftp://desk.example.com")));
  }
}
