namespace StealthDesk.Web.Client.Devices;

/// <summary>
/// An <see cref="HttpClient"/> dedicated to device file uploads. It has no request timeout, so a large upload over a
/// slow link keeps going as long as it makes progress, instead of the shared client aborting it after 100 seconds.
/// </summary>
public sealed class FileUploadClient(HttpClient client)
{
  public HttpClient Client { get; } = client;
}
