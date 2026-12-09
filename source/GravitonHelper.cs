using Graviton.Models;
using Graviton.Models.Notifications;

using Playnite;

using SharpCompress.Archives;
using SharpCompress.Archives.Zip;
using SharpCompress.Common;

using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Graviton
{
    internal static class GravitonHelper
    {
        internal static bool TryParseGameID(string? gameID, out int ID)
        {
			try
			{
                if(string.IsNullOrEmpty(gameID))
                    throw new Exception("Game ID is null or empty");

                if (int.TryParse(gameID, out ID))
                    return true;
               
                throw new Exception($"Failed to parse {gameID} into int");
            }
			catch (Exception ex)
			{
                GravitonPlugin.Logger.Error($"[GravitonHelper] {ex.Message}");

                ID = -1;
                return false;
            }
        }

        internal static string FormatSizeIntoString(long size)
        {
            if (size <= 0)
            {
                return Playnite.Loc.GetString("Unknown");
            }
            else if (size < 1000)
            {
                return $"{size} B";
            }
            else if (size < 1000000)
            {
                return $"{((float)size / 1000).ToString("F1")}KB";
            }
            else if (size < 1000000000)
            {
                return $"{((float)size / 1000000).ToString("F1")}MB";
            }
            else
            {
                return $"{((float)size / 1000000000).ToString("F1")}GB";
            }
        }

        // This function needs to be wrapped in a try catch by the caller else the plugin may crash if it fails to unpack
        internal static async Task<List<string>?> UnpackArchive(string ArchivePath, string DestinationPath)
        {
            using (var archive = ArchiveFactory.OpenArchive(ArchivePath))
            {
                var destinationFull = Path.GetFullPath(DestinationPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var destinationRoot = destinationFull + Path.DirectorySeparatorChar;

                var fileEntries = archive.Entries.Where(e => !e.IsDirectory).ToList();

                var resolvedPaths = new List<string>(fileEntries.Count);
                foreach (var entry in fileEntries)
                {
                    if (entry.Key == null)
                    {
                        GravitonPlugin.Logger.Warn($"Entry key was null, skipping!");
                        continue;
                    }

                    var resolvedPath = Path.GetFullPath(Path.Combine(destinationFull, entry.Key));
                    if (!resolvedPath.StartsWith(destinationRoot, StringComparison.OrdinalIgnoreCase))
                        throw new Exception("Archive entry resolves outside the intended path!");

                    resolvedPaths.Add(resolvedPath);
                }

                archive.WriteToDirectory(DestinationPath, new ExtractionOptions { ExtractFullPath = true, Overwrite = true });

                if (fileEntries.Count > 0 && !Directory.EnumerateFileSystemEntries(DestinationPath).Any())
                {
                    GravitonPlugin.Logger.Info("Archive was empty, nothing to extract!");
                    return null;
                }

                return resolvedPaths.Where(File.Exists).ToList();
            }
        }

        // This function needs to be wrapped in a try catch by the caller else the plugin may crash if it fails to pack
        // TODO: Support other archive types
        internal static async Task PackArchive(string PathRoot, List<string> SourcePaths, string DestinationPath, ArchiveType archiveType = ArchiveType.Zip)
        {
            using var archive = ZipArchive.CreateArchive();

            void AddFile(string file)
            {
                var relativeKey = Path.GetRelativePath(PathRoot, file).Replace('\\', '/');

                var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var lastModified = File.GetLastWriteTimeUtc(file);

                archive.AddEntry(relativeKey, stream, closeStream: true, size: stream.Length, modified: lastModified);
            }

            foreach (var path in SourcePaths)
            {
                var processedpath = path.Replace(EmulatorMapping.SavePathToken, PathRoot);

                if (File.Exists(processedpath))
                {
                    AddFile(processedpath);
                }
                else if (Directory.Exists(processedpath))
                {
                    foreach (var file in Directory.GetFiles(processedpath, "*", SearchOption.AllDirectories))
                        AddFile(file);
                }
                else
                {
                    GravitonPlugin.Logger.Warn($"Selected path no longer exists, skipping: {processedpath}");
                }
            }

            using (Stream dstStream = new FileStream(DestinationPath, System.IO.FileMode.Create))
            {
                archive.SaveTo(dstStream, CompressionType.Deflate);
            }
        }

        internal static async Task<string?> GenerateContentHash(string path)
        {
            if (!File.Exists(path))
                return null;

            var isArchive = ArchiveFactory.IsArchive(path, out var arcType);

            if (isArchive)
                return await GenerateZipContentHash(path, arcType);
            else
                return GenerateSingleFileContentHash(path);
        }

        private static string? GenerateSingleFileContentHash(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(MD5.HashData(stream)).ToLowerInvariant();
        }

        private static async Task<string?> GenerateZipContentHash(string path, ArchiveType? archiveType)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    var entryHashes = new List<string>();

                    using (var archive = ZipArchive.OpenArchive(path))
                    {
                        if (!archive.Entries.Any())
                        {
                            GravitonNotify.Notify("graviton.archive.empty", Loc.GetString("ComputeHashArchiveEmpty", ("Path", path)), GravitonSeverity.Error);
                            return null;
                        }

                        foreach (var entry in archive.Entries.Where(e => !e.IsDirectory).OrderBy(e => e.Key, StringComparer.Ordinal))
                        {
                            using var entryStream = entry.OpenEntryStream();
                            entryHashes.Add($"{entry.Key}:{Convert.ToHexString(MD5.HashData(entryStream)).ToLowerInvariant()}");
                        }
                    }

                    var combined = string.Join("\n", entryHashes);
                    return Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(combined))).ToLowerInvariant();
                }
                catch (Exception ex)
                {
                    GravitonPlugin.Logger.Error($"Failed to compute content hash for {path} (attempt {attempt + 1}): {ex.Message}");
                    await Task.Delay(100);
                }
            }

            GravitonNotify.Notify("graviton.computehash.failed", Loc.GetString("ComputeHashFailed", ("Path", path)), GravitonSeverity.Error);
            return null;
        }

    }

}