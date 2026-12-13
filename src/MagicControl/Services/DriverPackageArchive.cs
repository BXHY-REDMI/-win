using System.IO.Compression;

namespace MagicControl.Services;

/// <summary>
/// Extracts a downloaded driver ZIP only after enforcing bounded archive and path rules.
/// The destination must be a fresh application-controlled directory.
/// </summary>
public static class DriverPackageArchive
{
    public const int MaximumEntries = 512;
    public const long MaximumExpandedBytes = 512L * 1024 * 1024;
    public const long MaximumEntryBytes = 128L * 1024 * 1024;
    private const int MaximumCompressionRatio = 200;

    public static void ExtractValidated(string archivePath, string destinationDirectory)
    {
        var destination = Path.GetFullPath(destinationDirectory);
        Directory.CreateDirectory(destination);
        if (Directory.EnumerateFileSystemEntries(destination).Any())
            throw new IOException("Driver archive extraction requires an empty destination directory.");

        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count == 0 || archive.Entries.Count > MaximumEntries)
            throw new InvalidDataException("The driver archive contains an invalid number of entries.");

        var root = destination.EndsWith(Path.DirectorySeparatorChar)
            ? destination : destination + Path.DirectorySeparatorChar;
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expandedTotal = 0;

        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName;
            if (string.IsNullOrWhiteSpace(name) || name.Contains('\\') ||
                name.StartsWith('/') || name.Contains(':') || name.Contains('\0'))
                throw new InvalidDataException("The driver archive contains an unsafe entry path.");

            var isDirectory = name.EndsWith('/');
            var relativeName = isDirectory ? name[..^1] : name;
            var segments = relativeName.Split('/');
            if (segments.Any(segment => segment is "" or "." or ".."))
                throw new InvalidDataException("The driver archive contains an unsafe relative path.");
            if (relativeName.Length == 0)
                throw new InvalidDataException("The driver archive contains an empty entry path.");

            // Reject Unix symbolic-link entries instead of materializing unexpected filesystem objects.
            var unixType = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixType == 0xA000)
                throw new InvalidDataException("Symbolic links are not permitted in driver archives.");

            var target = Path.GetFullPath(Path.Combine(destination, relativeName.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The driver archive contains a path outside its extraction directory.");
            if (!destinations.Add(target))
                throw new InvalidDataException("The driver archive contains duplicate or case-colliding paths.");

            if (isDirectory)
            {
                if (entry.Length != 0)
                    throw new InvalidDataException("A directory entry unexpectedly contains data.");
                Directory.CreateDirectory(target);
                continue;
            }

            if (entry.Length < 0 || entry.Length > MaximumEntryBytes)
                throw new InvalidDataException("A driver archive entry exceeds the permitted size.");
            expandedTotal = checked(expandedTotal + entry.Length);
            if (expandedTotal > MaximumExpandedBytes)
                throw new InvalidDataException("The expanded driver archive exceeds the permitted total size.");
            if (entry.Length > 0 &&
                (entry.CompressedLength <= 0 || entry.Length > entry.CompressedLength * MaximumCompressionRatio))
                throw new InvalidDataException("A driver archive entry has an unsafe compression ratio.");

            var parent = Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(parent);
            using var input = entry.Open();
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[81920];
            long actualLength = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                actualLength = checked(actualLength + read);
                if (actualLength > entry.Length || actualLength > MaximumEntryBytes)
                    throw new InvalidDataException("A driver archive entry expanded beyond its declared or permitted size.");
                output.Write(buffer, 0, read);
            }
            if (actualLength != entry.Length)
                throw new InvalidDataException("A driver archive entry did not extract to its declared size.");
        }
    }
}
