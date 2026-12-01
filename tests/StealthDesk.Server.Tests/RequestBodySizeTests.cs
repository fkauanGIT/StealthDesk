using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace StealthDesk.Server.Tests;

/// <summary>
/// Proves the technique the upload endpoint uses to raise Kestrel's own request body limit (#319) actually works
/// against a real Kestrel instance. <see cref="ServerHost"/> hosts the real app on <c>TestServer</c>, which never
/// enforces Kestrel's limit at all, so a test built on it can't tell a raised limit from no limit in the first
/// place; this one runs a minimal host of its own, on a real socket, with nothing else StealthDesk needs mocked.
/// </summary>
public class RequestBodySizeTests
{
  private static CancellationToken Cancel => TestContext.Current.CancellationToken;

  // Comfortably past Kestrel's own default (30,000,000 bytes), and past what the endpoint declares as its limit
  // for this test, so either one left unraised would cut this request off.
  private const long OverKestrelsDefault = 31_000_000;

  [Fact]
  public async Task RaisingTheFeature_AcceptsABody_PastKestrelsOwnDefaultLimit()
  {
    await using var host = await RealKestrelHost.StartAsync(raiseLimit: true);
    using var client = host.CreateClient();
    using var content = new StreamContent(new RandomReadStream(OverKestrelsDefault));

    using var response = await client.PostAsync("/upload", content, Cancel);

    Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Cancel)}");
    Assert.Equal(OverKestrelsDefault.ToString(), await response.Content.ReadAsStringAsync(Cancel));
  }

  [Fact]
  public async Task WithoutRaisingTheFeature_KestrelRefusesTheSameBody()
  {
    await using var host = await RealKestrelHost.StartAsync(raiseLimit: false);
    using var client = host.CreateClient();
    using var content = new StreamContent(new RandomReadStream(OverKestrelsDefault));

    // Proves the first test isn't passing for some other reason: the same body, the same endpoint, only the
    // one line that sets IHttpMaxRequestBodySizeFeature removed, and Kestrel itself refuses it.
    try
    {
      using var response = await client.PostAsync("/upload", content, Cancel);
      Assert.False(response.IsSuccessStatusCode, "Kestrel's default limit should have refused this body.");
    }
    catch (HttpRequestException)
    {
      // Kestrel resets the connection once its limit is hit; the client sees this instead of a response, depending
      // on how much was already buffered. Either way is the refusal this test expects.
    }
  }

  /// <summary>A minimal endpoint, real Kestrel, nothing StealthDesk itself needs: just the one technique in #319.</summary>
  private sealed class RealKestrelHost : IAsyncDisposable
  {
    private readonly WebApplication _app;

    private RealKestrelHost(WebApplication app) => _app = app;

    public static async Task<RealKestrelHost> StartAsync(bool raiseLimit)
    {
      var builder = WebApplication.CreateBuilder();
      builder.WebHost.UseUrls("http://127.0.0.1:0");
      builder.Logging.ClearProviders();
      var app = builder.Build();

      app.MapPost("/upload", async (HttpContext context) =>
      {
        if (raiseLimit)
        {
          var sizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
          if (sizeFeature is { IsReadOnly: false })
          {
            // Chunked transfer encoding (no Content-Length, since the source stream can't report one up front, the
            // same as a browser's upload) counts its own framing bytes against the limit too: leave real headroom
            // over the payload, the same as the real setting (MaxUploadSizeBytes) leaves over any real upload.
            sizeFeature.MaxRequestBodySize = OverKestrelsDefault + 1_000_000;
          }
        }

        long total = 0;
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted)) > 0)
        {
          total += read;
        }

        return Results.Text(total.ToString());
      });

      await app.StartAsync();
      return new RealKestrelHost(app);
    }

    public HttpClient CreateClient() => new() { BaseAddress = new Uri(Address) };

    private string Address =>
      _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();
  }

  /// <summary>A read-only stream of <paramref name="length"/> bytes, generated as it's read: never holds the
  /// whole body in memory, the same as a real large upload wouldn't.</summary>
  private sealed class RandomReadStream : Stream
  {
    private readonly long _length;
    private long _remaining;

    public RandomReadStream(long length)
    {
      _length = length;
      _remaining = length;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => _length;
    public override long Position { get => _length - _remaining; set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count)
    {
      var toWrite = (int)Math.Min(count, _remaining);
      Array.Clear(buffer, offset, toWrite);
      _remaining -= toWrite;
      return toWrite;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
  }
}
