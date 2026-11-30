using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using IntelOrca.Biohazard.REE.Messages;
using IntelOrca.Biohazard.REE.Package;
using IntelOrca.Biohazard.REEUtils.Commands;

namespace IntelOrca.Biohazard.REEUtils.Tests
{
    /// <summary>
    /// Regression: `reeutils tree -g re8 --pak re_chunk_000.pak &lt;scene&gt;` read the launch version of the
    /// scene from the base pak alone, ignoring the .patch_NNN.pak files that override it. The embedded RSZ
    /// dump describes the current game version, so the stale scene failed to parse, while the MCP server
    /// (given the install directory) layered the patches and read it fine. CLI and MCP must open paks the
    /// same way: a base pak with its patches layered on top.
    /// </summary>
    public sealed class TestPakSource
    {
        private const string EntryPath = "natives/stm/message/test.msg.23";

        [Fact]
        public void BasePak_Layers_Patch_Paks()
        {
            using var temp = CreateInstall();
            using var pak = PakSource.Open(temp.GetSubPath("re_chunk_000.pak"));
            Assert.Equal("patch_002", ReadMsgValue(pak.GetEntryData(EntryPath)!));
            Assert.NotNull(pak.GetEntryData("natives/stm/base_only.txt"));
        }

        [Fact]
        public void InstallDirectory_Layers_Patch_Paks()
        {
            using var temp = CreateInstall();
            using var pak = PakSource.Open(temp.Path);
            Assert.Equal("patch_002", ReadMsgValue(pak.GetEntryData(EntryPath)!));
        }

        [Fact]
        public void PatchPak_Opens_On_Its_Own()
        {
            using var temp = CreateInstall();
            var patchPath = temp.GetSubPath("re_chunk_000.pak.patch_001.pak");
            Assert.False(PakSource.HasPatchPaks(patchPath));
            using var pak = PakSource.Open(patchPath);
            Assert.Equal("patch_001", ReadMsgValue(pak.GetEntryData(EntryPath)!));
            Assert.Null(pak.GetEntryData("natives/stm/base_only.txt"));
        }

        [Fact]
        public void Pak_Without_Patches_Opens_On_Its_Own()
        {
            using var temp = new TempFolder();
            var path = temp.GetSubPath("mod.pak");
            SavePak(path, "mod");
            Assert.False(PakSource.HasPatchPaks(path));
            using var pak = PakSource.Open(path);
            Assert.IsType<PakFile>(pak);
            Assert.Equal("mod", ReadMsgValue(pak.GetEntryData(EntryPath)!));
        }

        [Fact]
        public async Task TreeCommand_BasePak_Reads_Patched_File()
        {
            using var temp = CreateInstall();
            var value = await RunTreeAsync(new TreeCommand.Settings
            {
                PakPath = temp.GetSubPath("re_chunk_000.pak"),
                PathArgument = EntryPath,
                Json = true
            });
            Assert.Equal("patch_002", value);
        }

        [Fact]
        public async Task TreeCommand_Install_Reads_Patched_File()
        {
            using var temp = CreateInstall();
            var value = await RunTreeAsync(new TreeCommand.Settings
            {
                InstallPath = temp.Path,
                PathArgument = EntryPath,
                Json = true
            });
            Assert.Equal("patch_002", value);
        }

        private static async Task<string?> RunTreeAsync(TreeCommand.Settings settings)
        {
            using var output = new MemoryStream();
            var cmd = new TreeCommand { JsonOutputOverride = output };
            Assert.Equal(0, await cmd.ExecuteAsync(null!, settings));
            output.Position = 0;
            using var parsed = JsonDocument.Parse(output);
            return parsed.RootElement.GetProperty("entries")[0].GetProperty("values")[0].GetString();
        }

        private static TempFolder CreateInstall()
        {
            var temp = new TempFolder();
            SavePak(temp.GetSubPath("re_chunk_000.pak"), "base", ("natives/stm/base_only.txt", [1, 2, 3]));
            // Written out of order to check patches are applied by number, not directory order.
            SavePak(temp.GetSubPath("re_chunk_000.pak.patch_002.pak"), "patch_002");
            SavePak(temp.GetSubPath("re_chunk_000.pak.patch_001.pak"), "patch_001");
            return temp;
        }

        private static void SavePak(string path, string msgValue, params (string Path, byte[] Data)[] extra)
        {
            var builder = new PakFileBuilder();
            builder.AddEntry(EntryPath, BuildMsg(msgValue));
            foreach (var (p, data) in extra)
                builder.AddEntry(p, data);
            builder.Save(path);
        }

        private static byte[] BuildMsg(string value)
        {
            var builder = new MsgFile.Builder
            {
                Version = 23,
                Languages = [LanguageId.English]
            };
            builder.Messages.Add(new Msg
            {
                Guid = Guid.NewGuid(),
                Crc = 0,
                Name = "Test",
                Values = [new MsgValue(LanguageId.English, value)]
            });
            return builder.Build().Data.ToArray();
        }

        private static string ReadMsgValue(byte[] data)
        {
            return new MsgFile(data).ToBuilder().Messages[0].Values[0].Text;
        }
    }
}
