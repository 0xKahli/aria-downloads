using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace AriaDownloader.Services;

public sealed class Aria2Exception(string message) : Exception(message);

/// <summary>Minimal aria2 JSON-RPC client (https://aria2.github.io/manual/en/html/aria2c.html#rpc-interface).</summary>
public sealed class Aria2Client(int port, string secret) : IDisposable
{
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    readonly string _url = $"http://127.0.0.1:{port}/jsonrpc";
    int _id;

    public async Task<JsonElement> CallAsync(string method, params object[] args)
    {
        var parameters = new List<object>(args.Length + 1) { "token:" + secret };
        parameters.AddRange(args);
        var request = new
        {
            jsonrpc = "2.0",
            id = Interlocked.Increment(ref _id).ToString(),
            method,
            @params = parameters,
        };

        // aria2 answers errors with HTTP 400 and a JSON body, so don't check the status code first.
        // aria2's HTTP server doesn't support chunked bodies, so send a buffered string (with Content-Length).
        using var content = new StringContent(JsonSerializer.Serialize(request), System.Text.Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(_url, content).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);

        if (doc.RootElement.TryGetProperty("error", out var error))
            throw new Aria2Exception(error.TryGetProperty("message", out var m) ? m.GetString() ?? "aria2 error" : "aria2 error");
        return doc.RootElement.GetProperty("result").Clone();
    }

    public Task<JsonElement> AddUriAsync(IEnumerable<string> uris, Dictionary<string, string> options) =>
        CallAsync("aria2.addUri", (object)uris.ToArray(), options);

    public Task<JsonElement> AddTorrentAsync(byte[] torrent, Dictionary<string, string> options) =>
        CallAsync("aria2.addTorrent", Convert.ToBase64String(torrent), Array.Empty<string>(), options);

    public Task<JsonElement> AddMetalinkAsync(byte[] metalink, Dictionary<string, string> options) =>
        CallAsync("aria2.addMetalink", Convert.ToBase64String(metalink), options);

    public Task<JsonElement> ChangeGlobalOptionAsync(Dictionary<string, string> options) =>
        CallAsync("aria2.changeGlobalOption", options);

    public void Dispose() => _http.Dispose();
}
