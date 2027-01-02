using System.Reflection.PortableExecutable;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed record BattleCameraRules(int OpeningBattle, int OpeningOffset, int VictoryShot, int VictoryArgument, IReadOnlyDictionary<int, (int? Shot, int Argument)> Scripted, IReadOnlyDictionary<int, int> Enemy)
{
    public int ProjectionOffset(int battle) => battle == OpeningBattle ? OpeningOffset : 0;

    public int ScriptArgument(int battle, int shot)
    {
        if (shot == VictoryShot)
        {
            return VictoryArgument;
        }
        return Scripted.TryGetValue(battle, out var rule) && (rule.Shot == null || rule.Shot == shot) ? rule.Argument : 0;
    }
}

public sealed partial class Ff9Resources
{
    private BattleCameraRules? battleCameras;
    public BattleCameraRules BattleCameras => battleCameras ??= ReadBattleCameras();

    private BattleCameraRules ReadBattleCameras()
    {
        using FileStream assembly = File.OpenRead(Path.Combine(data, "Managed", "Assembly-CSharp.dll"));
        using PEReader pe = new(assembly);
        return new PartyTableReader(pe).ReadBattleCameras();
    }
}

internal sealed partial class PartyTableReader
{
    internal BattleCameraRules ReadBattleCameras()
    {
        Open("SFX", "StartPlungeCamera");
        Expect(Ldc_i4_0, Stloc_0);
        BattleIndex();
        int battle = Number();
        int skip = BranchTarget(Bne_un);
        int offset = Number();
        Expect(Stloc_0);
        if (index != skip)
        {
            throw Invalid();
        }
        LocateField(Ldsfld, "camOffset", "btlseq");
        Expect(Ldloc_0);
        Method(Call, "SFX_StartPlungeCamera", "SFX");

        Open("SFX", "SetCamera");
        Expect(Ldc_i4_0, Stloc_0, Ldarg_0);
        int victory = Number();
        int other = BranchTarget(Bne_un);
        int argument = Number();
        Expect(Stloc_0);
        int send = BranchTarget(Br);
        if (index != other)
        {
            throw Invalid();
        }
        var scripted = CameraArguments(enemy: false);
        if (index != send)
        {
            throw Invalid();
        }
        Expect(Ldc_i4_3, Ldarg_0);
        SendArgument();

        Open("SFX", "SetEnemyCamera");
        Expect(Ldc_i4_0, Stloc_0);
        var enemy = CameraArguments(enemy: true);
        Expect(Ldc_i4_4, Ldarg_0);
        ExpectField(Ldfld, "BTL_DATA", "btl_id");
        SendArgument();
        return new BattleCameraRules(battle, offset, victory, argument, scripted, enemy.ToDictionary(pair => pair.Key, pair => pair.Value.Argument));

        void BattleIndex()
        {
            Method(Call, "get_Battle", "FF9StateSystem");
            ExpectField(Ldfld, "BattleState", "battleMapIndex");
        }

        void SendArgument()
        {
            Expect(Ldloc_0, Ldc_i4_0);
            Method(Call, "SFX_SendIntData", "SFX");
            Expect(Pop, Ret);
        }

        Dictionary<int, (int? Shot, int Argument)> CameraArguments(bool enemy)
        {
            BattleIndex();
            Expect(Stloc_1, Ldloc_1);
            int first = Number();
            Expect(Sub, Switch);
            int count = Word();
            if ((uint)count > (code.Length - index) / 4)
            {
                throw Invalid();
            }
            // Empty switch entries fall through to the sparse comparisons.
            Dictionary<int, int> cases = [];
            int start = index + count * 4;
            for (int i = 0; i < count; i++)
            {
                int delta = Word();
                if (delta != 0)
                {
                    if ((uint)delta >= code.Length - start)
                    {
                        throw Invalid();
                    }
                    cases.Add(checked(first + i), start + delta);
                }
            }
            while (Next(Ldloc_1))
            {
                Expect(Ldloc_1);
                cases.Add(Number(), BranchTarget(Beq));
            }
            int end = BranchTarget(Br);
            Dictionary<int, (int? Shot, int Argument)> rules = [];
            foreach ((int map, int target) in cases)
            {
                index = target;
                int? shot = null;
                int? bypass = null;
                if (!enemy && Next(Ldarg_0))
                {
                    Expect(Ldarg_0);
                    shot = Number();
                    bypass = BranchTarget(Bne_un);
                }
                int value = Number();
                Expect(Stloc_0);
                if ((bypass != null && bypass != index) || BranchTarget(Br) != end)
                {
                    throw Invalid();
                }
                rules.Add(map, (shot, value));
            }
            index = end;
            return rules;
        }
    }
}
