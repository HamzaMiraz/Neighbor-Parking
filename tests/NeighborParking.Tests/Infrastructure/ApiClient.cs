using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace NeighborParking.Tests.Infrastructure;

public sealed record ApiResult(HttpStatusCode Status, JsonElement Body, string Raw)
{
    public string? Code => Body.ValueKind == JsonValueKind.Object && Body.TryGetProperty("code", out var c) ? c.GetString() : null;

    public JsonElement this[string property] => Body.GetProperty(property);

    public override string ToString() => $"{(int)Status} {Raw}";
}

/// <summary>
/// Browser-like test client: keeps cookies per instance and echoes the np_xsrf cookie in the
/// X-XSRF-TOKEN header on unsafe requests, exactly as Angular's HttpClient does.
/// </summary>
public sealed class ApiClient : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly CookieCsrfHandler _handler;

    public ApiClient(WebApplicationFactory<Program> factory)
    {
        _handler = new CookieCsrfHandler();
        Http = factory.CreateDefaultClient(_handler);
    }

    public HttpClient Http { get; }

    public string? SessionCookie => _handler.Get("np_session");

    public void SetCookie(string name, string value) => _handler.Set(name, value);

    public Task<ApiResult> GetAsync(string path) => SendAsync(HttpMethod.Get, path, null);
    public Task<ApiResult> PostAsync(string path, object? body = null) => SendAsync(HttpMethod.Post, path, body ?? new { });
    public Task<ApiResult> PutAsync(string path, object body) => SendAsync(HttpMethod.Put, path, body);
    public Task<ApiResult> PatchAsync(string path, object body) => SendAsync(HttpMethod.Patch, path, body);
    public Task<ApiResult> DeleteAsync(string path) => SendAsync(HttpMethod.Delete, path, null);

    public async Task<ApiResult> SendAsync(HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);
        using var response = await Http.SendAsync(request);
        var raw = await response.Content.ReadAsStringAsync();
        var json = string.IsNullOrWhiteSpace(raw) ? default : JsonDocument.Parse(raw).RootElement.Clone();
        return new ApiResult(response.StatusCode, json, raw);
    }

    public void Dispose() => Http.Dispose();

    private sealed class CookieCsrfHandler : DelegatingHandler
    {
        private readonly ConcurrentDictionary<string, string> _cookies = new(StringComparer.Ordinal);
        private readonly SemaphoreSlim _csrfLock = new(1, 1);

        public string? Get(string name) => _cookies.TryGetValue(name, out var v) ? v : null;
        public void Set(string name, string value) => _cookies[name] = value;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var unsafeMethod = request.Method != HttpMethod.Get && request.Method != HttpMethod.Head && request.Method != HttpMethod.Options;
            if (unsafeMethod && !_cookies.ContainsKey("np_xsrf"))
            {
                await _csrfLock.WaitAsync(ct);
                try
                {
                    if (!_cookies.ContainsKey("np_xsrf"))
                    {
                        using var csrf = new HttpRequestMessage(HttpMethod.Get, new Uri(request.RequestUri!, "/api/v1/auth/csrf"));
                        AddCookies(csrf);
                        using var csrfResponse = await base.SendAsync(csrf, ct);
                        Store(csrfResponse);
                    }
                }
                finally
                {
                    _csrfLock.Release();
                }
            }

            AddCookies(request);
            if (unsafeMethod && _cookies.TryGetValue("np_xsrf", out var token))
            {
                request.Headers.Remove("X-XSRF-TOKEN");
                request.Headers.Add("X-XSRF-TOKEN", token);
            }
            var response = await base.SendAsync(request, ct);
            Store(response);
            return response;
        }

        private void AddCookies(HttpRequestMessage request)
        {
            request.Headers.Remove("Cookie");
            if (_cookies.IsEmpty) return;
            var sb = new StringBuilder();
            foreach (var (name, value) in _cookies)
            {
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(name).Append('=').Append(value);
            }
            request.Headers.TryAddWithoutValidation("Cookie", sb.ToString());
        }

        private void Store(HttpResponseMessage response)
        {
            if (!response.Headers.TryGetValues("Set-Cookie", out var values)) return;
            foreach (var header in values)
            {
                var pair = header.Split(';', 2)[0];
                var eq = pair.IndexOf('=', StringComparison.Ordinal);
                if (eq <= 0) continue;
                var name = pair[..eq].Trim();
                var value = pair[(eq + 1)..].Trim();
                var expired = header.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase);
                if (value.Length == 0 || expired) _cookies.TryRemove(name, out _);
                else _cookies[name] = value;
            }
        }
    }
}
