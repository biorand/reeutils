namespace IntelOrca.Biohazard.REE.Tests
{
    /// <summary>
    /// Which patch paks belong to the game as shipped, for tests that read real game data. Mods and
    /// randomizer output are installed as extra <c>.patch_NNN.pak</c> files above the game's own
    /// patches; reading them would make test results depend on what happens to be installed on the
    /// test machine.
    /// </summary>
    public static class VanillaPaks
    {
        /// <summary>
        /// The highest official patch pak number for <paramref name="game"/>, for
        /// <see cref="Package.RePakCollection(string, int)"/>. Raise it when the game itself is
        /// updated with a new patch pak.
        /// </summary>
        public static int GetMaxPatch(string game) => game switch
        {
            GameNames.RE2 => 7,
            GameNames.RE3 => 2,
            GameNames.RE4 => 5,
            GameNames.RE7 => 8,
            GameNames.RE8 => 12,
            GameNames.RE9 => 5,
            _ => int.MaxValue // Not checked against an install yet: read every patch pak.
        };
    }
}
