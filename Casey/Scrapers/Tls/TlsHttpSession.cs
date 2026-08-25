using System.Text.Json;

namespace Casey.Scrapers.Tls
{
    public sealed record TlsHttpResponse(int Status, string Body, IReadOnlyDictionary<string, string> Headers)
    {
        public bool IsSuccess => Status is >= 200 and < 300;

        // DataDome answers a challenge with a link to its captcha host rather than an error code.
        public bool IsChallenged =>
            Status == 403 || Body.Contains("captcha-delivery", StringComparison.OrdinalIgnoreCase);

        public string? Header(string name) =>
            Headers.TryGetValue(name, out var value) ? value : null;
    }

    // A cookie-persisting HTTP session that goes out over a browser-accurate TLS fingerprint.
    public sealed class TlsHttpSession : IDisposable
    {
        // The header set Chrome actually sends, in the order it sends it.
        private static readonly string[] ChromeHeaderOrder =
        [
            "accept", "accept-encoding", "accept-language", "cache-control", "content-type",
            "origin", "pragma", "priority", "referer", "sec-ch-ua", "sec-ch-ua-mobile",
            "sec-ch-ua-platform", "sec-fetch-dest", "sec-fetch-mode", "sec-fetch-site",
            "user-agent", "x-dedgebe-device", "x-dedgebe-mode", "x-dedgebe-sessions",
            "x-hostname", "x-requested-with"
        ];

        private readonly string _sessionId = Guid.NewGuid().ToString();
        private readonly string _profile;
        private readonly int _timeoutSeconds;
        private readonly string? _proxyUrl;
        private bool _disposed;

        // proxyUrl is "http://user:pass@host:port", or null for the machine's own IP.
        public TlsHttpSession(string profile, int timeoutSeconds, string? proxyUrl = null)
        {
            _profile = profile;
            _timeoutSeconds = timeoutSeconds;
            _proxyUrl = proxyUrl;
        }

        public Task<TlsHttpResponse> GetAsync(string url, IReadOnlyDictionary<string, string> headers) =>
            SendAsync("GET", url, headers, body: null);

        public Task<TlsHttpResponse> PostAsync(string url, IReadOnlyDictionary<string, string> headers, string body) =>
            SendAsync("POST", url, headers, body);

        private Task<TlsHttpResponse> SendAsync(
            string method,
            string url,
            IReadOnlyDictionary<string, string> headers,
            string? body)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var payload = new
            {
                tlsClientIdentifier = _profile,
                followRedirects = true,
                insecureSkipVerify = false,
                withoutCookieJar = false,
                withDefaultCookieJar = true,
                isByteRequest = false,
                sessionId = _sessionId,
                timeoutSeconds = _timeoutSeconds,
                requestUrl = url,
                requestMethod = method,
                requestBody = body ?? string.Empty,
                // tls-client reads an empty string as "no proxy".
                proxyUrl = _proxyUrl ?? string.Empty,
                headers,
                headerOrder = ChromeHeaderOrder,
            };

            // The native call blocks, so keep it off the request thread.
            return Task.Run(() =>
            {
                var response = TlsClientInterop.Send(payload);
                return new TlsHttpResponse(
                    ReadStatus(response),
                    ReadBody(response),
                    ReadHeaders(response));
            });
        }

        private static int ReadStatus(JsonElement response) =>
            response.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.Number
                ? status.GetInt32()
                : 0;

        private static string ReadBody(JsonElement response) =>
            response.TryGetProperty("body", out var body) ? body.GetString() ?? string.Empty : string.Empty;

        private static IReadOnlyDictionary<string, string> ReadHeaders(JsonElement response)
        {
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!response.TryGetProperty("headers", out var raw) || raw.ValueKind != JsonValueKind.Object)
            {
                return headers;
            }

            foreach (var header in raw.EnumerateObject())
            {
                headers[header.Name] = header.Value.ValueKind == JsonValueKind.Array
                    ? string.Join("; ", header.Value.EnumerateArray().Select(v => v.GetString()))
                    : header.Value.GetString() ?? string.Empty;
            }

            return headers;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                TlsClientInterop.CloseSession(_sessionId);
            }
            catch (Exception)
            {
                // Teardown only — a stale Go session expires on its own.
            }
        }
    }
}
