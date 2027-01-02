using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using static Memoria.Unity.Formats.UnityTypeLayout;

namespace Memoria.Unity.Formats;

/// <summary>Reconstructs stripped MonoBehaviour field layouts from metadata without loading managed assemblies.</summary>
public sealed class UnityManagedTypes
{
    private sealed record Field(string Name, string Type, bool Collection);
    private sealed record Definition(string Base, bool Serializable, string Assembly, List<Field> Fields);

    private readonly Dictionary<string, Definition> types = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UnityTypeNode> schemas = new(StringComparer.Ordinal);

    public static UnityManagedTypes Read(IEnumerable<string> paths)
    {
        UnityManagedTypes types = new();
        foreach (string path in paths)
        {
            using FileStream stream = File.OpenRead(path);
            using PEReader file = new(stream, PEStreamOptions.PrefetchMetadata);
            if (file.HasMetadata)
            {
                types.ReadAssembly(file.GetMetadataReader(), Path.GetFileName(path));
            }
        }
        return types;
    }

    private void ReadAssembly(MetadataReader reader, string assembly)
    {
        Dictionary<EntityHandle, string> names = [];
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition type = reader.GetTypeDefinition(handle);
            string name = Name(handle);
            if (name == "<Module>")
            {
                continue;
            }

            // ECMA-335 TypeAttributes.Serializable remains relevant to Unity field layout.
            Definition definition = new(Name(type.BaseType), ((int)type.Attributes & 0x2000) != 0, assembly, []);
            types.TryAdd(name, definition);
            foreach (FieldDefinitionHandle fieldHandle in type.GetFields())
            {
                FieldDefinition field = reader.GetFieldDefinition(fieldHandle);
                const FieldAttributes ignored = FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.InitOnly | (FieldAttributes)0x80;
                if ((field.Attributes & ignored) != 0 || ((field.Attributes & FieldAttributes.FieldAccessMask) != FieldAttributes.Public && !Serialized(field)))
                {
                    continue;
                }
                BlobReader signature = reader.GetBlobReader(field.Signature);
                if (signature.ReadSignatureHeader().Kind != SignatureKind.Field)
                {
                    throw new InvalidDataException("Invalid managed field signature.");
                }
                SignatureTypeCode code = signature.ReadSignatureTypeCode();
                bool collection = code == SignatureTypeCode.SZArray;
                if (code == SignatureTypeCode.GenericTypeInstance)
                {
                    if (signature.ReadSignatureTypeCode() != SignatureTypeCode.TypeHandle || Name(signature.ReadTypeHandle()) != "System.Collections.Generic.List`1" || signature.ReadCompressedInteger() != 1)
                    {
                        continue;
                    }
                    collection = true;
                }
                if (collection)
                {
                    code = signature.ReadSignatureTypeCode();
                }
                string fieldType = code == SignatureTypeCode.TypeHandle ? Name(signature.ReadTypeHandle()) : code.ToString();
                definition.Fields.Add(new Field(reader.GetString(field.Name), fieldType, collection));
            }
        }

