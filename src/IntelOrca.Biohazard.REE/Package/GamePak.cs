using System.IO;

namespace IntelOrca.Biohazard.REE.Package
{
    /// <summary>
    /// Opens a pak path the way the game sees it.
    /// </summary>
    public static class GamePak
    {
        /// <summary>
        /// Opens <paramref name="path"/> with its patches applied. A game install directory opens as a
        /// <see cref="RePakCollection"/> (chunk, sub, patch and DLC paks). A pak file opens as a
        /// <see cref="PatchedPakFile"/>, so a base pak such as <c>re_chunk_000.pak</c> has its
        /// <c>.patch_NNN.pak</c> siblings layered on top, while a patch or mod pak, which has no
        /// patches of its own, opens on its own.
        /// </summary>
        public static IPakFile Open(string path) => Open(path, int.MaxValue);

        /// <summary>
        /// Like <see cref="Open(string)"/>, but only patch paks numbered up to
        /// <paramref name="maxPatch"/> are layered on top, e.g. to read the game as shipped when mods
        /// are installed as higher-numbered patch paks. A patch or mod pak opened directly is still
        /// opened on its own.
        /// </summary>
        public static IPakFile Open(string path, int maxPatch)
        {
            return Directory.Exists(path)
                ? new RePakCollection(path, maxPatch)
                : new PatchedPakFile(path, maxPatch);
        }

        /// <summary>
        /// True if <paramref name="path"/> is something <see cref="Open"/> can open.
        /// </summary>
        public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
    }
}
