using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Text.RegularExpressions;

namespace IntelOrca.Biohazard.REE.Package
{
    public sealed class PatchedPakFile : IPakFile, IDisposable
    {
        private readonly PakFileCollection _collection;

        public PatchedPakFile(string basePakPath) : this(basePakPath, int.MaxValue)
        {
        }

        /// <summary>
        /// Opens <paramref name="basePakPath"/> with only its patches numbered up to
        /// <paramref name="maxPatch"/> layered on top, e.g. to read the game as shipped when mods are
        /// installed as higher-numbered patch paks.
        /// </summary>
        public PatchedPakFile(string basePakPath, int maxPatch)
        {
            if (!File.Exists(basePakPath))
                throw new FileNotFoundException($"{basePakPath} does not exist.", basePakPath);

            // A bare file name has an empty directory component, which Directory.GetFiles rejects.
            basePakPath = Path.GetFullPath(basePakPath);

            var fileOrder = new List<string>() { basePakPath };
            var basePakFileName = Path.GetFileName(basePakPath);
            var directory = Path.GetDirectoryName(basePakPath)!;
            var files = Directory.GetFiles(directory);
            foreach (var f in files)
            {
                // Game paks live on case-insensitive file systems (Windows), so match names the same way.
                var match = Regex.Match(Path.GetFileName(f), @"(^.*)\.patch_([0-9]{3})\.pak$", RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    var basePath = match.Groups[1].Value;
                    if (!string.Equals(basePath, basePakFileName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (int.Parse(match.Groups[2].Value) > maxPatch)
                        continue;

                    fileOrder.Add(f);
                }
            }

            fileOrder.Sort(StringComparer.OrdinalIgnoreCase);
            var paks = new List<IPakFile>();
            try
            {
                foreach (var path in fileOrder)
                    paks.Add(new PakFile(path));
                _collection = new PakFileCollection(paks.ToImmutableArray());
            }
            catch
            {
                foreach (var pak in paks)
                    pak.Dispose();
                throw;
            }
        }

        public void Dispose() => _collection.Dispose();
        public ImmutableArray<ulong> FileHashes => _collection.FileHashes;
        public byte[]? GetEntryData(ulong hash) => _collection.GetEntryData(hash);
        public byte[]? GetEntryData(string path) => _collection.GetEntryData(path);
    }
}