        bool Serialized(FieldDefinition field)
        {
            foreach (CustomAttributeHandle handle in field.GetCustomAttributes())
            {
                EntityHandle ctor = reader.GetCustomAttribute(handle).Constructor;
                EntityHandle declaringType = ctor.Kind switch
                {
                    HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)ctor).Parent,
                    HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType(),
                    _ => default
                };
                if (Name(declaringType) == "UnityEngine.SerializeField")
                {
                    return true;
                }
            }
            return false;
        }

        string Name(EntityHandle handle, int depth = 0)
        {
            if (depth > 64)
            {
                throw new InvalidDataException("Invalid managed type nesting.");
            }
            if (handle.Kind == HandleKind.TypeSpecification)
            {
                BlobReader signature = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                if (signature.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance && signature.ReadSignatureTypeCode() == SignatureTypeCode.TypeHandle)
                {
                    return Name(signature.ReadTypeHandle(), depth + 1);
                }
            }
            if (handle.IsNil || handle.Kind is not (HandleKind.TypeDefinition or HandleKind.TypeReference))
            {
                return string.Empty;
            }
            if (names.TryGetValue(handle, out string? cached))
            {
                return cached;
            }
            string name;
            string ns;
            EntityHandle parent;
            if (handle.Kind == HandleKind.TypeDefinition)
            {
                TypeDefinition definition = reader.GetTypeDefinition((TypeDefinitionHandle)handle);
                name = reader.GetString(definition.Name);
                ns = reader.GetString(definition.Namespace);
                parent = definition.GetDeclaringType();
            }
            else
            {
                TypeReference reference = reader.GetTypeReference((TypeReferenceHandle)handle);
                name = reader.GetString(reference.Name);
                ns = reader.GetString(reference.Namespace);
                parent = reference.ResolutionScope;
            }
            string outer = Name(parent, depth + 1);
            string full = outer.Length != 0 ? outer + "+" + name : ns.Length != 0 ? ns + "." + name : name;
            names.Add(handle, full);
            return full;
        }
    }

    public UnityTypeNode Schema(UnityMonoScript script, bool emptyBody = false)
    {
        string type = script.Namespace.Length != 0 ? script.Namespace + "." + script.ClassName : script.ClassName;
        if (!types.TryGetValue(type, out Definition? definition) || !string.Equals(definition.Assembly, script.AssemblyName, StringComparison.OrdinalIgnoreCase))
        {
            if (emptyBody)
            {
                return Group(type, "Base", Header());
            }
            throw new NotSupportedException($"Missing managed metadata for {script.AssemblyName} {type}.");
        }
        if (!schemas.TryGetValue(type, out UnityTypeNode? schema))
        {
            List<UnityTypeNode> children = Header();
            children.AddRange(Fields(type, 0));
            schema = Group(type, "Base", children);
            schemas.Add(type, schema);
        }
        return schema;
    }

    private static List<UnityTypeNode> Header()
    {
        return [
            Pointer("GameObject", "m_GameObject"),
            Leaf("UInt8", "m_Enabled", 1, true),
            Pointer("MonoScript", "m_Script"),
            StringNode("m_Name")
        ];
    }

    private static UnityTypeNode GuiStyle(string name)
    {
        List<UnityTypeNode> fields = [StringNode("m_Name")];
        foreach (string state in new[] { "Normal", "Hover", "Active", "Focused", "OnNormal", "OnHover", "OnActive", "OnFocused" })
        {
            fields.Add(Group("GUIStyleState", "m_" + state, [Pointer("Texture2D", "m_Background"), Leaf("ColorRGBA", "m_TextColor", 16)]));
        }
        foreach (string rect in new[] { "Border", "Padding", "Margin", "Overflow" })
        {
            fields.Add(Leaf("RectOffset", "m_" + rect, 16));
        }
        fields.AddRange([
            Pointer("Font", "m_Font"),
            Leaf("int", "m_FontSize", 4),
            Leaf("int", "m_FontStyle", 4),
            Leaf("int", "m_Alignment", 4),
            Leaf("bool", "m_WordWrap", 1),
            Leaf("bool", "m_RichText", 1, true),
            Leaf("int", "m_TextClipping", 4),
            Leaf("int", "m_ImagePosition", 4),
            Leaf("Vector2f", "m_ContentOffset", 8),
            Leaf("float", "m_FixedWidth", 4),
            Leaf("float", "m_FixedHeight", 4),
            Leaf("bool", "m_StretchWidth", 1),
            Leaf("bool", "m_StretchHeight", 1, true)
        ]);
        return Group("GUIStyle", name, fields);
    }

    private IEnumerable<Definition> Bases(string type)
    {
        int depth = 0;
        while (types.TryGetValue(type, out Definition? definition))
        {
            if (++depth > 64)
            {
                throw new InvalidDataException("Invalid managed class inheritance.");
            }
            yield return definition;
            type = definition.Base;
        }
    }

    private IEnumerable<UnityTypeNode> Fields(string type, int depth)
    {
        foreach (Definition definition in Bases(type).Reverse())
        {
            foreach (Field field in definition.Fields)
            {
                UnityTypeNode? node = Node(field.Type, field.Collection ? "data" : field.Name, field.Collection, depth);
                if (node != null)
                {
                    yield return field.Collection ? Collection("vector", field.Name, node) : node;
                }
            }
        }
    }

    private UnityTypeNode? Node(string type, string name, bool element, int depth)
    {
        switch (type)
        {
            case "Boolean":
            case "Byte":
            case "SByte":
                return Leaf(type, name, 1, !element);
            case "Int16":
            case "UInt16":
            case "Char":
                return Leaf(type, name, 2, !element);
            case "Int32":
            case "UInt32":
            case "Single":
            case "UnityEngine.LayerMask":
            case "UnityEngine.Color32":
                return Leaf(type, name, 4);
            case "Int64":
            case "UInt64":
            case "Double":
                return Leaf(type, name, 8);
            case "String":
                return StringNode(name);
            case "UnityEngine.Vector2":
                return Leaf(type, name, 8);
            case "UnityEngine.Vector3":
                return Leaf(type, name, 12);
            case "UnityEngine.Color":
            case "UnityEngine.Vector4":
            case "UnityEngine.Quaternion":
            case "UnityEngine.Rect":
                return Leaf(type, name, 16);
            case "UnityEngine.Bounds":
                return Leaf(type, name, 24);
            case "UnityEngine.Matrix4x4":
                return Leaf(type, name, 64);
            case "UnityEngine.GUIStyle":
                return GuiStyle(name);
            case "UnityEngine.AnimationCurve":
                return Group(type, name, [Collection("vector", "m_Curve", Leaf("Keyframe", "data", 16)), Leaf("int", "m_PreInfinity", 4), Leaf("int", "m_PostInfinity", 4)]);
        }

        if (!types.TryGetValue(type, out Definition? definition))
        {
            return null;
        }
        if (definition.Base == "System.Enum")
        {
            return Leaf(type, name, 4);
        }
        if (type == "UnityEngine.Object" || Bases(type).Any(d => d.Base == "UnityEngine.Object"))
        {
            return Pointer(type, name);
        }
        if (!definition.Serializable || depth >= 7)
        {
            return null;
        }

        List<UnityTypeNode> fields = Fields(type, depth + 1).ToList();
        return fields.Count == 0 ? null : Group(type, name, fields);
    }
}
