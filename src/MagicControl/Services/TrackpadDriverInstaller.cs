using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace MagicControl.Services;

/// <summary>
/// Downloads the upstream Windows 11 x64 Microsoft-signed Magic Trackpad PTP package
/// directly from its author's GitHub release, verifies the catalog signature, and
/// installs it only after an explicit UI confirmation and UAC elevation.
/// The GPL-2.0 driver package is not bundled or copied into this repository.
/// </summary>
public sealed class TrackpadDriverInstaller
{
    private const string ReleaseApi =
        "https://api.github.com/repos/vitoplantamura/MagicTrackpad2ForWindows/releases/latest";
    private const long MaximumArchiveBytes = 250L * 1024 * 1024;
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");

    public async Task<(string InfPath, string Version)> DownloadAndPrepareAsync(
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            throw new PlatformNotSupportedException("The signed Precision Touchpad package requires Windows 11.");
        if (RuntimeInformation.OSArchitecture != Architecture.X64)
            throw new PlatformNotSupportedException("This Magic Control build supports the AMD64 driver package only.");

        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MagicControl/0.1");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

        progress?.Report("Checking the latest signed Magic Trackpad driver…");
        using var releaseResponse = await client.GetAsync(ReleaseApi, cancellationToken).ConfigureAwait(false);
        releaseResponse.EnsureSuccessStatusCode();
        using var releaseStream = await releaseResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var release = await JsonDocument.ParseAsync(releaseStream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var root = release.RootElement;
        var version = root.TryGetProperty("tag_name", out var tag) ? tag.GetString() ?? "latest" : "latest";
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("The upstream release did not contain a driver asset list.");

        var asset = assets.EnumerateArray().FirstOrDefault(item =>
        {
            var name = item.TryGetProperty("name", out var nameValue) ? nameValue.GetString() ?? "" : "";
            return name.StartsWith("MT2FW11-", StringComparison.OrdinalIgnoreCase) &&
                   name.Contains("AMD64", StringComparison.OrdinalIgnoreCase) &&
                   name.EndsWith("MSSigned.zip", StringComparison.OrdinalIgnoreCase);
        });

        if (asset.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException("No Windows 11 AMD64 Microsoft-signed driver package was found in the latest release.");

        var assetName = asset.GetProperty("name").GetString()
            ?? throw new InvalidDataException("The upstream driver asset has no file name.");
        var downloadUrl = asset.GetProperty("browser_download_url").GetString()
            ?? throw new InvalidDataException("The upstream driver asset has no download URL.");
        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var assetUri) ||
            assetUri.Scheme != Uri.UriSchemeHttps ||
            !assetUri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            !assetUri.AbsolutePath.StartsWith(
                "/vitoplantamura/MagicTrackpad2ForWindows/releases/download/",
                StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(assetName) != assetName)
            throw new InvalidDataException("The upstream release asset URL or name is not an expected GitHub release download.");
        var assetSize = asset.TryGetProperty("size", out var sizeValue) ? sizeValue.GetInt64() : 0;
        if (assetSize is <= 0 or > MaximumArchiveBytes)
            throw new InvalidDataException("The driver archive size is outside the permitted download limit.");

        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MagicControl", "Drivers", "MagicTrackpad", SanitizePathSegment(version));
        Directory.CreateDirectory(directory);
        var archivePath = Path.Combine(directory, assetName);
        var extractPath = Path.Combine(directory, "package");

        progress?.Report("Downloading the signed driver package…");
        using (var download = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                   .ConfigureAwait(false))
        {
            download.EnsureSuccessStatusCode();
            await using var input = await download.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var output = new FileStream(archivePath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
            await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        }

        var downloadedSize = new FileInfo(archivePath).Length;
        if (downloadedSize <= 0 || downloadedSize > MaximumArchiveBytes || downloadedSize != assetSize)
            throw new InvalidDataException("The downloaded archive size did not match the GitHub release metadata.");

        var digest = asset.TryGetProperty("digest", out var digestValue) ? digestValue.GetString() : null;
        if (!string.IsNullOrWhiteSpace(digest) && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            await using var file = File.OpenRead(archivePath);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false));
            if (!actual.Equals(digest["sha256:".Length..], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded driver archive did not match the GitHub release SHA-256 digest.");
        }

        progress?.Report("Checking package contents and Microsoft signature…");
        if (Directory.Exists(extractPath))
            Directory.Delete(extractPath, recursive: true);
        DriverPackageArchive.ExtractValidated(archivePath, extractPath);

        var infFiles = Directory.EnumerateFiles(extractPath, "AmtPtpDevice.inf", SearchOption.AllDirectories)
            .Where(path => path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(segment => segment.Equals("AMD64", StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        if (infFiles.Length != 1)
            throw new InvalidDataException("The archive must contain exactly one AMD64 AmtPtpDevice.inf.");

        var infPath = infFiles[0];
        var packageDirectory = Path.GetDirectoryName(infPath)!;
        var catalogs = Directory.EnumerateFiles(packageDirectory, "*.cat", SearchOption.TopDirectoryOnly).ToArray();
        var drivers = Directory.EnumerateFiles(packageDirectory, "*.sys", SearchOption.TopDirectoryOnly).ToArray();
        if (catalogs.Length != 1 || drivers.Length != 1)
            throw new InvalidDataException("The AMD64 driver package must contain exactly one catalog and one driver binary.");
        if (!VerifyAuthenticodeCatalog(catalogs[0]))
            throw new InvalidDataException("The driver catalog signature is not valid. The package was not installed.");

        return (infPath, version);
    }

    public static Process StartElevatedInstall(string infPath)
    {
        var fullPath = Path.GetFullPath(infPath);
        if (!File.Exists(fullPath) || !fullPath.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
            throw new FileNotFoundException("The prepared driver INF file was not found.", fullPath);

        var executable = Environment.ProcessPath
            ?? throw new InvalidOperationException("Unable to locate the application executable.");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas"
        };
        start.ArgumentList.Add("--install-trackpad-driver");
        start.ArgumentList.Add(fullPath);
        return Process.Start(start)
            ?? throw new InvalidOperationException("The elevated driver installer could not be started.");
    }

    public static int RunElevatedInstall(string infPath)
    {
        string? stagingDirectory = null;
        try
        {
            var fullPath = Path.GetFullPath(infPath);
            var localDriverRoot = Path.GetFullPath(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MagicControl", "Drivers", "MagicTrackpad")) + Path.DirectorySeparatorChar;

            if (!fullPath.StartsWith(localDriverRoot, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(fullPath) ||
                !Path.GetFileName(fullPath).Equals("AmtPtpDevice.inf", StringComparison.OrdinalIgnoreCase))
                return 2;

            var sourceDirectory = Path.GetDirectoryName(fullPath)!;
            var sourceFiles = Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.TopDirectoryOnly).ToArray();
            if (sourceFiles.Length is < 3 or > 32 ||
                Directory.EnumerateDirectories(sourceDirectory, "*", SearchOption.AllDirectories).Any())
                return 2;

            var sourceCatalogs = sourceFiles.Where(path => Path.GetExtension(path).Equals(".cat", StringComparison.OrdinalIgnoreCase)).ToArray();
            var sourceDrivers = sourceFiles.Where(path => Path.GetExtension(path).Equals(".sys", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (sourceCatalogs.Length != 1 || sourceDrivers.Length != 1 ||
                !VerifyAuthenticodeCatalog(sourceCatalogs[0]))
                return 4;

            // Copy into a protected ProgramData location before elevation-sensitive install.
            // The catalog is verified again after the copy; PnPUtil then validates every
            // package member against that signed catalog.
            var protectedRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "MagicControl", "DriverInstall");
            Directory.CreateDirectory(protectedRoot);
            stagingDirectory = Path.Combine(protectedRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stagingDirectory);

            foreach (var sourceFile in sourceFiles)
            {
                var destination = Path.Combine(stagingDirectory, Path.GetFileName(sourceFile));
                File.Copy(sourceFile, destination, overwrite: false);
            }

            var stagedInf = Path.Combine(stagingDirectory, Path.GetFileName(fullPath));
            var stagedCatalogs = Directory.EnumerateFiles(stagingDirectory, "*.cat", SearchOption.TopDirectoryOnly).ToArray();
            if (!File.Exists(stagedInf) || stagedCatalogs.Length != 1 ||
                !VerifyAuthenticodeCatalog(stagedCatalogs[0]))
                return 5;

            var pnputil = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
            using var process = Process.Start(new ProcessStartInfo(pnputil)
            {
                UseShellExecute = false,
                ArgumentList = { "/add-driver", stagedInf, "/install" }
            });
            if (process is null)
                return 3;

            process.WaitForExit();
            return process.ExitCode;
        }
        catch
        {
            return 1;
        }
        finally
        {
            if (stagingDirectory is not null && Directory.Exists(stagingDirectory))
            {
                try { Directory.Delete(stagingDirectory, recursive: true); }
                catch { /* DriverStore has its own copy; a leftover staging folder is non-fatal. */ }
            }
        }
    }

    private static bool VerifyAuthenticodeCatalog(string catalogPath)
    {
        var fileInfo = new WinTrustFileInfo
        {
            StructSize = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
            FilePath = catalogPath,
            FileHandle = IntPtr.Zero,
            KnownSubject = IntPtr.Zero
        };

        var fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, fDeleteOld: false);
            var trustData = new WinTrustData
            {
                StructSize = (uint)Marshal.SizeOf<WinTrustData>(),
                UiChoice = 2,       // WTD_UI_NONE
                RevocationChecks = 0,
                UnionChoice = 1,    // WTD_CHOICE_FILE
                FileInfo = fileInfoPtr,
                StateAction = 1,    // WTD_STATEACTION_VERIFY
                ProviderFlags = 0,
                UiContext = 0
            };

            var action = GenericVerifyV2;
            var status = WinVerifyTrust(IntPtr.Zero, ref action, ref trustData);
            trustData.StateAction = 2; // WTD_STATEACTION_CLOSE
            _ = WinVerifyTrust(IntPtr.Zero, ref action, ref trustData);
            return status == 0;
        }
        finally
        {
            Marshal.DestroyStructure<WinTrustFileInfo>(fileInfoPtr);
            Marshal.FreeHGlobal(fileInfoPtr);
        }
    }

    private static string SanitizePathSegment(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint StructSize;
        [MarshalAs(UnmanagedType.LPWStr)] public string FilePath;
        public IntPtr FileHandle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        public uint StructSize;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr FileInfo;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, PreserveSig = true, SetLastError = true)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid actionId, ref WinTrustData trustData);
}
