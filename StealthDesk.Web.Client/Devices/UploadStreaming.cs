using Microsoft.JSInterop;

namespace StealthDesk.Web.Client.Devices;

/// <summary>Tells whether this browser can stream an upload body straight to the server, through upload.js.</summary>
public interface IUploadStreaming
{
  /// <summary>
  /// True when the browser can stream a fetch request body (Chromium over an HTTP/2 or HTTP/3 connection); false when
  /// the caller must buffer the whole file first, as every browser did before. Never throws: a failure means false.
  /// </summary>
  Task<bool> CanStreamAsync();
}

public sealed class UploadStreaming(IJSRuntime js) : IUploadStreaming, IAsyncDisposable
{
  private Task<IJSObjectReference>? _module;

  public async Task<bool> CanStreamAsync()
  {
    try
    {
      return await (await ModuleAsync()).InvokeAsync<bool>("canStreamUpload");
    }
    catch (JSException)
    {
      // Some browser without the API we feature-test for; buffer the file instead.
      return false;
    }
  }

  public async ValueTask DisposeAsync()
  {
    if (_module is not null)
    {
      try
      {
        await (await _module).DisposeAsync();
      }
      catch (JSDisconnectedException)
      {
        // The page is already gone.
      }
    }
  }

  private Task<IJSObjectReference> ModuleAsync() =>
    _module ??= js.InvokeAsync<IJSObjectReference>("import", "./js/upload.js").AsTask();
}
