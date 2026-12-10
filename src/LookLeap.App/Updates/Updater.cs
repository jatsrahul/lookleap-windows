using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using LookLeap.Core;

namespace LookLeap.App;

/// <summary>How the update check stands, as the panel's footer shows it.</summary>
internal abstract record UpdateState
{
    public sealed record Idle : UpdateState;
    public sealed record Checking : UpdateState;
    public sealed record UpToDate : UpdateState;
    public sealed record Available(ReleaseInfo Release) : UpdateState;
    public sealed record Installing(string Progress) : UpdateState;
    public sealed record Failed(string Why) : UpdateState;
}

/// <summary>
/// Checks GitHub for a newer release and installs it in place.
///
/// This is the only code in the app that uses the network. A check is one
/// request for the repository's public "latest release" record; it carries
/// no identifier, cookie or version, only the fixed name "LookLeap". An
/// install downloads the release archive and its checksum from the same
/// repository, verifies both, unpacks the new version beside the old one and
/// hands over to a small script that swaps them once the app has exited.
///
/// All public members are for the user-interface thread.
/// </summary>
internal sealed class Updater : IDisposable
{
    /// <summary>Why an install stopped, in words for the panel.</summary>
    private sealed class Failure(string message) : Exception(message);

    /// <summary>Nothing LookLeap ships is anywhere near this size.</summary>
    public const int MaxDownloadBytes = 200 * 1024 * 1024;

    private readonly UpdateSource _source;
    private readonly SemanticVersion _current;
    private readonly HttpClient _http;
    /// <summary>Kept open from the moment the swap script is started until this process ends; see <see cref="SwapScript"/>.</summary>
    private static FileStream? _exitMarker;

    public UpdateState State { get; private set; } = new UpdateState.Idle();
    /// <summary>Called whenever <see cref="State"/> has changed.</summary>
    public Action? OnChange { get; set; }
    /// <summary>Called when the new version is in place and the app has to exit for the swap.</summary>
    public Action? OnReadyToRestart { get; set; }

