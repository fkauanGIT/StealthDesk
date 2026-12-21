using System.Runtime.Versioning;

namespace StealthDesk.Agent.Windows.Service;

/// <summary>
/// The agent's Windows service operations, behind an interface so the installer's swap-and-restore flow can be tested
/// without a real service. <see cref="WindowsServiceManager"/> is the production implementation.
/// </summary>
public interface IServiceManager
{
  bool Exists(string serviceName);

  void CreateOrUpdate(AgentInstallation installation, string description);

  void Start(string serviceName);

  void Stop(string serviceName);

  void Delete(string serviceName);
}

/// <summary>Drives the real Windows service manager through <see cref="ServiceManager"/>.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsServiceManager : IServiceManager
{
  public bool Exists(string serviceName) => ServiceManager.Exists(serviceName);

  public void CreateOrUpdate(AgentInstallation installation, string description) => ServiceManager.CreateOrUpdate(installation, description);

  public void Start(string serviceName) => ServiceManager.Start(serviceName);

  public void Stop(string serviceName) => ServiceManager.Stop(serviceName);

  public void Delete(string serviceName) => ServiceManager.Delete(serviceName);
}
