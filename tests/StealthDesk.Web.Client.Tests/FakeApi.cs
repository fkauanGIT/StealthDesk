using System.Net;
using System.Net.Http.Json;
using System.Text;

namespace StealthDesk.Web.Client.Tests;

/// <summary>
/// Stands in for the server: each request gets the next response the test chose, waiting for it if there's none yet.
/// </summary>
internal sealed class FakeApi : HttpMessageHandler
{
  private readonly Lock _gate = new();
  private readonly Queue<object> _ready = new(); // each item is an HttpResponseMessage or an Exception to throw
  private TaskCompletionSource<HttpResponseMessage>? _waiting;

  public void Respond(HttpStatusCode status) => Send(new HttpResponseMessage(status));

  /// <summary>Makes the next request throw, e.g. a <see cref="TaskCanceledException"/> like a client timeout.</summary>
  public void Fail(Exception error) => Send(error);

  public void Respond<T>(HttpStatusCode status, T body) =>
    Send(new HttpResponseMessage(status) { Content = JsonContent.Create(body) });

  /// <summary>Requests the fake received, in order, as "METHOD path?query".</summary>
  public IReadOnlyList<string> Requests => [.. _requests];

  private readonly System.Collections.Concurrent.ConcurrentQueue<string> _requests = new();

  /// <summary>The bodies the fake received, in order; empty for requests without one.</summary>
  public IReadOnlyList<string> Bodies => [.. _bodies];

  private readonly System.Collections.Concurrent.ConcurrentQueue<string> _bodies = new();

  /// <summary>For each request, in order, whether it opted into browser request streaming.</summary>
  public IReadOnlyList<bool> Streamed => [.. _streamed];

  private readonly System.Collections.Concurrent.ConcurrentQueue<bool> _streamed = new();

  public void RespondWith<T>(T body) =>
    Send(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });

  public void RespondWithHtml() =>
    Send(new HttpResponseMessage(HttpStatusCode.OK)
    {
      Content = new StringContent("<!DOCTYPE html><html></html>", Encoding.UTF8, "text/html"),
    });

  public void RespondWithText(string text) =>
    Send(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "text/plain") });

  public HttpClient CreateClient() => new(this) { BaseAddress = new Uri("http://localhost/") };

  protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    _requests.Enqueue($"{request.Method} {request.RequestUri!.PathAndQuery}");
    _bodies.Enqueue(request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult() ?? string.Empty);
    _streamed.Enqueue(((IDictionary<string, object?>)request.Options)
      .Any(x => x.Key.Contains("Streaming", StringComparison.OrdinalIgnoreCase) && x.Value is true));
    lock (_gate)
    {
      if (_ready.TryDequeue(out var next))
      {
        return next is Exception error
          ? Task.FromException<HttpResponseMessage>(error)
          : Task.FromResult((HttpResponseMessage)next);
      }

      _waiting = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
      return _waiting.Task;
    }
  }

  private void Send(object response) // an HttpResponseMessage or an Exception
  {
    TaskCompletionSource<HttpResponseMessage>? waiting;
    lock (_gate)
    {
      waiting = _waiting;
      _waiting = null;
      if (waiting is null)
      {
        _ready.Enqueue(response);
        return;
      }
    }

    if (response is Exception error)
    {
      waiting.SetException(error);
    }
    else
    {
      waiting.SetResult((HttpResponseMessage)response);
    }
  }
}
