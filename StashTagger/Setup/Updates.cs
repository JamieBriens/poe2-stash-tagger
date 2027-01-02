using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StashTagger.Setup;

public sealed record Release(Version Version, string Url, long Size, string Sha256);

/// <summary>Asks GitHub for the latest release. Nothing is downloaded until the user says so.</summary>
/// <param name="candidate">This is a test build of that version, so the real one is newer.</param>
public sealed class Updates(HttpClient http, Version current, bool candidate = false)
{
    public const string Page = "https://github.com/JamieBriens/poe2-stash-tagger/releases/latest";
    public const string SetupName = "StashTagger-Setup.exe";
    private const string Latest = "https://api.github.com/repos/JamieBriens/poe2-stash-tagger/releases/latest";
    private const string Files = "https://github.com/JamieBriens/poe2-stash-tagger/releases/download/";
    private const long Biggest = 400L << 20;

    public static Version Current { get; } = Three(typeof(Updates).Assembly.GetName().Version!);
    /// <summary>In full, such as 1.1.0 or 1.1.0-rc.2.</summary>
    public static string Name { get; } = typeof(Updates).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? Current.ToString();
    public static bool IsCandidate => Name.Contains('-');
    public static string DownloadFolder => Path.Combine(Path.GetTempPath(), "StashTagger-update");

    public static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"StashTagger/{Name}");
        return http;
    }

    private static Version Three(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>A newer release, or null when there is none. Throws HttpRequestException or TaskCanceledException when GitHub can't be reached.</summary>
    public async Task<Release?> Check()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var request = new HttpRequestMessage(HttpMethod.Get, Latest);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var reply = await http.SendAsync(request, limit.Token);
        if (reply.StatusCode == HttpStatusCode.NotFound) return null; // nothing released yet
        reply.EnsureSuccessStatusCode();
        return Read(await reply.Content.ReadAsStringAsync(limit.Token));
    }

    private Release? Read(string json)
    {
        try
        {
            var release = JsonNode.Parse(json);
            if (!Version.TryParse(((string?)release?["tag_name"])?.TrimStart('v'), out var version) || Three(version) < current || Three(version) == current && !candidate) return null;
            // Only our own setup file, from our own releases, with the fingerprint GitHub took when it was uploaded.
            return (release!["assets"] as JsonArray ?? []).Where(a => (string?)a?["name"] == SetupName)
                .Select(a => new Release(Three(version), (string?)a!["browser_download_url"] ?? "", (long?)a["size"] ?? 0, (string?)a["digest"] ?? ""))
                .FirstOrDefault(r => r.Url.StartsWith(Files, StringComparison.Ordinal) && r.Size is > 0 and <= Biggest
                    && r.Sha256.StartsWith("sha256:", StringComparison.Ordinal) && r.Sha256.Length == 71);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    /// <summary>Downloads the setup file and returns it only if it is exactly the one in the release.</summary>
    public async Task<string> Download(Release release, string folder, Action<int> percent)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, SetupName);
        try
        {
            using var reply = await http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead);
            reply.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long got = 0;
            await using (var from = await reply.Content.ReadAsStreamAsync())
            await using (var to = File.Create(file))
            {
                var buffer = new byte[1 << 17];
                for (int n; (n = await from.ReadAsync(buffer)) > 0;)
                {
                    if ((got += n) > release.Size) break;
                    hash.AppendData(buffer, 0, n);
                    await to.WriteAsync(buffer.AsMemory(0, n));
                    percent((int)(got * 100 / release.Size));
                }
            }
            if (got != release.Size || !("sha256:" + Convert.ToHexString(hash.GetHashAndReset())).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The download isn't the file that was released, so it was thrown away.");
            return file;
        }
        catch
        {
            File.Delete(file);
            throw;
        }
    }
}
