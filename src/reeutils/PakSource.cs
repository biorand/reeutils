using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using IntelOrca.Biohazard.REE.Package;

namespace IntelOrca.Biohazard.REEUtils
{
    /// <summary>
    /// Opens a pak path the way the game sees it, so CLI commands and the MCP server read the same
    /// file data. A game install directory opens every chunk, patch and DLC pak; a base pak such as
    /// <c>re_chunk_000.pak</c> opens with its <c>.patch_NNN.pak</c> siblings layered on top. Any other
    /// pak (a patch pak given directly, a mod pak) opens on its own.
    /// </summary>
    internal static class PakSource
    {
        private static readonly Regex PatchPakRegex = new(@"\.patch_[0-9]{3}\.pak$", RegexOptions.IgnoreCase);

        public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

        public static IPakFile Open(string path)
        {
            if (Directory.Exists(path))
                return new RePakCollection(path);
            if (HasPatchPaks(path))
                return new PatchedPakFile(path);
            return new PakFile(path);
        }

        /// <summary>
        /// True if <paramref name="pakPath"/> is a base pak with <c>&lt;name&gt;.patch_NNN.pak</c> files next to it.
        /// </summary>
        public static bool HasPatchPaks(string pakPath)
        {
            var fileName = Path.GetFileName(pakPath);
            if (PatchPakRegex.IsMatch(fileName))
                return false;

            var directory = Path.GetDirectoryName(Path.GetFullPath(pakPath));
            if (directory == null || !Directory.Exists(directory))
                return false;

            // PatchedPakFile matches patch files to the base name case-sensitively; do the same here.
            var prefix = fileName + ".patch_";
            return Directory.EnumerateFiles(directory, fileName + ".patch_*.pak")
                .Select(Path.GetFileName)
                .Any(f => f != null && f.StartsWith(prefix, StringComparison.Ordinal) && PatchPakRegex.IsMatch(f));
        }
    }
}
