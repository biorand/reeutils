using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Threading;
using IntelOrca.Biohazard.REE.Cryptography;
using IntelOrca.Biohazard.REE.Messages;
using IntelOrca.Biohazard.REE.Package;
using IntelOrca.Biohazard.REE.Rsz;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntelOrca.Biohazard.REEUtils.Tests
{
    public sealed class TestMcpServer
    {
        [Fact]
        public void SetGame_Clears_Open_Pak_When_Switching_Games()
        {
            using var temp = new TempFolder();
            var pakPath = temp.GetSubPath("test.pak");

            var builder = new PakFileBuilder();
            builder.AddEntry("natives/stm/leveldesign/test.txt", Encoding.UTF8.GetBytes("hello"));
            builder.Save(pakPath);

            using var session = new McpSession();
            session.OpenPak(pakPath);
            session.SetGame("re8");

            Assert.NotNull(session.Pak);

            session.SetGame("re9");

            Assert.Null(session.Pak);
            Assert.Equal("re9", session.Game);
            Assert.NotNull(session.PakList);
            Assert.NotNull(session.RszTypeRepository);
        }

        [Fact]
        public async Task Mcp_Server_Supports_Basic_Workflow()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            using var temp = new TempFolder();
            var pakPath = temp.GetSubPath("test.pak");
            var pakListPath = temp.GetSubPath("paklist.txt");

            const string textPath = "natives/stm/leveldesign/chapter/test/test.txt";
            const string msgPath = "natives/stm/message/test.msg.22";
            const string scenePath = "natives/stm/test/scene/test.scn.20";
            var repo = McpEmbeddedData.GetRszTypeRepository("re9");

            var pakBuilder = new PakFileBuilder();
            pakBuilder.AddEntry(textPath, Encoding.UTF8.GetBytes("This contains LevelFlow text."));
            pakBuilder.AddEntry(msgPath, BuildMsg("Greeting", "Hello MCP"));
            pakBuilder.AddEntry(scenePath, BuildSceneFile(repo));
            pakBuilder.Save(pakPath);

            File.WriteAllText(pakListPath, string.Join('\n', new[] { textPath, msgPath, scenePath }) + "\n");

            await using var client = await McpServerTestHost.CreateClientAsync(cancellationToken);

            var toolNames = (await client.ListToolsAsync(cancellationToken: cancellationToken)).Select(x => x.Name).ToArray();
            Assert.Contains("open_pak", toolNames);
            Assert.Contains("close_pak", toolNames);
            Assert.Contains("open_pak_list", toolNames);
            Assert.Contains("list_games", toolNames);
            Assert.Contains("search", toolNames);
            Assert.Contains("find", toolNames);
            Assert.Contains("read", toolNames);
            Assert.Contains("set_game", toolNames);
            Assert.Contains("get_type", toolNames);
            Assert.Contains("generate_class", toolNames);

            var listGamesText = await McpServerTestHost.CallToolTextAsync(client, "list_games", cancellationToken: cancellationToken);
            Assert.Contains("\"re9\"", listGamesText);

            var openPakText = await McpServerTestHost.CallToolTextAsync(client, "open_pak", new Dictionary<string, object?>
            {
                ["path"] = pakPath
            }, cancellationToken);
            Assert.Contains(pakPath.Replace("\\", "\\\\"), openPakText);

            var findError = await client.CallToolAsync("find", new Dictionary<string, object?>
            {
                ["patterns"] = new[] { "*.txt" }
            }, cancellationToken: cancellationToken);
            Assert.True(findError.IsError is true);
            Assert.Contains("No pak list is loaded", McpServerTestHost.GetText(findError));

            await McpServerTestHost.CallToolTextAsync(client, "open_pak_list", new Dictionary<string, object?>
            {
                ["path"] = pakListPath
            }, cancellationToken);

            var listFilesText = await McpServerTestHost.CallToolTextAsync(client, "list_files", new Dictionary<string, object?>
            {
                ["path"] = "natives/stm"
            }, cancellationToken);
            Assert.Contains("\"name\": \"leveldesign\"", listFilesText);
            Assert.Contains("\"name\": \"message\"", listFilesText);

            var searchText = await McpServerTestHost.CallToolTextAsync(client, "search", new Dictionary<string, object?>
            {
                ["regex"] = "LevelFlow",
                ["paths"] = new[] { "natives/stm/leveldesign" },
                ["maxResults"] = 10
            }, cancellationToken);
            Assert.Contains(textPath, searchText);
            Assert.Contains("LevelFlow", searchText);

            var readText = await McpServerTestHost.CallToolTextAsync(client, "read", new Dictionary<string, object?>
            {
                ["path"] = msgPath
            }, cancellationToken);
            Assert.Contains("\"name\": \"Greeting\"", readText);
            Assert.Contains("Hello MCP", readText);

            await McpServerTestHost.CallToolTextAsync(client, "set_game", new Dictionary<string, object?>
            {
                ["game"] = "re9"
            }, cancellationToken);

            var collapsedSceneText = await McpServerTestHost.CallToolTextAsync(client, "read", new Dictionary<string, object?>
            {
                ["path"] = scenePath
            }, cancellationToken);
            Assert.Contains("\"@type\": \"via.Transform\"", collapsedSceneText);

            var expandedSceneText = await McpServerTestHost.CallToolTextAsync(client, "read", new Dictionary<string, object?>
            {
                ["path"] = scenePath,
                ["expand_nodes"] = new[] { "Root" }
            }, cancellationToken);

            using var collapsedSceneJson = JsonDocument.Parse(collapsedSceneText);
            using var expandedSceneJson = JsonDocument.Parse(expandedSceneText);

            var collapsedRootComponent = GetFirstComponent(collapsedSceneJson.RootElement);
            var collapsedChildComponent = GetFirstChildComponent(collapsedSceneJson.RootElement);
            var expandedRootComponent = GetFirstComponent(expandedSceneJson.RootElement);
            var expandedChildComponent = GetFirstChildComponent(expandedSceneJson.RootElement);

            Assert.Single(collapsedRootComponent.EnumerateObject());
            Assert.Single(collapsedChildComponent.EnumerateObject());
            Assert.True(expandedRootComponent.EnumerateObject().Count() > 1);
            Assert.True(expandedChildComponent.EnumerateObject().Count() > 1);

            var getTypeText = await McpServerTestHost.CallToolTextAsync(client, "get_type", new Dictionary<string, object?>
            {
                ["typeName"] = "app.InventorySlotCapacitySetting"
            }, cancellationToken);
            Assert.Contains("InventorySlotCapacitySetting", getTypeText);
            Assert.Contains("\"fields\"", getTypeText);

            var generateClassText = await McpServerTestHost.CallToolTextAsync(client, "generate_class", new Dictionary<string, object?>
            {
                ["typeNames"] = new[] { "app.InventorySlotCapacitySetting" },
                ["includeEnums"] = false
            }, cancellationToken);
            Assert.Contains("InventorySlotCapacitySetting", generateClassText);
        }

        [Fact]
        public async Task Mcp_Close_And_Switch_Release_All_Pak_Files()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            using var temp = new TempFolder();
            var singlePak = temp.GetSubPath("single.pak");
            CreatePak(singlePak);
            var installPath = temp.GetSubPath("game");
            var installPaks = CreateInstall(installPath);
            var diskMsg = temp.GetSubPath("disk.msg.22");
            File.WriteAllBytes(diskMsg, BuildMsg("DiskGreeting", "Hello from disk"));

            await using var client = await McpServerTestHost.CreateClientAsync(cancellationToken);
            await McpServerTestHost.CallToolTextAsync(client, "open_pak", new Dictionary<string, object?>
            {
                ["path"] = singlePak
            }, cancellationToken);
            await McpServerTestHost.CallToolTextAsync(client, "set_game", new Dictionary<string, object?>
            {
                ["game"] = "re9"
            }, cancellationToken);

            if (OperatingSystem.IsWindows())
                Assert.Throws<IOException>(() => AssertFileUnlocked(singlePak));

            await McpServerTestHost.CallToolTextAsync(client, "open_pak", new Dictionary<string, object?>
            {
                ["path"] = installPath
            }, cancellationToken);
            AssertFileUnlocked(singlePak);
            if (OperatingSystem.IsWindows())
            {
                foreach (var path in installPaks)
                    Assert.Throws<IOException>(() => AssertFileUnlocked(path));
            }

            await McpServerTestHost.CallToolTextAsync(client, "open_pak", new Dictionary<string, object?>
            {
                ["path"] = singlePak
            }, cancellationToken);
            foreach (var path in installPaks)
                AssertFileUnlocked(path);

            await McpServerTestHost.CallToolTextAsync(client, "open_pak", new Dictionary<string, object?>
            {
                ["path"] = installPath
            }, cancellationToken);
            AssertFileUnlocked(singlePak);

            for (var i = 0; i < 2; i++)
            {
                var closeText = await McpServerTestHost.CallToolTextAsync(client, "close_pak", cancellationToken: cancellationToken);
                using var status = JsonDocument.Parse(closeText);
                Assert.False(status.RootElement.GetProperty("pakLoaded").GetBoolean());
                Assert.Equal(JsonValueKind.Null, status.RootElement.GetProperty("pakPath").ValueKind);
                Assert.Equal("re9", status.RootElement.GetProperty("game").GetString());
                Assert.True(status.RootElement.GetProperty("pakListLoaded").GetBoolean());
                Assert.True(status.RootElement.GetProperty("rszLoaded").GetBoolean());
                Assert.Equal("embedded:paklist.re9.txt.gz", status.RootElement.GetProperty("pakListSource").GetString());
                Assert.Equal("embedded:rszre9.json.gz", status.RootElement.GetProperty("rszSource").GetString());
            }

            foreach (var path in installPaks)
                AssertFileUnlocked(path);

            var calls = new (string Name, Dictionary<string, object?> Args)[]
            {
                ("find", new() { ["patterns"] = new[] { "*.txt" } }),
                ("search", new() { ["regex"] = "hello", ["paths"] = new[] { "natives/stm" }, ["maxResults"] = 10 }),
                ("list_files", new()),
                ("read", new() { ["path"] = "natives/stm/test.msg.22" }),
                ("fix_re8_chapter1_inventory_unlock", new() { ["path"] = "natives/stm/test.fsmv2.40", ["outputPath"] = temp.GetSubPath("output.fsmv2.40") })
            };
            foreach (var (name, args) in calls)
            {
                var result = await client.CallToolAsync(name, args, cancellationToken: cancellationToken);
                Assert.True(result.IsError is true, name);
                Assert.Contains("No pak is open. Call open_pak first.", McpServerTestHost.GetText(result));
            }

            var diskText = await McpServerTestHost.CallToolTextAsync(client, "read", new Dictionary<string, object?>
            {
                ["path"] = diskMsg
            }, cancellationToken);
            Assert.Contains("DiskGreeting", diskText);

            var reopenText = await McpServerTestHost.CallToolTextAsync(client, "open_pak", new Dictionary<string, object?>
            {
                ["path"] = singlePak
            }, cancellationToken);
            using var reopened = JsonDocument.Parse(reopenText);
            Assert.True(reopened.RootElement.GetProperty("pakLoaded").GetBoolean());
            Assert.Equal("re9", reopened.RootElement.GetProperty("game").GetString());
            Assert.True(reopened.RootElement.GetProperty("pakListLoaded").GetBoolean());
            Assert.True(reopened.RootElement.GetProperty("rszLoaded").GetBoolean());
            await McpServerTestHost.CallToolTextAsync(client, "find", new Dictionary<string, object?>
            {
                ["patterns"] = new[] { "*.txt" }
            }, cancellationToken);
            await McpServerTestHost.CallToolTextAsync(client, "close_pak", cancellationToken: cancellationToken);
            AssertFileUnlocked(singlePak);
        }

        [Theory]
        [InlineData("single")]
        [InlineData("patch")]
        [InlineData("subpatch")]
        [InlineData("dlc")]
        public async Task Mcp_Failed_Open_Releases_Partial_Archives_And_Preserves_Current_Pak(string invalidPart)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            using var temp = new TempFolder();
            var currentPak = temp.GetSubPath("current.pak");
            CreatePak(currentPak);
            var installPath = temp.GetSubPath("game");
            var installPaks = CreateInstall(installPath);
            var invalidSingle = temp.GetSubPath("invalid.pak");
            var invalidPath = invalidPart switch
            {
                "single" => invalidSingle,
                "patch" => installPaks[2],
                "subpatch" => installPaks[4],
                "dlc" => installPaks[5],
                _ => throw new ArgumentOutOfRangeException(nameof(invalidPart))
            };
            File.WriteAllBytes(invalidPath, new byte[16]);

            await using var client = await McpServerTestHost.CreateClientAsync(cancellationToken);
            await McpServerTestHost.CallToolTextAsync(client, "open_pak", new Dictionary<string, object?>
            {
                ["path"] = currentPak
            }, cancellationToken);
            var failed = await client.CallToolAsync("open_pak", new Dictionary<string, object?>
            {
                ["path"] = invalidPart == "single" ? invalidSingle : installPath
            }, cancellationToken: cancellationToken);
            Assert.True(failed.IsError is true);

            foreach (var path in installPaks)
                AssertFileUnlocked(path);
            if (invalidPart == "single")
                AssertFileUnlocked(invalidSingle);
            await McpServerTestHost.CallToolTextAsync(client, "list_files", cancellationToken: cancellationToken);
            if (OperatingSystem.IsWindows())
                Assert.Throws<IOException>(() => AssertFileUnlocked(currentPak));
            await McpServerTestHost.CallToolTextAsync(client, "close_pak", cancellationToken: cancellationToken);
            AssertFileUnlocked(currentPak);
        }

        [Fact]
        public async Task Mcp_Find_Returns_Matching_Paths()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            using var temp = new TempFolder();
            var pakPath = temp.GetSubPath("test.pak");
            var pakListPath = temp.GetSubPath("paklist.txt");

            const string textPath = "natives/stm/leveldesign/chapter/test/test.txt";
            const string msgPath = "natives/stm/message/test.msg.22";
            const string scenePath = "natives/stm/test/scene/test.scn.20";

            var pakBuilder = new PakFileBuilder();
            pakBuilder.AddEntry(textPath, Encoding.UTF8.GetBytes("hello"));
            pakBuilder.AddEntry(msgPath, Encoding.UTF8.GetBytes("hello"));
            pakBuilder.AddEntry(scenePath, Encoding.UTF8.GetBytes("hello"));
            pakBuilder.Save(pakPath);

            File.WriteAllText(pakListPath, string.Join('\n', new[] { textPath, msgPath, scenePath }) + "\n");

            await using var client = await McpServerTestHost.CreateClientAsync(cancellationToken);
            await McpServerTestHost.CallToolTextAsync(client, "open_pak", new Dictionary<string, object?>
            {
                ["path"] = pakPath
            }, cancellationToken);
            await McpServerTestHost.CallToolTextAsync(client, "open_pak_list", new Dictionary<string, object?>
            {
                ["path"] = pakListPath
            }, cancellationToken);

            var findText = await McpServerTestHost.CallToolTextAsync(client, "find", new Dictionary<string, object?>
            {
                ["patterns"] = new[] { "test.scn", "*.txt" }
            }, cancellationToken);

            using var findJson = JsonDocument.Parse(findText);
            var paths = findJson.RootElement.GetProperty("paths").EnumerateArray().Select(x => x.GetString()).ToArray();
            Assert.Equal(new[] { textPath, scenePath }, paths);

            var noMatchText = await McpServerTestHost.CallToolTextAsync(client, "find", new Dictionary<string, object?>
            {
                ["patterns"] = new[] { "does-not-exist" }
            }, cancellationToken);

            using var noMatchJson = JsonDocument.Parse(noMatchText);
            Assert.Empty(noMatchJson.RootElement.GetProperty("paths").EnumerateArray());
        }

        private static string[] CreateInstall(string path)
        {
            Directory.CreateDirectory(path);
            var dlcPath = Path.Combine(path, "dlc");
            Directory.CreateDirectory(dlcPath);
            var paks = new[]
            {
                Path.Combine(path, "re_chunk_000.pak"),
                Path.Combine(path, "re_chunk_000.pak.patch_001.pak"),
                Path.Combine(path, "re_chunk_000.pak.patch_013.pak"),
                Path.Combine(path, "re_chunk_000.pak.sub_000.pak"),
                Path.Combine(path, "re_chunk_000.pak.sub_000.pak.patch_001.pak"),
                Path.Combine(dlcPath, "re_dlc_test.pak")
            };
            foreach (var pak in paks)
                CreatePak(pak);
            return paks;
        }

        private static void CreatePak(string path)
        {
            var builder = new PakFileBuilder();
            builder.AddEntry("natives/stm/test.txt", Encoding.UTF8.GetBytes("hello"));
            builder.Save(path);
        }

        private static void AssertFileUnlocked(string path)
        {
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            var movedPath = path + ".moved";
            File.Move(path, movedPath);
            File.Move(movedPath, path);
        }

        private static byte[] BuildMsg(string name, string text)
        {
            var builder = new MsgFile.Builder
            {
                Version = 22,
                Languages = [LanguageId.English],
                Messages =
                [
                    new Msg
                    {
                        Guid = Guid.NewGuid(),
                        Crc = MurMur3.HashData(name),
                        Name = name,
                        Values = [new MsgValue(LanguageId.English, text)]
                    }
                ]
            };
            return builder.Build().Data.ToArray();
        }

        private static byte[] BuildSceneFile(IntelOrca.Biohazard.REE.Rsz.RszTypeRepository repo)
        {
            var scene = new IntelOrca.Biohazard.REE.Rsz.RszScene().Add(new IntelOrca.Biohazard.REE.Rsz.RszGameObject(
                Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
                null,
                repo.Create("via.GameObject").Set("Name", "Root"),
                [repo.Create("via.Transform")],
                [new IntelOrca.Biohazard.REE.Rsz.RszGameObject(
                    Guid.Parse("bbbbbbbb-cccc-dddd-eeee-ffffffffffff"),
                    null,
                    repo.Create("via.GameObject").Set("Name", "Child"),
                    [repo.Create("via.Transform")],
                    [])]));

            var builder = new IntelOrca.Biohazard.REE.Rsz.ScnFile(20, EmbeddedData.GetFile("empty.scn.20")!).ToBuilder(repo);
            builder.Scene = scene;
            return builder.Build().Data.ToArray();
        }

        private static JsonElement GetFirstComponent(JsonElement root)
        {
            var gameObject = Assert.Single(root.GetProperty("@children").EnumerateArray());
            return Assert.Single(gameObject.GetProperty("@components").EnumerateArray());
        }

        private static JsonElement GetFirstChildComponent(JsonElement root)
        {
            var gameObject = Assert.Single(root.GetProperty("@children").EnumerateArray());
            var childObject = Assert.Single(gameObject.GetProperty("@children").EnumerateArray());
            return Assert.Single(childObject.GetProperty("@components").EnumerateArray());
        }
    }
}
