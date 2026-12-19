using System.Text;
using IntelOrca.Biohazard.REE.Rsz;

namespace IntelOrca.Biohazard.REE.Tests
{
    /// <summary>
    /// Regression tests for RSZ data written with a different type layout than the type database
    /// describes. RE8's base re_chunk_000.pak holds pre-patch_006 copies of
    /// natives/stm/light/postzone/area0N/area0N_posteffectzone.scn.20 in which
    /// app.PostProcessZoneControl has CRC 0x46c45c0c rather than the database's 0x359d8457. The
    /// zone control decoded "successfully" with the wrong layout, and the read only failed on the
    /// next instance, a via.GameObject, which hid the real cause.
    /// </summary>
    public sealed class TestRszTypeCrcMismatch
    {
        private const uint ZoneControlId = 0xa3687a38;
        private const uint OldZoneControlCrc = 0x46c45c0c;
        private const uint NewZoneControlCrc = 0x359d8457;

        [Fact]
        public void ReadObjectList_LayoutMismatch_NamesMismatchedType()
        {
            var oldRepo = CreateRepository(OldZoneControlCrc, ["_Priority", "_Removed"]);
            var newRepo = CreateRepository(NewZoneControlCrc, ["_Priority"]);
            var rsz = BuildFile(oldRepo);

            var ex = Assert.Throws<Exception>(() => rsz.ReadObjectList(newRepo));

            // The read fails on the game object that follows the misread zone control...
            Assert.Contains("of type 'via.GameObject'", ex.Message);
            // ...and the message names the zone control as the type whose layout differs.
            Assert.Contains("Type layout mismatch", ex.Message);
            Assert.Contains("'app.PostProcessZoneControl' (id 0xa3687a38)", ex.Message);
            Assert.Contains("has CRC 0x46c45c0c, type database has 0x359d8457", ex.Message);
        }

        [Fact]
        public void FindTypeCrcMismatches_ReportsOnlyMismatchedInstances()
        {
            var oldRepo = CreateRepository(OldZoneControlCrc, ["_Priority", "_Removed"]);
            var newRepo = CreateRepository(NewZoneControlCrc, ["_Priority"]);
            var rsz = BuildFile(oldRepo);

            Assert.Empty(rsz.FindTypeCrcMismatches(oldRepo));

            var mismatch = Assert.Single(rsz.FindTypeCrcMismatches(newRepo));
            Assert.Equal("app.PostProcessZoneControl", mismatch.Type.Name);
            Assert.Equal(OldZoneControlCrc, mismatch.FileCrc);
            Assert.Equal(NewZoneControlCrc, mismatch.RepositoryCrc);
        }

        [Fact]
        public void ReadObjectList_MatchingLayout_RoundTrips()
        {
            var repo = CreateRepository(NewZoneControlCrc, ["_Priority"]);
            var rsz = new RszFile.Builder(repo, 16)
            {
                Objects = [CreateZoneControl(repo), CreateGameObject(repo)]
            }.Build();

            var objects = rsz.ReadObjectList(repo);
            Assert.Equal(2, objects.Length);
            Assert.Equal(2, ((RszValueNode)objects[0]["_Priority"]).AsInt32());
            Assert.Equal("PZ_st10_257_SideSearchCave06_Out", ((RszStringNode)objects[1]["Name"]).Value);
        }

        [Fact]
        public void ReadObjectList_UnknownType_ReportsTypeIdInHex()
        {
            var oldRepo = CreateRepository(OldZoneControlCrc, ["_Priority"]);
            var rsz = BuildFile(oldRepo);
            var repoWithoutZoneControl = RszRepositorySerializer.Default.FromJson(Encoding.UTF8.GetBytes(
                $$"""
                {
                  "0": { "crc": "0", "name": "", "fields": [] },
                  "c902a417": { "crc": "cbcfba78", "name": "via.GameObject", "fields": [ {{Field("Name", "String")}} ] }
                }
                """));

            var ex = Assert.Throws<Exception>(() => rsz.ReadObjectList(repoWithoutZoneControl));
            Assert.Contains("0xa3687a38", ex.Message);
            Assert.Contains("not found in the RSZ type database", ex.Message);
        }

        /// <summary>
        /// Writes a zone control followed by a game object, as in a post-process zone scene.
        /// </summary>
        private static RszFile BuildFile(RszTypeRepository repo)
        {
            var zoneControl = CreateZoneControl(repo);
            if (zoneControl.Type.FindFieldIndex("_Removed") != -1)
            {
                // Read with the newer layout, this becomes the game object's name length.
                zoneControl = zoneControl.SetField("_Removed", int.MaxValue);
            }
            return new RszFile.Builder(repo, 16)
            {
                Objects = [zoneControl, CreateGameObject(repo)]
            }.Build();
        }

        private static RszObjectNode CreateZoneControl(RszTypeRepository repo)
            => repo.Create("app.PostProcessZoneControl").SetField("_Priority", 2);

        private static RszObjectNode CreateGameObject(RszTypeRepository repo)
            => repo.Create("via.GameObject").SetField("Name", new RszStringNode("PZ_st10_257_SideSearchCave06_Out"));

        private static RszTypeRepository CreateRepository(uint zoneControlCrc, string[] zoneControlFields)
        {
            var fields = string.Join(", ", zoneControlFields.Select(x => Field(x, "S32")));
            var json = $$"""
                {
                  "0": { "crc": "0", "name": "", "fields": [] },
                  "c902a417": { "crc": "cbcfba78", "name": "via.GameObject", "fields": [ {{Field("Name", "String")}} ] },
                  "{{ZoneControlId:x8}}": { "crc": "{{zoneControlCrc:x8}}", "name": "app.PostProcessZoneControl", "fields": [ {{fields}} ] }
                }
                """;
            return RszRepositorySerializer.Default.FromJson(Encoding.UTF8.GetBytes(json));
        }

        private static string Field(string name, string type)
            => $$"""{ "align": 4, "array": false, "name": "{{name}}", "native": false, "original_type": "", "size": 4, "type": "{{type}}" }""";
    }
}