    public Updater(UpdateSource? source = null, SemanticVersion? current = null)
    {
        _source = source ?? AppInfo.Updates;
        _current = current ?? AppInfo.Version;
        var handler = new SocketsHttpHandler
        {
            // Nothing is remembered between requests.
            UseCookies = false,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
        // The same fixed name for every copy and every version of the app.
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.Name);
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public DateTimeOffset? LastCheck => LocalFlags.LastUpdateCheck;

    public bool IsBusy => State is UpdateState.Checking or UpdateState.Installing;

    private void Set(UpdateState state)
    {
        State = state;
        OnChange?.Invoke();
    }

    /// <summary>Asks GitHub for the latest release.</summary>
    public async void Check()
    {
        if (IsBusy) return;
        Set(new UpdateState.Checking());
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var response = await _http.GetAsync(_source.LatestReleaseURL, timeout.Token);
            LocalFlags.LastUpdateCheck = DateTimeOffset.UtcNow;
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                Set(new UpdateState.Failed("No published release found (a private repository cannot be checked)."));
                return;
            }
            var release = response.StatusCode == HttpStatusCode.OK
                ? ReleaseInfo.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token), _source)
                : null;
            if (release is null)
            {
                Set(new UpdateState.Failed($"GitHub's answer could not be read (status {(int)response.StatusCode})."));
                return;
            }
            Set(release.Version > _current ? new UpdateState.Available(release) : new UpdateState.UpToDate());
        }
        catch (Exception)
        {
            // Offline, a timeout, a proxy in the way: try again tomorrow.
            LocalFlags.LastUpdateCheck = DateTimeOffset.UtcNow;
            Set(new UpdateState.Failed("GitHub could not be reached."));
        }
    }

    /// <summary>Downloads, verifies and stages <paramref name="release"/>, then asks the app to exit for the swap.</summary>
    public async void Install(ReleaseInfo release)
    {
        if (IsBusy) return;
        if (release.ArchiveURL is not { } archive || release.ChecksumURL is not { } checksum)
        {
            Set(new UpdateState.Failed("This release has no installable download. Open the releases page instead."));
            return;
        }
        Set(new UpdateState.Installing($"Downloading {VersionText(release.Version)}…"));
        try
        {
            // Off the user-interface thread: the download and the unpacking take a while.
            await Task.Run(() => PerformInstallAsync(release, archive, checksum));
            Set(new UpdateState.Installing("Restarting…"));
            OnReadyToRestart?.Invoke();
        }
        catch (Failure failure)
        {
            Set(new UpdateState.Failed(failure.Message));
        }
        catch (Exception error)
        {
            Set(new UpdateState.Failed("The update could not be installed: " + error.Message.ReplaceLineEndings(" ")));
        }
    }

    private static string VersionText(SemanticVersion version) => $"{version.Major}.{version.Minor}.{version.Patch}";

    // The steps of an install

    /// <summary>GitHub hands release files to its own file servers. Nowhere else is accepted.</summary>
    public static bool IsAllowedDownloadHost(Uri? address) =>
        address is { Scheme: "https" }
        && (address.Host == "github.com" || address.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal));

    public static string Sha256Hex(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private async Task<byte[]> FetchAsync(string address, int maxBytes)
    {
        if (!_source.IsTrustedDownload(address))
        {
            throw new Failure("The download address is not this project's release page.");
        }
        try
        {
            using var response = await _http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK) throw new Failure("The download failed.");
            if (!IsAllowedDownloadHost(response.RequestMessage?.RequestUri))
            {
                throw new Failure("The download was redirected somewhere unexpected.");
            }
            if (response.Content.Headers.ContentLength is { } length && length > maxBytes)
            {
                throw new Failure("The download is far larger than expected.");
            }
            await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var collected = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                if (collected.Length + read > maxBytes) throw new Failure("The download is far larger than expected.");
                collected.Write(buffer, 0, read);
            }
            return collected.ToArray();
        }
        catch (Failure)
        {
            throw;
        }
        catch (Exception)
        {
            throw new Failure("The download failed.");
        }
    }

    /// <summary>Checks that <paramref name="programPath"/> is LookLeap at exactly <paramref name="version"/>; returns what is wrong, or null.</summary>
    public static string? ValidateProgram(string programPath, SemanticVersion version)
    {
        if (!File.Exists(programPath)) return "The download does not contain LookLeap.";
        FileVersionInfo info;
        try
        {
            info = FileVersionInfo.GetVersionInfo(programPath);
        }
        catch (Exception)
        {
            return "The download is not a program.";
        }
        if (!string.Equals(info.ProductName, AppInfo.Name, StringComparison.Ordinal)) return "The download is not LookLeap.";
        var found = info.ProductVersion is { } text ? SemanticVersion.Parse(text) : null;
        if (found is null || found.Value != version) return "The download is not the version the release claims.";
        return null;
    }

    private static bool CanWriteTo(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, ".lookleap-write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void RemoveFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception)
        {
            // Left behind; the next update or the next start clears it.
        }
    }

    /// <summary>Removes what an interrupted update may have left in the app's folder. Called at start.</summary>
    public static void RemoveLeftovers()
    {
        var folder = AppInfo.ProgramFolder;
        RemoveFolder(Path.Combine(folder, SwapScript.StagingFolderName));
        RemoveFolder(Path.Combine(folder, SwapScript.OldFolderName));
        try
        {
            File.Delete(Path.Combine(folder, SwapScript.LockFileName));
        }
        catch (Exception)
        {
            // Still held by an update that is just finishing.
        }
    }

    private async Task PerformInstallAsync(ReleaseInfo release, string archive, string checksum)
    {
        var appFolder = AppInfo.ProgramFolder;
        if (!SwapScript.IsSafePath(appFolder) || !CanWriteTo(appFolder))
        {
            throw new Failure(
                $"LookLeap cannot write to {appFolder}. Put it in a folder of your own (the installer does) and try again.");
        }

        var checksumText = Encoding.UTF8.GetString(await FetchAsync(checksum, 4096).ConfigureAwait(false));
        var expected = UpdatePolicy.ChecksumFromFile(checksumText)
            ?? throw new Failure("The release's checksum could not be read.");
        var zip = await FetchAsync(archive, MaxDownloadBytes).ConfigureAwait(false);
        if (Sha256Hex(zip) != expected)
        {
            throw new Failure("The download does not match its checksum. Nothing was installed.");
        }

        // Unpack beside the app, so that moving the files in later is a rename on the same disk.
        var staging = Path.Combine(appFolder, SwapScript.StagingFolderName);
        var old = Path.Combine(appFolder, SwapScript.OldFolderName);
        RemoveFolder(staging);
        RemoveFolder(old);
        try
        {
            Directory.CreateDirectory(staging);
            using (var stream = new MemoryStream(zip, writable: false))
            using (var files = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                // Refuses any entry that would land outside the staging folder.
                files.ExtractToDirectory(staging, overwriteFiles: true);
            }
            LiftSingleFolder(staging);

            if (ValidateProgram(Path.Combine(staging, SwapScript.ProgramName), release.Version) is { } problem)
            {
                throw new Failure(problem + " Nothing was installed.");
            }
            StartSwap(appFolder, staging, old);
        }
        catch (Failure)
        {
            RemoveFolder(staging);
            throw;
        }
        catch (Exception error)
        {
            RemoveFolder(staging);
            throw new Failure("The download could not be unpacked: " + error.Message.ReplaceLineEndings(" "));
        }
    }

    /// <summary>An archive that holds one folder with the program inside is treated as if it held the program directly.</summary>
    private static void LiftSingleFolder(string staging)
    {
        if (File.Exists(Path.Combine(staging, SwapScript.ProgramName))) return;
        var folders = Directory.GetDirectories(staging);
        if (folders.Length != 1 || Directory.GetFiles(staging).Length != 0) return;
        var inner = folders[0];
        if (!File.Exists(Path.Combine(inner, SwapScript.ProgramName))) return;
        foreach (var entry in Directory.GetFileSystemEntries(inner))
        {
            Directory.Move(entry, Path.Combine(staging, Path.GetFileName(entry)));
        }
        Directory.Delete(inner);
    }

    /// <summary>Writes the swap script and starts it. From here on the app only has to exit.</summary>
    private static void StartSwap(string appFolder, string staging, string old)
    {
        var script = Path.Combine(Path.GetTempPath(), "LookLeap-update-" + Guid.NewGuid().ToString("N") + ".cmd");
        var marker = Path.Combine(appFolder, SwapScript.LockFileName);
        if (!SwapScript.IsSafePath(script)) throw new Failure("The temporary folder's name cannot be used for the update.");
        File.WriteAllBytes(script, SwapScript.FileContent);

        // Held open, for this process alone, until the process ends: the script waits for that.
        _exitMarker = new FileStream(marker, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        try
        {
            using var started = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = SwapScript.CommandLine(script, appFolder, staging, old, marker),
                UseShellExecute = false,
                CreateNoWindow = true,
                // Not inside the app's folder, which the script is about to rearrange.
                WorkingDirectory = Path.GetTempPath(),
            });
            if (started is null) throw new Failure("The update could not be started.");
        }
        catch (Exception)
        {
            // No script is waiting, so nothing must be left that looks as if one were.
            _exitMarker.Dispose();
            _exitMarker = null;
            File.Delete(marker);
            File.Delete(script);
            throw;
        }
    }

    public void Dispose()
    {
        _http.Dispose();
    }
}
