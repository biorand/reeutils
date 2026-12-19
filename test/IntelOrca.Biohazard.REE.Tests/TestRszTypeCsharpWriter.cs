using IntelOrca.Biohazard.REE.Rsz;

namespace IntelOrca.Biohazard.REE.Tests
{
    public class TestRszTypeCsharpWriter : IDisposable
    {
        private readonly OriginalPakHelper _pakHelper = OriginalPakHelper.Default;

        public void Dispose()
        {
            _pakHelper.Dispose();
        }

        [Fact]
        public void Generate_Simple()
        {
            AssertCode(GameNames.RE4, "chainsaw.WeaponPartsCombineDefinitionUserdata",
                """
                namespace chainsaw
                {
                    internal class WeaponPartsCombineDefinitionUserdata
                    {
                        public System.Collections.Generic.List<chainsaw.WeaponPartsCombineDefinition> _Datas { get; set; } = [];
                    }
                    internal class WeaponPartsCombineDefinition
                    {
                        public int _ItemId { get; set; }
                        public System.Collections.Generic.List<int> _TargetItemIds { get; set; } = [];
                    }
                }
                """);
        }

        [Fact]
        public void Generate_SubObjects()
        {
            AssertCode(GameNames.RE4, "chainsaw.ItemCraftResultSetting",
                """
                namespace chainsaw
                {
                    internal class ItemCraftResultSetting
                    {
                        public int _Difficulty { get; set; }
                        public chainsaw.ItemCraftResult _Result { get; set; } = new();
                    }
                    internal class ItemCraftResult
                    {
                        public int _ItemID { get; set; }
                        public int _GeneratedNumMin { get; set; }
                        public int _GeneratedNumMax { get; set; }
                        public chainsaw.ItemCraftGenerateNumUniqueSetting _GenerateNumUniqueSetting { get; set; } = new();
                        public via.AnimationCurve _ProbabilityCurve { get; set; } = new();
                        public bool _IsEnableProbabilityCurve { get; set; }
                    }
                    internal class ItemCraftGenerateNumUniqueSetting
                    {
                        public int _ItemId { get; set; }
                        public int _GenerateNumMin { get; set; }
                        public int _Durability { get; set; }
                        public int _GenerateNum { get; set; }
                    }
                }
                """);
        }

        [Fact]
        public void Generate_Inheritance()
        {
            AssertCode(GameNames.RE4, "chainsaw.RaderChartGuiSingleSettingData",
                """
                namespace chainsaw
                {
                    internal class RaderChartGuiSingleSettingData
                    {
                        public int _ItemId { get; set; }
                        public int _ColorPresetType { get; set; }
                        public System.Collections.Generic.List<chainsaw.RaderChartGuiSingleSettingData.Setting> _Settings { get; set; } = [];
                        internal class Setting
                        {
                            public int _Category { get; set; }
                            public via.Range _Range { get; set; } = new();
                            public float _Rate { get; set; }
                            public System.Collections.Generic.List<chainsaw.StabilityEvaluationSetting> _StabilityEvaluationSettings { get; set; } = [];
                            public System.Collections.Generic.List<chainsaw.SpCategoryEvaluationSettingBase> _SpCategoryEvaluationSettings { get; set; } = [];
                        }
                    }
                    internal class StabilityEvaluationSetting
                    {
                        public int PartsItemId { get; set; }
                        public float Value { get; set; }
                    }
                    internal class SpCategoryEvaluationSettingBase
                    {
                        public float Value { get; set; }
                    }
                    internal class SpCategory00EvaluationSetting : SpCategoryEvaluationSettingBase
                    {
                        public int PartsItemId { get; set; }
                    }
                    internal class SpCategory01EvaluationSetting : SpCategoryEvaluationSettingBase
                    {
                        public int PartsItemId { get; set; }
                    }
                    internal class SpCategory02EvaluationSetting : SpCategoryEvaluationSettingBase
                    {
                        public int PartsItemId { get; set; }
                    }
                    internal class SpCategory03EvaluationSetting : SpCategoryEvaluationSettingBase
                    {
                    }
                }
                """);
        }

