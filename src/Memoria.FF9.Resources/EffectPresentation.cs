using System.Numerics;
using System.Reflection.Metadata;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public readonly record struct EffectScreenPage(EffectPageKey Key, Vector2 Origin, Vector2 Size);

public readonly record struct BattleEffectStyle(float Intensity, float Threshold, bool AddFirst, int SubtractOrder)
{
    public EffectScreenPage? Screen { get; init; }
}

internal sealed record EffectPresentation(BattleEffectStyle[] Styles, int[] Alpha, Dictionary<int, EffectPageBinding[]> Bindings);

internal sealed partial class PartyTableReader
{
    internal EffectPresentation ReadEffectPresentation()
    {
        Open("SFXMesh");
        int[] alpha = Values();
        Field(Stsfld, "abrAlphaData");
        if (alpha.Length != 4)
        {
            throw Invalid();
        }

        // Named flag constants are added into a sparse array in the player.
        Open("SFX");
        Locate([(byte)Ldc_i4_1, (byte)Stsfld]);
        Dictionary<EntityHandle, int> flags = [];
        while (true)
        {
            int position = index;
            int value = Number();
            if (Next(Newarr))
            {
                index = position;
                break;
            }
            flags.Add(Token(Stsfld), value);
        }
        int[] parameters = new int[ArrayLength("Int32")];
        while (Next(Dup))
        {
            Expect(Dup);
            int effect = Number();
            if ((uint)effect >= parameters.Length)
            {
                throw Invalid();
            }
            int value = Flag();
            while (Next(Ldsfld))
            {
                value = unchecked(value + Flag());
                Expect(Add);
            }
            Expect(Stelem_i4);
            parameters[effect] = value;
        }
        Field(Stsfld, "playParam");
        int subtract = InitialValue("subOrder", "defaultSubOrder");
        int intensity = InitialValue("colIntensity", "defaultColIntensity");
        if ((uint)subtract > 2 || (uint)intensity > 2)
        {
            throw Invalid();
        }

        BattleEffectStyle[] styles = new BattleEffectStyle[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
        {
            int value = parameters[i];
            int order = value & 3;
            int color = value >> 2 & 3;
            float strength = 1 + 0.5f * (color == 0 ? intensity : color - 1);
            styles[i] = new BattleEffectStyle(strength, (value & (1 << 29)) != 0 ? 0.05f : 0.0295f, (value & (1 << 28)) != 0, order == 0 ? subtract : order - 1);
        }
        ReadScreenPage(styles);
        return new EffectPresentation(styles, alpha, ReadEffectBindings());

        int Flag() => flags.TryGetValue(Token(Ldsfld), out int value) ? value : throw Invalid();

        int InitialValue(string current, string fallback)
        {
            Expect(Ldc_i4_0);
            Field(Stsfld, current);
            int value = Number();
            Field(Stsfld, fallback);
            return value;
        }
    }

    private void ReadScreenPage(BattleEffectStyle[] styles)
    {
        Open("SFXMesh", "GetTexture");
        LocateField(Ldsfld, "isCreateGenTexture", "PSXTextureMgr");
        LocateField(Ldsfld, "currentEffectID", "SFX");
        int effect = Number();
        Branch(Bne_un);
        Expect(Ldloc_0);
        int texture = Number();
        Branch(Bne_un);
        Vector2 origin = new(Component(), Component());
        Vector2 size = new(Component(), Component());
        Field(Ldsfld, "blurTexture");
        Expect(Ret);
        if ((uint)effect >= styles.Length || (texture & 0x8000) == 0 || size.X <= 0 || size.Y <= 0)
        {
            throw Invalid();
        }
        int page = (texture >> 16 & 31) | (texture >> 21 & 3) << 7;
        EffectPageKey key = new(page, texture & 0x7fff);
        styles[effect] = styles[effect] with { Screen = new EffectScreenPage(key, origin, size) };

        float Component()
        {
            Expect(Ldarg_0);
            Field(Ldflda, "constTexParam");
            float value = FloatValue();
            Token(Stfld);
            return value;
        }
    }
}
