using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace IntelOrca.Biohazard.REE.Rsz
{
    /// <summary>
    /// Creates C# code that a RSZ instance can deserialize into.
    /// </summary>
    public class RszTypeCsharpWriter
    {
        public bool GenerateEnums { get; set; }

        public string Generate(RszType rszType) => Generate([rszType]);

        public string Generate(RszType[] rszTypes)
        {
            if (rszTypes.Length == 0)
                return "";
            if (rszTypes.Select(x => x.Repository).Distinct().Count() != 1)
                throw new ArgumentException("All types must be from the same repository.");

            var writer = new CsharpWriter();

            // Collate types
            var impl = new HashSet<RszType>();
            var allTypes = rszTypes.SelectMany(x => FindTypes([], impl, x)).Distinct().ToArray();

            // Engine types (via.*, System.*) are not generated, so there may be nothing to write.
            if (allTypes.Length == 0)
                return "";

            var repo = allTypes.First().Repository;
            foreach (var g in allTypes.GroupBy(x => x.Namespace))
            {
                if (repo.FromName(g.Key) != null)
                    continue;

                writer.BeginNamespaceBlock(g.Key);
                foreach (var t in g)
                {
                    if (t.IsEnum)
                    {
                        if (GenerateEnums)
                        {
                            writer.BeginEnumBlock(t.NameWithoutNamespace);
                            writer.EndBlock();
                        }
                    }
                    else if (t.DeclaringType == null)
                    {
                        WriteType(t);
                    }
                }
                writer.EndBlock();
            }

            return writer.ToString();

            void WriteType(RszType t)
            {
                if (t.Name.Contains("[]"))
                    return;

                // Skip concrete closed generic types; generate classes for open generic definitions
                if (t.TypeName.IsGeneric)
                    return;

                string className;
                if (t.TypeName.IsGenericDefinition)
                {
                    var simpleName = GetSimpleClassName(t);
                    var paramNames = t.TypeName.GenericParameterNames;
                    className = $"{simpleName}<{string.Join(", ", paramNames)}>";
                }
                else
                {
                    className = t.NameWithoutNamespace;
                }

                string? parentName = null;
                RszType? parent = null;
                if (t.Parent != null && allTypes.Contains(t.Parent))
                {
                    if (!t.TypeName.IsGenericDefinition || !TypesWouldClash(t, t.Parent))
                    {
                        parent = t.Parent;
                        parentName = t.Parent.Namespace == t.Namespace
                            ? t.Parent.NameWithoutNamespace
                            : t.Parent.Name;
                    }
                }

                writer.BeginClassBlock(className, parentName);
                if (impl.Contains(t))
                {
                    foreach (var f in t.Fields)
                    {
                        if (parent != null && t.IsFieldInherited(f.Name))
                            continue;

                        var fieldType = GetFieldTypeName(f);
                        if (f.IsArray)
                        {
                            writer.Property($"System.Collections.Generic.List<{fieldType}>", f.Name, "[]");
                        }
                        else
                        {
                            writer.Property(fieldType, f.Name, GetInitializer(f));
                        }
                    }
                }

                var nestedTypes = t.Repository.GetNestedTypes(t);
                foreach (var nestedType in nestedTypes)
                {
                    if (allTypes.Contains(nestedType))
                    {
                        WriteType(nestedType);
                    }
                }

                writer.EndBlock();
            }
        }

        private string? GetInitializer(RszTypeField f)
        {
            if (f.Type == RszFieldType.String)
                return "\"\"";

            if (f.ObjectType is RszType rszType)
            {
                if (rszType.IsEnum)
                {
                    return null;
                }
                else if (rszType.Name.StartsWith("System."))
                {
                    return null;
                }
            }

            return "new()";
        }

        private string GetFieldTypeName(RszTypeField field)
        {
            var objectType = field.ObjectType;
            if (!GenerateEnums)
            {
                if (objectType?.IsEnum == true)
                {
                    objectType = objectType.Fields[0].ObjectType;
                }
            }

            var typeName = field.Type switch
            {
                RszFieldType.Bool => "bool",
                RszFieldType.S8 => "sbyte",
                RszFieldType.U8 => "byte",
                RszFieldType.S16 => "short",
                RszFieldType.U16 => "ushort",
                RszFieldType.S32 => "int",
                RszFieldType.U32 => "uint",
                RszFieldType.S64 => "long",
                RszFieldType.U64 => "ulong",
                RszFieldType.F32 => "float",
                RszFieldType.F64 => "double",
                RszFieldType.Vec2 => "System.Numerics.Vector2",
                RszFieldType.Vec3 => "System.Numerics.Vector3",
                RszFieldType.Vec4 => "System.Numerics.Vector4",
                RszFieldType.Mat4 => "System.Numerics.Matrix4x4",
                RszFieldType.Quaternion => "System.Numerics.Quaternion",
                RszFieldType.Guid or RszFieldType.GameObjectRef => "System.Guid",
                RszFieldType.Uint2 => "via.Uint2",
                RszFieldType.Uint3 => "via.Uint3",
                RszFieldType.Uint4 => "via.Uint4",
                RszFieldType.Int2 => "via.Int2",
                RszFieldType.Int3 => "via.Int3",
                RszFieldType.Int4 => "via.Int4",
                RszFieldType.Color => "via.Color",
                RszFieldType.AABB => "via.AABB",
                RszFieldType.Capsule => "via.Capsule",
                RszFieldType.TaperedCapsule => "via.TaperedCapsule",
                RszFieldType.Cone => "via.Cone",
                RszFieldType.Line => "via.Line",
                RszFieldType.LineSegment => "via.LineSegment",
                RszFieldType.OBB => "via.OBB",
                RszFieldType.Plane => "via.Plane",
                RszFieldType.PlaneXZ => "via.PlaneXZ",
                RszFieldType.Point => "via.Point",
                RszFieldType.Range => "via.Range",
                RszFieldType.RangeI => "via.RangeI",
                RszFieldType.Ray => "via.Ray",
                RszFieldType.RayY => "via.RayY",
                RszFieldType.Segment => "via.Segment",
                RszFieldType.Size => "via.Size",
                RszFieldType.Sphere => "via.Sphere",
                RszFieldType.Triangle => "via.Triangle",
                RszFieldType.Cylinder => "via.Cylinder",
                RszFieldType.Ellipsoid => "via.Ellipsoid",
                RszFieldType.Area => "via.Area",
                RszFieldType.Torus => "via.Torus",
                RszFieldType.Rect => "via.Rect",
                RszFieldType.Rect3D => "via.Rect3D",
                RszFieldType.Frustum => "via.Frustum",
                RszFieldType.KeyFrame => "via.KeyFrame",
                RszFieldType.Sfix => "via.sfix",
                RszFieldType.Sfix2 => "via.Sfix2",
                RszFieldType.Sfix3 => "via.Sfix3",
                RszFieldType.Sfix4 => "via.Sfix4",
                RszFieldType.Position => "via.Position",
                RszFieldType.String => "string",
                RszFieldType.UserData => "RszUserDataNode",
                RszFieldType.Resource => "RszResourceNode",
                _ => null
            };
            if (typeName != null)
                return typeName;

            if (objectType?.TypeName.IsGeneric == true)
                return GetGenericFieldTypeName(objectType);
            return objectType?.Name ?? "object";
        }

        private string GetGenericFieldTypeName(RszType type)
        {
            var defName = type.TypeName.GenericTypeDefinitionName;
            var backtickIdx = defName.IndexOf('`');
            var simpleName = backtickIdx == -1 ? defName : defName[..backtickIdx];

            var typeArgs = type.TypeName.TypeArguments;
            var argStrings = new string[typeArgs.Length];
            for (var i = 0; i < typeArgs.Length; i++)
            {
                argStrings[i] = typeArgs[i].FullName;
            }

            return $"{simpleName}<{string.Join(", ", argStrings)}>";
        }

        private List<RszType> FindTypes(List<RszType> decl, HashSet<RszType> impl, RszType type)
        {
            if (type.Name.StartsWith("System."))
                return decl;

            if (type.Name.StartsWith("via."))
                return decl;

            if (type.IsEnum && !GenerateEnums)
                return decl;

            if (decl.Contains(type))
                return decl;

            var definingType = type.DeclaringType;
            if (definingType != null && !decl.Contains(definingType))
            {
                if (!decl.Contains(type))
                {
                    decl.Add(definingType);
                }
            }

            decl.Add(type);
            impl.Add(type);

            // Include sub classes
            foreach (var subType in type.Children.OrderBy(x => x.Name))
            {
                decl.Add(subType);
                impl.Add(subType);
            }

            foreach (var f in type.Fields)
            {
                if (f.ObjectType != null)
                {
                    FindTypes(decl, impl, f.ObjectType);

                    if (f.ObjectType.TypeName.IsGeneric)
                    {
                        var defName = f.ObjectType.TypeName.GenericTypeDefinitionName;
                        var defType = f.ObjectType.Repository.FromName(defName);
                        if (defType == null)
                        {
                            defType = f.ObjectType.Repository.Types.FirstOrDefault(t =>
                                t.TypeName.IsGenericDefinition &&
                                t.TypeName.GenericTypeDefinitionName == defName);
                        }
                        if (defType != null && !decl.Contains(defType))
                        {
                            FindTypes(decl, impl, defType);
                        }
                    }
                }
            }
            return decl;
        }

        private static string GetSimpleClassName(RszType t)
        {
            var name = t.NameWithoutNamespace;
            var backtickIdx = name.IndexOf('`');
            return backtickIdx == -1 ? name : name[..backtickIdx];
        }

        private static bool TypesWouldClash(RszType a, RszType b)
        {
            return GetSimpleClassName(a) == GetSimpleClassName(b);
        }

        private class CsharpWriter
        {
            private StringBuilder _sb = new StringBuilder();
            private int _indent;

            public void AppendLine(string line)
            {
                _sb.Append(new string(' ', _indent * 4));
                _sb.Append(line);
                _sb.AppendLine();
            }

            public void BeginNamespaceBlock(string ns)
            {
                AppendLine($"namespace {ns}");
                AppendLine("{");
                Indent();
            }

            public void BeginEnumBlock(string name)
            {
                AppendLine($"internal enum {name}");
                AppendLine("{");
                Indent();
            }

            public void BeginClassBlock(string name, string? parentName)
            {
                var inhertiance = "";
                if (parentName != null)
                    inhertiance = $" : {parentName}";
                else
                    inhertiance = "";

                AppendLine($"internal class {name}{inhertiance}");
                AppendLine("{");
                Indent();
            }

            public void Property(string type, string name, string? initializer)
            {
                if (initializer == null)
                    AppendLine($"public {type} {name} {{ get; set; }}");
                else
                    AppendLine($"public {type} {name} {{ get; set; }} = {initializer};");
            }

            public void EndBlock()
            {
                Outdent();
                AppendLine("}");
            }

            public void Indent()
            {
                _indent++;
            }

            public void Outdent()
            {
                _indent--;
            }

            public override string ToString() => _sb.ToString();
        }
    }
}