        [Fact]
        public void Generate_ComplexNested()
        {
            AssertCode(GameNames.RE4, "chainsaw.WeaponDetailCustomUserdata.AttackUp",
                """
                namespace chainsaw
                {
                    internal class WeaponDetailCustomUserdata
                    {
                        internal class AttackUp
                        {
                            public System.Collections.Generic.List<chainsaw.ShellBaseAttackInfo.CurveVariable> _DamageRates { get; set; } = [];
                            public System.Collections.Generic.List<chainsaw.ShellBaseAttackInfo.CurveVariable> _WinceRates { get; set; } = [];
                            public System.Collections.Generic.List<chainsaw.ShellBaseAttackInfo.CurveVariable> _BreakRates { get; set; } = [];
                            public System.Collections.Generic.List<chainsaw.ShellBaseAttackInfo.CurveVariable> _StoppingRates { get; set; } = [];
                            public System.Collections.Generic.List<float> _ExplosionRadiusScale { get; set; } = [];
                            public System.Collections.Generic.List<float> _ExplosionSensorRadiusScale { get; set; } = [];
                        }
                    }
                    internal class ShellBaseAttackInfo
                    {
                        internal class CurveVariable
                        {
                            public float _BaseValue { get; set; }
                            public via.AnimationCurve _RateCurve { get; set; } = new();
                        }
                    }
                }
                """);
        }

        [Fact]
        public void Generate_NativeFieldTypes()
        {
            var repo = new RszTypeRepository();
            var type = new RszType
            {
                Repository = repo,
                Id = 1,
                Crc = 0,
                TypeName = new RszTypeName("app.NativeFields"),
                Fields =
                [
                    new() { Name = "RangeField", Type = RszFieldType.Range },
                    new() { Name = "ColorField", Type = RszFieldType.Color },
                    new() { Name = "CapsuleField", Type = RszFieldType.Capsule },
                    new() { Name = "PositionField", Type = RszFieldType.Position },
                    new() { Name = "MatrixField", Type = RszFieldType.Mat4 },
                ],
            };
            repo.AddType(type);

            var output = new RszTypeCsharpWriter().Generate(type);

            Assert.Contains("public via.Range RangeField { get; set; } = new();", output);
            Assert.Contains("public via.Color ColorField { get; set; } = new();", output);
            Assert.Contains("public via.Capsule CapsuleField { get; set; } = new();", output);
            Assert.Contains("public via.Position PositionField { get; set; } = new();", output);
            Assert.Contains("public System.Numerics.Matrix4x4 MatrixField { get; set; }", output);
        }

        [Fact]
        public void Generate_GenericType()
        {
            AssertCode(GameNames.RE9, "app.ItemAppointSetting.AppointGimmickData",
                """
                namespace app
                {
                    internal class ItemAppointSetting
                    {
                        internal class AppointGimmickData
                        {
                            public app.ContextIDRef<app.GimmickCore> _Target { get; set; } = new();
                        }
                    }
                    internal class ContextIDRef<TContextIDHolder>
                    {
                        public System.Guid _RawContextID { get; set; }
                    }
                }
                """);
        }

        [Fact]
        public void Generate_EngineType_ReturnsEmpty()
        {
            // Engine types are not generated; this used to throw "Sequence contains no elements".
            Assert.Equal("", GenerateCode(GameNames.RE8, "via.physics.ZoneGroup"));
            Assert.Equal("", GenerateCode(GameNames.RE8, "via.physics.Colliders"));
        }

        private void AssertCode(string gameName, string typeName, string expected)
        {
            var actual = GenerateCode(gameName, typeName);
            Assert.Equal(Normalize(expected), Normalize(actual));
        }

        private string Normalize(string str)
        {
            return str.ReplaceLineEndings("\n").Trim();
        }

        private string GenerateCode(string gameName, string typeName)
        {
            var repo = _pakHelper.GetTypeRepository(gameName);
            var userData = repo.FromName(typeName)!;
            var csharpWriter = new RszTypeCsharpWriter();
            var output = csharpWriter.Generate(userData);
            return output;
        }
    }
}
