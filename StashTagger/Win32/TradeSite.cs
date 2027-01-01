using System.Net.Http;
using System.Text;
using StashTagger.Core;

namespace StashTagger.Win32;

/// <summary>The trade site, and with the update check the only use of the network. Says who it is, and sends nothing about the user.</summary>
internal sealed class TradeSite : ITradeSite, IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 4 << 20 };

    public TradeSite() => _http.DefaultRequestHeaders.UserAgent.ParseAdd($"StashTagger/{Setup.Updates.Current}");

    public async Task<SiteReply> Send(string url, string? json)
    {
        using var request = new HttpRequestMessage(json == null ? HttpMethod.Get : HttpMethod.Post, url);
        request.Headers.Accept.ParseAdd("application/json");
        if (json != null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var reply = await _http.SendAsync(request);
        var body = await reply.Content.ReadAsStringAsync();
        var headers = reply.Headers.ToDictionary(h => h.Key, h => string.Join(',', h.Value), StringComparer.OrdinalIgnoreCase);
        return new SiteReply((int)reply.StatusCode, body, name => headers.GetValueOrDefault(name));
    }

    public void Dispose() => _http.Dispose();
}
