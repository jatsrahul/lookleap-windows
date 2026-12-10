using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LookLeap.Core;

/// <summary>A version such as 1.4.0. Tags may carry a leading "v".</summary>
/// <param name="IsPrerelease">
/// True for "1.2.0-beta.1" and the like. A pre-release sorts before the release with the same numbers.
/// </param>
public readonly record struct SemanticVersion(int Major, int Minor, int Patch, bool IsPrerelease = false)
    : IComparable<SemanticVersion>
{
    /// <summary>Reads a version from text, or returns null when the text is not a version.</summary>
    public static SemanticVersion? Parse(string text)
    {
        var s = text.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        var numbers = s;
        var pre = false;
        var cut = s.IndexOfAny(['-', '+']);
        if (cut >= 0)
        {
            pre = s[cut] == '-';
            numbers = s[..cut];
        }
        var parts = numbers.Split('.');
        if (parts.Length < 1 || parts.Length > 3) return null;
        var values = new List<int>();
        foreach (var part in parts)
        {
            if (part.Length == 0 || part.Length > 9 || !part.All(char.IsAsciiDigit)) return null;
            values.Add(int.Parse(part, NumberStyles.None, CultureInfo.InvariantCulture));
        }
        while (values.Count < 3) values.Add(0);
        return new SemanticVersion(values[0], values[1], values[2], pre);
    }

    public string Description => $"{Major}.{Minor}.{Patch}" + (IsPrerelease ? "-pre" : "");

    public override string ToString() => Description;

    public int CompareTo(SemanticVersion other)
    {
        if (this < other) return -1;
        return other < this ? 1 : 0;
    }

    public static bool operator <(SemanticVersion a, SemanticVersion b)
    {
        if (a.Major != b.Major) return a.Major < b.Major;
        if (a.Minor != b.Minor) return a.Minor < b.Minor;
        if (a.Patch != b.Patch) return a.Patch < b.Patch;
        return a.IsPrerelease && !b.IsPrerelease;
    }

    public static bool operator >(SemanticVersion a, SemanticVersion b) => b < a;
    public static bool operator <=(SemanticVersion a, SemanticVersion b) => !(b < a);
    public static bool operator >=(SemanticVersion a, SemanticVersion b) => !(a < b);
}

/// <summary>Where releases are published.</summary>
/// <param name="AssetPrefix">
/// Release archives for Windows are named "&lt;assetPrefix&gt;-&lt;version&gt;-win-x64.zip",
/// see <see cref="WindowsAssetFileName"/>.
/// </param>
public sealed record UpdateSource(string Owner, string Repository, string AssetPrefix)
{
    /// <summary>The one address the app ever contacts.</summary>
    public string LatestReleaseURL => $"https://api.github.com/repos/{Owner}/{Repository}/releases/latest";

    public string ReleasesPageURL => $"https://github.com/{Owner}/{Repository}/releases";

    /// <summary>
    /// The name of the Windows archive of a release: "LookLeap-1.4.0-win-x64.zip".
    /// Its checksum lies beside it under the same name with ".sha256" added.
    /// </summary>
    public string WindowsAssetFileName(SemanticVersion version) =>
        $"{AssetPrefix}-{version.Major}.{version.Minor}.{version.Patch}-win-x64.zip";

    /// <summary>
    /// A download is accepted only from this repository's own release
    /// downloads, over HTTPS. Anything else in the release data is ignored.
    /// </summary>
    public bool IsTrustedDownload(string url)
    {
        // The address is taken apart by hand. A general-purpose address reader
        // tidies up what it is given ("HTTPS" becomes "https", "a/../b"
        // becomes "b"), and an address that needs tidying is not trusted.
        const string scheme = "https://";
        if (!url.StartsWith(scheme, StringComparison.Ordinal)) return false;
        if (!IsWellFormed(url)) return false;
        var rest = url[scheme.Length..];
        var hostEnd = rest.IndexOfAny(['/', '?', '#']);
        var host = hostEnd < 0 ? rest : rest[..hostEnd];
        // Exactly this host: no user name, no password, no port.
        if (host != "github.com") return false;
        var tail = hostEnd < 0 ? "" : rest[hostEnd..];
        var pathEnd = tail.IndexOfAny(['?', '#']);
        var path = PercentDecoded(pathEnd < 0 ? tail : tail[..pathEnd]);
        if (path is null) return false;
        var prefix = $"/{Owner}/{Repository}/releases/download/";
        return path.StartsWith(prefix, StringComparison.Ordinal) && !path.Contains("..", StringComparison.Ordinal);
    }

