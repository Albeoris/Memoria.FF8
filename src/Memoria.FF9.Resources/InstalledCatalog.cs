using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Memoria.FF9.Resources;

/// <summary>Reads literal catalog initializers from the selected PC release without loading the assembly into the runtime.</summary>
public sealed record InstalledCatalog(IReadOnlyDictionary<int, string> Events, IReadOnlyDictionary<int, string> Backgrounds, IReadOnlyDictionary<int, int> Locations, IReadOnlyDictionary<int, string> Messages, IReadOnlyDictionary<int, string> Animations, IReadOnlyDictionary<int, string> Movies)
{
    public IReadOnlyDictionary<(int Field, bool Player), int?> PositionCopies { get; private init; } = null!;
    public IReadOnlyDictionary<int, int?> FullSteps { get; private init; } = null!;
    public IReadOnlyDictionary<int, int> RegionSpeakers { get; private init; } = new Dictionary<int, int>();
    public FieldExpressionGuard ExpressionGuard { get; private init; } = null!;
    public EndingSequence Ending { get; private init; } = null!;
    public MovieSoundNames MovieSounds { get; private init; } = null!;
    public BattleModelCatalog BattleModels { get; private init; } = null!;
    public GeometryCatalog Geometry { get; private init; } = null!;
    public IReadOnlyList<string> CharacterNames { get; private init; } = [];
    public IReadOnlyList<string> Portraits { get; private init; } = [];
    public IReadOnlyList<int> PartyStatusIcons { get; private init; } = [];
    public IReadOnlyDictionary<int, int> BattleDebuffIcons { get; private init; } = new Dictionary<int, int>();
    public IReadOnlyDictionary<int, int> BattleBuffIcons { get; private init; } = new Dictionary<int, int>();
    public IReadOnlyDictionary<int, string> Icons { get; private init; } = new Dictionary<int, string>();
    public IReadOnlyDictionary<int, string> TutorialIcons { get; private init; } = new Dictionary<int, string>();
    public IReadOnlyDictionary<string, string> JoystickIcons { get; private init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> LocalizedIcons { get; private init; } = new Dictionary<string, string>();

    public static InstalledCatalog Read(Stream stream, string language = "US")
    {
        using PEReader pe = new(stream, PEStreamOptions.LeaveOpen);
        MetadataReader metadata = pe.GetMetadataReader();
        Initializer events = new(pe, metadata, "FF9DBAll");
        Initializer fields = new(pe, metadata, "EventEngineUtils");
        Initializer movies = new(pe, metadata, "MBG");
        Initializer battle = new(pe, metadata, "FF9BattleDB");
        Initializer models = new(pe, metadata, "ModelFactory");
        Initializer interfaceData = new(pe, metadata, "FF9UIDataTool", "Assets.Sources.Scripts.UI.Common");
        Initializer battleHud = new(pe, metadata, "BattleHUD");
        PartyTableReader party = new(pe);
        Dictionary<int, string> icons = interfaceData.Strings("IconSpriteName");
        party.Open("FF9UIDataTool", afterField: "activeBitmapNewIconList");
        int[] statusIcons = party.Values("Int32");
        party.Field(ILOpCode.Stsfld, "status_id");
        if (statusIcons.Length is 0 or > 8 || statusIcons.Any(id => !icons.ContainsKey(id)))
        {
            throw new InvalidDataException("Invalid party status icon table.");
        }
        GeometryCatalog geometry = new(battle.Strings("GEO"), models.Names("upscaleTable"), models.Names("revertUpscaleTable"), party);
        return new InstalledCatalog(events.Strings("EventDB"), fields.Strings("eventIDToFBGID"), fields.Numbers("eventIDToMESID"), events.Strings("MesDB"), events.Strings("AnimationDB"), movies.MovieTable())
        {
            Geometry = geometry,
            RegionSpeakers = fields.Numbers("QuadTalkableData"),
            Ending = party.ReadEnding(),
            MovieSounds = party.ReadMovieSounds(language),
            BattleModels = new BattleModelCatalog(pe, battle.Names("MapModel"), geometry, battle.Strings("Animation"), models.NamedNumbers("defaultWeaponTable"), models.NamedNumbers("defaultWeaponBoneTable")),
            CharacterNames = party.CharacterNames(language),
            Portraits = party.Portraits(),
            PartyStatusIcons = statusIcons,
            BattleDebuffIcons = battleHud.Numbers("BadIconDict"),
            BattleBuffIcons = battleHud.Numbers("GoodIconDict"),
            Icons = icons,
            TutorialIcons = interfaceData.Strings("TutorialIconSpriteName"),
            JoystickIcons = interfaceData.Names("buttonSpriteNameJoystick"),
            LocalizedIcons = interfaceData.Names("iconLocalizeList"),
            ExpressionGuard = party.ReadFieldExpressionGuard(),
            FullSteps = party.ReadFullSteps(),
            PositionCopies = party.ReadPositionCopies()
        };
    }

    private sealed class Initializer
    {
        private readonly MetadataReader metadata;
        private readonly TypeDefinition type;
        private readonly byte[] code;

        public Initializer(PEReader pe, MetadataReader metadata, string name, string typeNamespace = "")
        {
            this.metadata = metadata;
            foreach (TypeDefinitionHandle handle in metadata.TypeDefinitions)
            {
                TypeDefinition candidate = metadata.GetTypeDefinition(handle);
                if (!metadata.StringComparer.Equals(candidate.Name, name) || !metadata.StringComparer.Equals(candidate.Namespace, typeNamespace))
                {
                    continue;
                }

                type = candidate;
                foreach (MethodDefinitionHandle method in type.GetMethods())
                {
                    MethodDefinition definition = metadata.GetMethodDefinition(method);
                    if (metadata.StringComparer.Equals(definition.Name, ".cctor"))
                    {
                        code = pe.GetMethodBody(definition.RelativeVirtualAddress).GetILBytes() ?? throw new InvalidDataException("Missing catalog initializer body.");
                        return;
                    }
                }
            }

            throw new InvalidDataException($"Missing game catalog initializer for {name}.");
        }

        public Dictionary<int, string> Strings(string name)
        {
            return Read<int, string>(name, IntegerLiteral, StringLiteral);
        }

        public Dictionary<string, string> Names(string name)
        {
            return Read<string, string>(name, StringLiteral, StringLiteral);
        }

        public Dictionary<string, int> NamedNumbers(string name)
        {
            return Read<string, int>(name, StringLiteral, IntegerLiteral);
        }

        private static int IntegerLiteral(MetadataReader metadata, ref ReadOnlySpan<byte> data) => Integer(ref data);

        private static string StringLiteral(MetadataReader metadata, ref ReadOnlySpan<byte> data)
        {
            Expect(ref data, 0x72);
            int token = Word(ref data);
            if (token >>> 24 != 0x70)
            {
                throw new InvalidDataException("Invalid string literal in the installation catalog.");
            }
            return metadata.GetUserString(MetadataTokens.UserStringHandle(token & 0x00ffffff));
        }

        public Dictionary<int, string> MovieTable()
        {
            ReadOnlySpan<byte> data = code;
            Dictionary<int, string> table = [];
            int discs = ArraySize(ref data);
            for (int disc = 0; disc < discs; disc++)
            {
                ArrayIndex(ref data, disc);
                int count = ArraySize(ref data);
                for (int index = 0; index < count; index++)
                {
                    ArrayIndex(ref data, index);
                    Expect(ref data, 0x8f);
                    int element = Word(ref data);
                    string name = StringLiteral(metadata, ref data);
                    Integer(ref data);
                    Integer(ref data);
                    Expect(ref data, 0x73);
                    Word(ref data);
                    Expect(ref data, 0x81);
                    if (Word(ref data) != element)
                    {
                        throw new InvalidDataException("Inconsistent movie descriptor type.");
                    }
                    table.Add(disc << 8 | index, name);
                }
                Expect(ref data, 0xa2);
            }
            Expect(ref data, 0x80);
            EntityHandle target = MetadataTokens.EntityHandle(Word(ref data));
            if (target.Kind != HandleKind.FieldDefinition || !metadata.StringComparer.Equals(metadata.GetFieldDefinition((FieldDefinitionHandle)target).Name, "MBGDiscTable"))
            {
                throw new InvalidDataException("Missing movie disc table.");
            }
            return table;
        }

        private static int ArraySize(ref ReadOnlySpan<byte> data)
        {
            int count = Integer(ref data);
            if (count is < 1 or > 256)
            {
                throw new InvalidDataException("Invalid disc or movie count.");
            }
            Expect(ref data, 0x8d);
            Word(ref data);
            return count;
        }

        private static void ArrayIndex(ref ReadOnlySpan<byte> data, int index)
        {
            Expect(ref data, 0x25);
            if (Integer(ref data) != index)
            {
                throw new InvalidDataException("Invalid disc or movie index.");
            }
        }

        public Dictionary<int, int> Numbers(string name)
        {
            return Read<int, int>(name, IntegerLiteral, IntegerLiteral);
        }

        private delegate T Literal<T>(MetadataReader reader, ref ReadOnlySpan<byte> data);

        private Dictionary<TKey, T> Read<TKey, T>(string name, Literal<TKey> readKey, Literal<T> read) where TKey : notnull
        {
            FieldDefinitionHandle field = type.GetFields().SingleOrDefault(handle => metadata.StringComparer.Equals(metadata.GetFieldDefinition(handle).Name, name));
            if (field.IsNil)
            {
                throw new InvalidDataException($"Missing installation catalog {name}.");
            }

            // The Mono compiler emits newobj, stloc.n, a sequence of literal Add calls and ldloc.n, stsfld.
            // Match the target field and validate the entire initializer, including the local and member tokens.
            Span<byte> target = stackalloc byte[5];
            target[0] = 0x80;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(target[1..], MetadataTokens.GetToken(field));
            int end = code.AsSpan().IndexOf(target);
            if (end < 7 || code[end - 1] is < 0x06 or > 0x09)
            {
                throw new InvalidDataException($"Unsupported installation catalog layout for {name}.");
            }
            byte load = code[end - 1];
            for (int start = end - 7; start >= 0; start--)
            {
                if (code[start] != 0x73 || code[start + 5] != load + 4 || code[start + 6] != load)
                {
                    continue;
                }

                ReadOnlySpan<byte> data = code.AsSpan(start + 1, end - start - 2);
                ExpectMember(ref data, ".ctor");
                data = data[1..];
                Dictionary<TKey, T> values = [];
                while (!data.IsEmpty)
                {
                    Expect(ref data, load);
                    TKey key = readKey(metadata, ref data);
                    T value = read(metadata, ref data);
                    Expect(ref data, 0x6f);
                    ExpectMember(ref data, "Add");
                    if (!values.TryAdd(key, value))
                    {
                        throw new InvalidDataException($"Duplicate key {key} in installation catalog {name}.");
                    }
                }
                if (values.Count != 0)
                {
                    return values;
                }
            }
            throw new InvalidDataException($"Unsupported literal sequence for installation catalog {name}.");
        }

        private void ExpectMember(ref ReadOnlySpan<byte> data, string name)
        {
            EntityHandle handle = MetadataTokens.EntityHandle(Word(ref data));
            if (handle.Kind != HandleKind.MemberReference || !metadata.StringComparer.Equals(metadata.GetMemberReference((MemberReferenceHandle)handle).Name, name))
            {
                throw new InvalidDataException($"Expected dictionary member {name} in the installation catalog.");
            }
        }

        private static int Integer(ref ReadOnlySpan<byte> data)
        {
            byte opcode = Next(ref data);
            return opcode switch
            {
                >= 0x15 and <= 0x1e => opcode - 0x16,
                0x1f => (sbyte)Next(ref data),
                0x20 => Word(ref data),
                _ => throw new InvalidDataException($"Expected an integer literal, found 0x{opcode:X2}.")
            };
        }

        private static void Expect(ref ReadOnlySpan<byte> data, byte expected)
        {
            if (Next(ref data) != expected)
            {
                throw new InvalidDataException($"Expected catalog instruction 0x{expected:X2}.");
            }
        }

        private static int Word(ref ReadOnlySpan<byte> data)
        {
            if (!System.Buffers.Binary.BinaryPrimitives.TryReadInt32LittleEndian(data, out int value))
            {
                throw new InvalidDataException("Truncated catalog token.");
            }
            data = data[4..];
            return value;
        }

        private static byte Next(ref ReadOnlySpan<byte> data)
        {
            if (data.IsEmpty)
            {
                throw new InvalidDataException("Truncated catalog initializer.");
            }
            byte value = data[0];
            data = data[1..];
            return value;
        }
    }
}
