using IntelOrca.Biohazard.REE.Package;

namespace IntelOrca.Biohazard.REE.Tests
{
    // Bare_File_Name_Opens changes the process-wide current directory.
    [CollectionDefinition(nameof(TestGamePak), DisableParallelization = true)]
    public sealed class TestGamePakCollection;

    [Collection(nameof(TestGamePak))]
    public sealed class TestGamePak
    {
        private const string EntryPath = "natives/stm/test.txt";
        private const string BaseOnlyPath = "natives/stm/base_only.txt";
        private const string SubPath = "natives/stm/sub.txt";

        [Fact]
        public void BasePak_Layers_Patch_Paks()
        {
            using var temp = CreateInstall();
            using var pak = GamePak.Open(temp.GetSubPath("re_chunk_000.pak"));
            Assert.Equal([2], pak.GetEntryData(EntryPath));
            Assert.NotNull(pak.GetEntryData(BaseOnlyPath));
        }

        [Fact]
        public void InstallDirectory_Layers_Patch_Paks()
        {
            using var temp = CreateInstall();
            using var pak = GamePak.Open(temp.Path);
            Assert.Equal([2], pak.GetEntryData(EntryPath));
            Assert.NotNull(pak.GetEntryData(BaseOnlyPath));
        }

        [Fact]
        public void PatchPak_Opens_On_Its_Own()
        {
            using var temp = CreateInstall();
            using var pak = GamePak.Open(temp.GetSubPath("re_chunk_000.pak.patch_001.pak"));
            Assert.Equal([1], pak.GetEntryData(EntryPath));
            Assert.Null(pak.GetEntryData(BaseOnlyPath));
        }

        [Fact]
        public void Pak_Without_Patches_Opens_On_Its_Own()
        {
            using var temp = new TempFolder();
            SavePak(temp.GetSubPath("mod.pak"), 7);
            using var pak = GamePak.Open(temp.GetSubPath("mod.pak"));
            Assert.Equal([7], pak.GetEntryData(EntryPath));
        }

        [Fact]
        public void Bare_File_Name_Opens()
        {
            using var temp = CreateInstall();
            var previous = Environment.CurrentDirectory;
            try
            {
                Environment.CurrentDirectory = temp.Path;
                using var pak = GamePak.Open("re_chunk_000.pak");
                Assert.Equal([2], pak.GetEntryData(EntryPath));
            }
            finally
            {
                Environment.CurrentDirectory = previous;
            }
        }

        [Fact]
        public void Patch_Suffix_Matches_Case_Insensitively()
        {
            using var temp = new TempFolder();
            SavePak(temp.GetSubPath("re_chunk_000.pak"), 0);
            SavePak(temp.GetSubPath("RE_CHUNK_000.PAK.PATCH_001.PAK"), 1);
            using var pak = GamePak.Open(temp.GetSubPath("re_chunk_000.pak"));
            Assert.Equal([1], pak.GetEntryData(EntryPath));
        }

        [Fact]
        public void Base_Name_Matches_Case_Insensitively_On_Windows()
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs a case-insensitive file system.");
            using var temp = CreateInstall();
            using var pak = GamePak.Open(temp.GetSubPath("RE_CHUNK_000.PAK"));
            Assert.Equal([2], pak.GetEntryData(EntryPath));
        }

        [Fact]
        public void MaxPatch_Skips_Higher_Patch_Paks()
        {
            using var temp = CreateInstall();
            using (var pak = GamePak.Open(temp.GetSubPath("re_chunk_000.pak"), maxPatch: 1))
                Assert.Equal([1], pak.GetEntryData(EntryPath));
            using (var pak = GamePak.Open(temp.Path, maxPatch: 1))
                Assert.Equal([1], pak.GetEntryData(EntryPath));
            using (var pak = new PatchedPakFile(temp.GetSubPath("re_chunk_000.pak"), maxPatch: 0))
            {
                Assert.Equal([0], pak.GetEntryData(EntryPath));
                Assert.NotNull(pak.GetEntryData(BaseOnlyPath));
            }
        }

        [Fact]
        public void MaxPatch_Applies_To_Sub_Paks()
        {
            using var temp = new TempFolder();
            SavePak(temp.GetSubPath("re_chunk_000.pak"), 0);
            SaveSubPak(temp.GetSubPath("re_chunk_000.pak.sub_000.pak"), 10);
            SaveSubPak(temp.GetSubPath("re_chunk_000.pak.sub_000.pak.patch_001.pak"), 11);
            SaveSubPak(temp.GetSubPath("re_chunk_000.pak.sub_000.pak.patch_002.pak"), 12);

            using (var install = new RePakCollection(temp.Path, maxPatch: 1))
                Assert.Equal([11], install.GetEntryData(SubPath));
            using (var install = new RePakCollection(temp.Path))
                Assert.Equal([12], install.GetEntryData(SubPath));

            static void SaveSubPak(string path, byte value)
            {
                var builder = new PakFileBuilder();
                builder.AddEntry(SubPath, new byte[] { value });
                builder.Save(path);
            }
        }

        private static TempFolder CreateInstall()
        {
            var temp = new TempFolder();
            SavePak(temp.GetSubPath("re_chunk_000.pak"), 0, (BaseOnlyPath, [9]));
            // Written out of order to check patches are applied by number, not directory order.
            SavePak(temp.GetSubPath("re_chunk_000.pak.patch_002.pak"), 2);
            SavePak(temp.GetSubPath("re_chunk_000.pak.patch_001.pak"), 1);
            return temp;
        }

        private static void SavePak(string path, byte value, params (string Path, byte[] Data)[] extra)
        {
            var builder = new PakFileBuilder();
            builder.AddEntry(EntryPath, new byte[] { value });
            foreach (var (p, data) in extra)
                builder.AddEntry(p, data);
            builder.Save(path);
        }
    }
}
