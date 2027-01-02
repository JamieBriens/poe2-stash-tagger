using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StashTagger.Setup;

/// <summary>1.1.1, or 1.1.1-rc.2 for the second test version of it, which comes before it.</summary>
public readonly record struct Number(Version Version, int Candidate) : IComparable<Number>
{
    public bool IsTest => Candidate != int.MaxValue;

    public static Number? Parse(string? text)
    {
        var m = Regex.Match(text ?? "", @"^v?(\d{1,5})\.(\d{1,5})(?:\.(\d{1,5}))?(?:-rc\.(\d{1,5}))?$");
        int Part(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value) : 0;
        return m.Success ? new Number(new Version(Part(1), Part(2), Part(3)), m.Groups[4].Success ? Part(4) : int.MaxValue) : null;
    }

    public int CompareTo(Number other) => Version.CompareTo(other.Version) is var v and not 0 ? v : Candidate.CompareTo(other.Candidate);
    public override string ToString() => IsTest ? $"{Version}-rc.{Candidate}" : Version.ToString();
}

/// <param name="Back">Older than what runs now: the way back from a test version.</param>
public sealed record Release(Number Number, string Tag, string Url, long Size, string Sha256, bool Back = false)
{
    public string Page => "https://github.com/JamieBriens/poe2-stash-tagger/releases/tag/" + Tag;
}

/// <summary>Asks GitHub for the latest release. Nothing is downloaded until the user says so.</summary>
public sealed class Updates(HttpClient http, Number current)
{
    public const string Page = "https://github.com/JamieBriens/poe2-stash-tagger/releases/latest";
    public const string SetupName = "StashTagger-Setup.exe";
    private const string All = "https://api.github.com/repos/JamieBriens/poe2-stash-tagger/releases?per_page=30";
    private const string Latest = "https://api.github.com/repos/JamieBriens/poe2-stash-tagger/releases/latest";
    private const string Files = "https://github.com/JamieBriens/poe2-stash-tagger/releases/download/";
    private const long Biggest = 400L << 20;

    /// <summary>In full, such as 1.1.0 or 1.1.0-rc.2.</summary>
    public static string Name { get; } = typeof(Updates).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
    public static Number Current { get; } = Number.Parse(Name) ?? new Number(typeof(Updates).Assembly.GetName().Version!, int.MaxValue);
    public static string DownloadFolder => Path.Combine(Path.GetTempPath(), "StashTagger-update");

    public static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"StashTagger/{Name}");
        return http;
    }

    /// <param name="tests">Test versions count too, not only the releases meant for everyone.</param>
    /// <param name="back">When a test version runs and only releases count, the latest release is offered though it is older.</param>
    /// <summary>A newer release, or null when there is none. Throws HttpRequestException or TaskCanceledException when GitHub can't be reached.</summary>
    public async Task<Release?> Check(bool tests = false, bool back = false)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var request = new HttpRequestMessage(HttpMethod.Get, tests ? All : Latest);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var reply = await http.SendAsync(request, limit.Token);
        if (reply.StatusCode == HttpStatusCode.NotFound) return null; // nothing released yet
        reply.EnsureSuccessStatusCode();
        return Read(await reply.Content.ReadAsStringAsync(limit.Token), tests, back);
    }

    private Release? Read(string json, bool tests, bool back)
    {
        try
        {
            var found = JsonNode.Parse(json) switch { JsonArray all => all.Select(One), JsonObject one => [One(one)], _ => [] };
            return found.OfType<Release>().Where(r => tests || !r.Number.IsTest)
                .Select(r => r with { Back = r.Number.CompareTo(current) < 0 })
                .Where(r => r.Number != current && (!r.Back || back && !tests && current.IsTest))
                .MaxBy(r => r.Number);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    /// <summary>Only our own setup file, from our own releases, with the fingerprint GitHub took when it was uploaded.</summary>
    private static Release? One(JsonNode? release)
    {
        if ((string?)release?["tag_name"] is not { } tag || Number.Parse(tag) is not { } number || (bool?)release["draft"] == true) return null;
        return (release["assets"] as JsonArray ?? []).Where(a => (string?)a?["name"] == SetupName)
            .Select(a => new Release(number, tag, (string?)a!["browser_download_url"] ?? "", (long?)a["size"] ?? 0, (string?)a["digest"] ?? ""))
            .FirstOrDefault(r => r.Url.StartsWith(Files, StringComparison.Ordinal) && r.Size is > 0 and <= Biggest
                && r.Sha256.StartsWith("sha256:", StringComparison.Ordinal) && r.Sha256.Length == 71);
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
