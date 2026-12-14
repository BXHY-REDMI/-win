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
            throw new InvalidDataException("驱动压缩包中的文件数量无效。");

        var root = destination.EndsWith(Path.DirectorySeparatorChar)
            ? destination : destination + Path.DirectorySeparatorChar;
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expandedTotal = 0;

        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName;
            if (string.IsNullOrWhiteSpace(name) || name.Contains('\\') ||
                name.StartsWith('/') || name.Contains(':') || name.Contains('\0'))
                throw new InvalidDataException("驱动压缩包包含不安全的文件路径。");

            var isDirectory = name.EndsWith('/');
            var relativeName = isDirectory ? name[..^1] : name;
            var segments = relativeName.Split('/');
            if (segments.Any(segment => segment is "" or "." or ".."))
                throw new InvalidDataException("驱动压缩包包含不安全的相对路径。");
            if (relativeName.Length == 0)
                throw new InvalidDataException("驱动压缩包包含空文件路径。");

            // Reject Unix symbolic-link entries instead of materializing unexpected filesystem objects.
            var unixType = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixType == 0xA000)
                throw new InvalidDataException("驱动压缩包不允许包含符号链接。");

            var target = Path.GetFullPath(Path.Combine(destination, relativeName.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("驱动压缩包中的路径指向解压目录之外。");
            if (!destinations.Add(target))
                throw new InvalidDataException("驱动压缩包包含重复或大小写冲突的路径。");

            if (isDirectory)
            {
                if (entry.Length != 0)
                    throw new InvalidDataException("目录项中意外包含了文件数据。");
                Directory.CreateDirectory(target);
                continue;
            }

            if (entry.Length < 0 || entry.Length > MaximumEntryBytes)
                throw new InvalidDataException("驱动压缩包中的单个文件超过允许大小。");
            expandedTotal = checked(expandedTotal + entry.Length);
            if (expandedTotal > MaximumExpandedBytes)
                throw new InvalidDataException("驱动压缩包解压后的总大小超过允许范围。");
            if (entry.Length > 0 &&
                (entry.CompressedLength <= 0 || entry.Length > entry.CompressedLength * MaximumCompressionRatio))
                throw new InvalidDataException("驱动压缩包中的文件压缩比不安全。");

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
                    throw new InvalidDataException("驱动压缩包解压后的文件超过声明或允许大小。");
                output.Write(buffer, 0, read);
            }
            if (actualLength != entry.Length)
                throw new InvalidDataException("驱动压缩包文件解压后的大小与声明不一致。");
        }
    }
}
