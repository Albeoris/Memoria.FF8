using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Memoria.Unity.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public readonly record struct EffectPageKey(int Page, int Palette)
{
    public static EffectPageKey FromPacket(int page, int palette) => new(page & 0x19f, palette & 0x7fff);
}
public sealed record EffectTexture(UnityTexture2D Image, float OriginY, float Height);
internal sealed record EffectPageBinding(EffectPageKey Key, string Name, bool FromArena, float OriginY, float Height);

public sealed partial class Ff9Resources
{
    private EffectPresentation? effectPresentation;
    private EffectPresentation EffectPresentation => effectPresentation ??= ReadEffectPresentation();

    private EffectPresentation ReadEffectPresentation()
    {
        using FileStream assembly = File.OpenRead(Path.Combine(data, "Managed", "Assembly-CSharp.dll"));
        using PEReader pe = new(assembly);
        return new PartyTableReader(pe).ReadEffectPresentation();
    }

    public ReadOnlySpan<int> BattleEffectAlpha => EffectPresentation.Alpha;
    public ReadOnlySpan<BattleEffectStyle> BattleEffectStyles => EffectPresentation.Styles;

    public IReadOnlyDictionary<EffectPageKey, EffectTexture>? ReadEffectTextures(int battle, int effect)
    {
        if (!EffectPresentation.Bindings.TryGetValue(effect, out EffectPageBinding[]? bindings))
        {
            return null;
        }

        Dictionary<EffectPageKey, EffectTexture> result = [];
        UnityModel? arena = null;
        Dictionary<string, UnityTexture2D> embedded = new(StringComparer.Ordinal);
        foreach (EffectPageBinding binding in bindings)
        {
            UnityTexture2D? image;
            if (binding.FromArena)
            {
                arena ??= ReadBattleBackground(battle);
                image = arena.Renderers.SelectMany(renderer => renderer.Materials).FirstOrDefault(material => material.Name == binding.Name)?.Texture;
                if (image == null)
                {
                    throw new InvalidDataException($"Missing material {binding.Name} on battle background {arena.Name}.");
                }
            }
            else if (!embedded.TryGetValue(binding.Name, out image))
            {
                UnityArchive assets = Archive(Path.Combine(data, "resources.assets"));
                image = assets.ReadTexture2D(Find(assets, binding.Name));
                embedded.Add(binding.Name, image);
            }
            result.Add(binding.Key, new EffectTexture(image, binding.OriginY, binding.Height));
        }
        return result;
    }
}

internal sealed partial class PartyTableReader
{
    private Dictionary<int, EffectPageBinding[]> ReadEffectBindings()
    {
        Dictionary<int, EffectPageBinding[]> result = [];
        foreach (MethodDefinitionHandle handle in FindType("PSXTextureMgr").GetMethods())
        {
            string name = metadata.GetString(metadata.GetMethodDefinition(handle).Name);
            if (name.StartsWith("SpEff", StringComparison.Ordinal) && int.TryParse(name.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out int id))
            {
                result.Add(id, EffectBindings(name[5..]));
            }
        }
        return result;
    }

    private EffectPageBinding[] EffectBindings(string suffix)
    {
        string textures = $"eff{suffix}Tex";
        string keys = $"eff{suffix}Key";
        Open("PSXTextureMgr", "SpEff" + suffix);
        int count = ArrayLength("Texture");
        Field(Stsfld, textures);
        if (ArrayLength("UInt32") != count)
        {
            throw Invalid();
        }
        Field(Stsfld, keys);
        EffectPageBinding[] table = new EffectPageBinding[count];
        for (int i = 0; i < table.Length; i++)
        {
            string name;
            bool arena;
            // Each entry copies a named arena material, loads a resource,
            // or refers back to a texture assigned to another page.
            Locate([(byte)Ldsfld]);
            int destination = index;
            Field(Ldsfld, textures);
            if (Number() != i)
            {
                throw Invalid();
            }
            if (Next(Ldstr))
            {
                name = Text() ?? throw Invalid();
                Token(Call);
                arena = false;
            }
            else if (Next(Ldsfld))
            {
                Field(Ldsfld, textures);
                int alias = Number();
                Expect(Ldelem_ref);
                if ((uint)alias >= i)
                {
                    throw Invalid();
                }
                name = table[alias].Name;
                arena = table[alias].FromArena;
            }
            else
            {
                int source = index;
                index = destination - 15;
                string material = Text() ?? throw Invalid();
                Method(Call, "op_Equality");
                Branch(Brfalse);
                index = source;
                Expect(Ldloc_3, Ldloc_s);
                ExpectLocal(4);
                Expect(Ldelem_ref);
                Method(Callvirt, "get_mainTexture");
                const string instance = " (Instance)";
                if (!material.EndsWith(instance, StringComparison.Ordinal))
                {
                    throw Invalid();
                }
                name = material[..^instance.Length];
                arena = true;
            }
            Expect(Stelem_ref);
            Field(Ldsfld, keys);
            if (Number() != i)
            {
                throw Invalid();
            }
            int depth = Number();
            int x = Number();
            int y = Number();
            int paletteX = Number();
            int paletteY = Number();
            Method(Call, "GenerateKey", "SFXKey");
            Expect(Stelem_i4);
            if ((uint)depth > 2 || (uint)x > 15 || (uint)y > 1 || (uint)paletteX > 63 || (uint)paletteY > 511)
            {
                throw Invalid();
            }
            EffectPageKey key = new(x | y << 4 | depth << 7, paletteX | paletteY << 6);
            table[i] = new EffectPageBinding(key, name, arena, 0, 0);
        }
        Expect(Ret);
        Open("PSXTextureMgr", "GetTexture" + suffix);
        Locate([(byte)Ldarg_0, (byte)Ldsfld]);
        Expect(Ldarg_0);
        Field(Ldsfld, keys);
        Expect(Ldloc_0, Ldelem_u4);
        Branch(Bne_un);
        Expect(Ldloc_0, Stloc_1, Ldloc_1);
        int start = Number();
        Expect(Sub, Switch);
        int length = Word();
        if ((uint)start > count || (uint)length > count - start)
        {
            throw Invalid();
        }
        for (int i = 0; i < length; i++)
        {
            if (Word() != 5)
            {
                throw Invalid();
            }
        }
        Branch(Br);
        var selected = Transform();
        var other = Transform();
        for (int i = 0; i < table.Length; i++)
        {
            var values = (uint)(i - start) < length ? selected : other;
            table[i] = table[i] with { OriginY = values.Origin, Height = values.Height };
        }
        return table;

        (float Origin, float Height) Transform()
        {
            Expect(Ldarg_1, Ldc_i4_0);
            float origin = FloatValue();
            Expect(Stelem_r4, Ldarg_1, Ldc_i4_1);
            float height = FloatValue();
            Expect(Stelem_r4);
            Branch(Br);
            if (height == 0)
            {
                throw Invalid();
            }
            return (origin, height);
        }
    }
}
