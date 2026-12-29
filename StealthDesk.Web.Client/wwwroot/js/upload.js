// Whether this browser can stream a file straight to the server instead of first reading it whole into memory.
// Streaming a fetch request body needs both a browser that supports request streams (Chromium today) and an HTTP/2
// or HTTP/3 connection, which such a stream requires; on anything else the stream would fail at send time, so the
// caller falls back to buffering the file as before.

let streamsSupported;

export function canStreamUpload() {
  return supportsRequestStreams() && isHttp2OrNewer();
}

// Does the fetch API accept a ReadableStream request body here? The getter trick is the documented feature test: a
// browser that supports it reads `duplex` and leaves the stream body without an implicit Content-Type.
function supportsRequestStreams() {
  if (streamsSupported !== undefined) {
    return streamsSupported;
  }

  let duplexAccessed = false;
  try {
    const hasContentType = new Request('', {
      body: new ReadableStream(),
      method: 'POST',
      get duplex() {
        duplexAccessed = true;
        return 'half';
      },
    }).headers.has('Content-Type');
    streamsSupported = duplexAccessed && !hasContentType;
  } catch {
    streamsSupported = false;
  }

  return streamsSupported;
}

// The protocol the page itself negotiated. Same origin as the upload, so it stands in for the upload's connection.
function isHttp2OrNewer() {
  const [navigation] = performance.getEntriesByType('navigation');
  const protocol = navigation?.nextHopProtocol ?? '';
  return protocol === 'h2' || protocol === 'h3';
}
