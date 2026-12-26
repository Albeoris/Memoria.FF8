using System.Numerics;
using System.Reflection.Metadata;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed record BattleStatusLighting(IReadOnlyList<KeyValuePair<uint, Vector3>> Overrides, Vector3 Shell, Vector3 Protect, IReadOnlyList<Vector3> Trance);

internal sealed partial class PartyTableReader
{
    internal BattleStatusLighting ReadStatusLighting()
    {
        Open("btl_stat", "SetStatusPolyColor");
        Method(Call, "nf_GetBbgInfoPtr");
        Expect(Stloc_0);
        if (ArrayLength("Int16") != 3)
        {
            throw Invalid();
        }
        Expect(Stloc_1);
        if (ArrayLength("Int16") != 3)
        {
            throw Invalid();
        }
        Expect(Stloc_2);
        for (int channel = 0; channel < 3; channel++)
        {
            Expect(Ldloc_2);
            CheckChannel(channel);
            Expect(Ldloc_0);
            Field(Ldfld, ChannelField(channel));
            Expect(Stelem_i2);
        }

        // Preserve the installed priority when several colour-changing statuses coexist.
        List<KeyValuePair<uint, Vector3>> overrides = [];
        while (Next(Ldarg_0))
        {
            Expect(Ldarg_0);
            uint mask = (uint)Number();
            Method(Call, "checkCurStat");
            Expect(Brfalse);
            int next = Word() + index;
            Vector3 tint = default;
            for (int channel = 0; channel < 3; channel++)
            {
                Expect(Ldloc_1);
                CheckChannel(channel);
                tint[channel] = -Number();
                Expect(Stelem_i2);
            }
            Expect(Br);
            Word();
            if (index != next)
            {
                throw Invalid();
            }
            overrides.Add(new(mask, tint));
        }
        if (overrides.Count == 0)
        {
            throw Invalid();
        }

        Open("btl_stat", "SetStatusVfx");
        // Both protective pulses use the same local RGB structure and three signed offsets.
        int pulses = code.AsSpan().IndexOf([(byte)Ldloc_s, (byte)6, (byte)Ldfld]);
        if (pulses < 0)
        {
            throw Invalid();
        }
        index = pulses;
        Vector3 shell = Pulse();
        Expect(Br);
        Word();
        Vector3 protect = Pulse();

        int table = code.AsSpan(index).IndexOf([(byte)Ldc_i4_8, (byte)Newarr]);
        if (table < 0)
        {
            throw Invalid();
        }
        index += table;
        Vector3[] trance = Rows(null, () =>
        {
            int[] rgb = Values();
            if (rgb.Length != 3)
            {
                throw Invalid();
            }
            return new Vector3(rgb[0], rgb[1], rgb[2]);
        }, constructed: false);

        return new BattleStatusLighting(overrides.AsReadOnly(), shell, protect, Array.AsReadOnly(trance));

        Vector3 Pulse()
        {
            Vector3 result = default;
            for (int channel = 0; channel < 3; channel++)
            {
                Expect(Ldloc_s);
                ExpectLocal(6);
                Field(Ldfld, ChannelField(channel));
                result[channel] = -Number();
                Expect(Sub, Conv_i2, (ILOpCode)((int)Stloc_1 + channel));
            }
            return result;
        }

        void CheckChannel(int channel)
        {
            if (Number() != channel)
            {
                throw Invalid();
            }
        }

        static string ChannelField(int channel) => "chr_" + "rgb"[channel];
    }
}
