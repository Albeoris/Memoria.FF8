using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed record BattleEffectActorRules(IReadOnlyDictionary<int, int> Selectors, int First, int Second, int PauseOnDisappear, int ProbeMissingTarget, uint MissingTargetStatus)
{
    public int Resolve(int effect, int selector)
    {
        if (!Selectors.TryGetValue(effect, out int first))
        {
            throw new InvalidDataException($"No actor motion pair for effect {effect}.");
        }
        return selector == first ? First : Second;
    }
}

internal sealed partial class PartyTableReader
{
    internal BattleEffectActorRules ReadEffectActorRules(IReadOnlyDictionary<string, int> clips)
    {
        Open("SFX", "BattleCallback");
        Locate([(byte)Ldarg_1, (byte)Ldc_i4_m1, (byte)Bne_un]);
        Locate([(byte)Ldarg_1, (byte)Conv_u1, (byte)Call]);
        Expect(Ldarg_1, Conv_u1);
        Method(Call, "setMotion", "btl_mot");
        Locate([(byte)Ldarg_2, (byte)Stloc_s]);
        Expect(Ldarg_2, Stloc_s);
        byte effectSlot = Take(1)[0];
        Dictionary<int, int> destinations = [];
        while (Next(Ldloc_s))
        {
            Expect(Ldloc_s);
            if (Take(1)[0] != effectSlot)
            {
                throw Invalid();
            }
            int effect = Number();
            destinations.Add(effect, BranchTarget(Beq));
        }
        Branch(Br);

        Dictionary<int, int> selectors = [];
        int? common = null;
        foreach ((int effect, int offset) in destinations)
        {
            index = offset;
            Expect(Ldarg_1);
            selectors.Add(effect, Number());
            int second = BranchTarget(Bne_un);
            Expect(Ldc_i4_0);
            int store = BranchTarget(Br);
            if (index != second || store != index + 1)
            {
                throw Invalid();
            }
            Expect(Ldc_i4_1, Starg_s);
            if (Take(1)[0] != 1)
            {
                throw Invalid();
            }
            int entry = BranchTarget(Br);
            common ??= entry;
            if (common != entry)
            {
                throw Invalid();
            }
        }

        index = common ?? throw Invalid();
        Expect(Ldsfld);
        Word();
        Expect(Stloc_s);
        Take(1);
        Expect(Ldarg_1);
        int matched = BranchTarget(Brfalse);
        int other = Clip();
        index = matched;
        int first = Clip();
        LocateField(Ldsfld, "currentEffectID", "SFX");
        int paused = Number();
        int normal = BranchTarget(Bne_un);
        Expect(Ldloc_s);
        Take(1);
        Field(Ldfld, "bi");
        Expect(Ldc_i4_1);
        Field(Stfld, "stop_anim");
        Branch(Br);
        if (normal != index)
        {
            throw Invalid();
        }
        LocateField(Ldsfld, "currentEffectID", "SFX");
        int probe = Number();
        int present = BranchTarget(Bne_un);
        Expect(Ldloc_s);
        Take(1);
        uint status = checked((uint)Number());
        Expect(And);
        if (BranchTarget(Brfalse) != present)
        {
            throw Invalid();
        }
        Expect(Ldloc_s);
        Take(1);
        if (BranchTarget(Brtrue) != present)
        {
            throw Invalid();
        }
        Expect(Ldc_i4_1, Ret);
        if (index != present)
        {
            throw Invalid();
        }
        return new BattleEffectActorRules(selectors, first, other, paused, probe, status);

        int Clip()
        {
            string key = Text() ?? throw Invalid();
            return clips.TryGetValue(key, out int value) ? value : throw Invalid();
        }
    }
}