    /// <summary>Only the characters a web address may contain, and every "%" followed by two hexadecimal digits.</summary>
    private static bool IsWellFormed(string url)
    {
        const string allowed = "-._~:/?#[]@!$&'()*+,;=%";
        for (var i = 0; i < url.Length; i++)
        {
            var ch = url[i];
            if (!char.IsAsciiLetterOrDigit(ch) && !allowed.Contains(ch)) return false;
            if (ch == '%'
                && !(i + 2 < url.Length && char.IsAsciiHexDigit(url[i + 1]) && char.IsAsciiHexDigit(url[i + 2])))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>The path with "%41" and the like turned back into characters, or null when that gives no valid text.</summary>
    private static string? PercentDecoded(string path)
    {
        var bytes = new List<byte>();
        for (var i = 0; i < path.Length; i++)
        {
            if (path[i] == '%')
            {
                bytes.Add(Convert.ToByte(path.Substring(i + 1, 2), 16));
                i += 2;
            }
            else
            {
                bytes.Add((byte)path[i]);
            }
        }
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes.ToArray());
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>The newest release, as far as the app needs to know it.</summary>
/// <param name="ArchiveURL">The zipped app, if the release carries one from a trusted address.</param>
/// <param name="ChecksumURL">A text file with the archive's SHA-256, if the release carries one.</param>
public sealed record ReleaseInfo(
    SemanticVersion Version, string Tag, string Notes, string PageURL, string? ArchiveURL, string? ChecksumURL)
{
    /// <summary>
    /// Reads GitHub's answer to "latest release". Returns null for drafts,
    /// pre-releases and anything that does not look like a release.
    /// </summary>
    /// <param name="assetFileName">
    /// The name of the archive to look for, given the version of the release.
    /// Left out, it is the Windows archive, <see cref="UpdateSource.WindowsAssetFileName"/>.
    /// </param>
    public static ReleaseInfo? Parse(
        ReadOnlyMemory<byte> data, UpdateSource source, Func<SemanticVersion, string>? assetFileName = null)
    {
        // A file may begin with a byte-order mark; the reader below does not skip it.
        ReadOnlySpan<byte> mark = [0xEF, 0xBB, 0xBF];
        if (data.Span.StartsWith(mark)) data = data[mark.Length..];
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(data);
        }
        catch (JsonException)
        {
            return null;
        }
        using (document)
        {
            var json = document.RootElement;
            if (json.ValueKind != JsonValueKind.Object) return null;
            if (Text(json, "tag_name") is not { } tag || SemanticVersion.Parse(tag) is not { } version) return null;
            if (IsTrue(json, "draft") || IsTrue(json, "prerelease")) return null;
            if (version.IsPrerelease) return null;

            string? archive = null;
            string? checksum = null;
            var wanted = (assetFileName ?? source.WindowsAssetFileName)(version);
            foreach (var asset in Assets(json))
            {
                if (Text(asset, "name") is not { } name || Text(asset, "browser_download_url") is not { } url
                    || !source.IsTrustedDownload(url))
                {
                    continue;
                }
                if (name == wanted) archive = url;
                if (name == wanted + ".sha256") checksum = url;
            }
            var page = Text(json, "html_url");
            if (page is not null
                && !page.StartsWith($"https://github.com/{source.Owner}/{source.Repository}/", StringComparison.Ordinal))
            {
                page = null;
            }
            return new ReleaseInfo(
                version, tag, FirstCharacters(Text(json, "body") ?? "", 4000),
                page ?? source.ReleasesPageURL, archive, checksum);
        }
    }

    private static string? Text(JsonElement json, string key) =>
        json.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool IsTrue(JsonElement json, string key)
    {
        if (!json.TryGetProperty(key, out var value)) return false;
        // The Mac app also reads the number 1 as "yes" here; so does this.
        return value.ValueKind == JsonValueKind.True
            || (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && number == 1);
    }

    /// <summary>The release's files. A list with anything but objects in it counts as no list at all.</summary>
    private static IReadOnlyList<JsonElement> Assets(JsonElement json)
    {
        if (!json.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return [];
        var items = assets.EnumerateArray().ToArray();
        return items.All(item => item.ValueKind == JsonValueKind.Object) ? items : [];
    }

    /// <summary>The first <paramref name="count"/> characters as a reader sees them: an accented letter or an emoji counts as one.</summary>
    private static string FirstCharacters(string text, int count)
    {
        var indexes = StringInfo.ParseCombiningCharacters(text);
        return indexes.Length <= count ? text : text[..indexes[count]];
    }
}

public static class UpdatePolicy
{
    /// <summary>At most one automatic check a day. In seconds.</summary>
    public const double Interval = 24 * 60 * 60;

    public static bool IsDue(DateTimeOffset? lastCheck, DateTimeOffset now)
    {
        if (lastCheck is not { } last) return true;
        // A clock that jumped backwards must not silence the check for ever.
        return (now - last).TotalSeconds >= Interval || last > now;
    }

    /// <summary>The first 64 hexadecimal characters of a ".sha256" file ("&lt;hash&gt;  &lt;name&gt;").</summary>
    public static string? ChecksumFromFile(string text)
    {
        var token = text.Split([' ', '\n', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (token is null) return null;
        var hex = token.ToLowerInvariant();
        return hex.Length == 64 && hex.All(char.IsAsciiHexDigit) ? hex : null;
    }
}
