using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Text.RegularExpressions;

namespace IntelOrca.Biohazard.REE.Package
{
    public sealed class RePakCollection : IPakFile, IDisposable
    {
        private const string BasePakFileName = "re_chunk_000.pak";

        private readonly PakFileCollection _collection;

        public RePakCollection(string gamePath) : this(gamePath, int.MaxValue)
        {
        }

        /// <summary>
        /// Opens the game install at <paramref name="gamePath"/>, layering only patch paks numbered
        /// up to <paramref name="maxPatch"/> on the base and sub paks, e.g. to read the game as
        /// shipped when mods are installed as higher-numbered patch paks.
        /// </summary>
        public RePakCollection(string gamePath, int maxPatch)
        {
            var basePakPath = Path.Combine(gamePath, BasePakFileName);
            if (!File.Exists(basePakPath))
                throw new Exception($"Failed to find {BasePakFileName}.");

            var paks = new List<IPakFile>();
            try
            {
                paks.Add(new PatchedPakFile(basePakPath, maxPatch));

                foreach (var f in Directory.GetFiles(gamePath))
                {
                    var fileName = Path.GetFileName(f);
                    if (fileName.StartsWith("re_chunk_000.pak.sub_", StringComparison.OrdinalIgnoreCase) &&
                        fileName.EndsWith(".pak", StringComparison.OrdinalIgnoreCase) &&
                        !Regex.IsMatch(fileName, @"\.patch_[0-9]{3}\.pak$", RegexOptions.IgnoreCase))
                    {
                        paks.Add(new PatchedPakFile(f, maxPatch));
                    }
                }

                foreach (var directory in Directory.GetDirectories(gamePath))
                {
                    foreach (var f in Directory.GetFiles(directory))
                    {
                        var fileName = Path.GetFileName(f);
                        if (fileName.StartsWith("re_dlc_", StringComparison.OrdinalIgnoreCase) && fileName.EndsWith(".pak", StringComparison.OrdinalIgnoreCase))
                        {
                            paks.Add(new PakFile(f));
                        }
                    }
                }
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
