using Memoria.Battle.Profiles;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private readonly HashSet<int> summoned = [];

    private void ApplyAffinity(int row, BattleNativeAction action)
    {
        NativeCharacterVital owner = working!.Records[row];
        if (owner.GuardianForceCompatibility is not { } before)
        {
            return;
        }
        int[] acquired = Enumerable.Range(0, working.GuardianForces.Length).Where(working.IsGuardianAvailable).ToArray();
        if (acquired.Length != 0)
        {
            ushort[] after = before.ToArray();
            NativeBattleGuardianForceRules.ApplyAffinity(action, after, acquired);
            working.Records[row] = owner with { GuardianForceCompatibility = after };
        }
    }

    private BattleGuestCommand Guardian(CrossoverFf8BattleKit kit, BattleNativeAction action, BattleGuestCommand command, BattleAssets resources)
    {
        int id = action.ActionId - 64;
        int row = kit.RecordRow;
        if ((uint)id >= working!.GuardianForces.Length || working.Records[row].GuardianForceCompatibility?.Length != working.GuardianForces.Length)
        {
            return Unavailable(command.Name, 0, "Summoning requires the saved Guardian Force and its compatibility.");
        }
        byte configured = document!.Progression?.Rules.Input?.BattleSpeed ?? appearance!.Ff8!.ReadNewGameInputConfiguration().NativeBattleSpeedByte
            ?? throw new InvalidDataException("A Guardian Force requires the FFVIII battle speed.");
        byte speed = resources.ReadNativeStatusRules(configured).BattleSpeed;
        var timing = appearance!.Ff8Host?.GameplayPolicy.StatusTimingPolicy?.Summon;
        bool limited = appearance.Ff8Host?.GuardianRules.OncePerBattle == true || working.GetGuardianDefinition(id)?.OncePerBattle == true;
        return command with
        {
            Available = () => working!.GuardianForces[id].HitPoints > 0 && !summoned.Contains(id),
            Charge = new BattleGuestCharge(() => NativeBattleGuardianForceRules.ChargeTicks(speed, working!.Records[row].GuardianForceCompatibility![id], timing), Step, Damage),
            DefeatedTarget = () =>
            {
                NativeGuardianForceVital gf = working!.GuardianForces[id];
                if (gf.KillCount is ushort kills)
                {
                    working.GuardianForces[id] = gf with { KillCount = unchecked((ushort)(kills + 1)) };
                }
            },
            Completed = () =>
            {
                ApplyAffinity(row, action);
                if (limited)
                {
                    summoned.Add(id);
                }
            }
        };

        int? Step(BattleUnit actor, int elapsed)
        {
            ulong conditions = Ff8BattleProfile.Conditions.Write(Ff9BattleProfile.Conditions.Read(actor.Status));
            int? decrement = NativeBattleGuardianForceRules.ChargeStep(working!.GuardianForces[id].HitPoints > 0, actor.Active && actor.Alive, (byte)conditions, (uint)(conditions >> 8), 0, false);
            return checked((int)(Polls(elapsed) - Polls(elapsed - 1)) * decrement);
        }

        static long Polls(int frames)
        {
            TimeSpan time = TimeSpan.FromTicks((long)frames * TimeSpan.TicksPerSecond / Ff9Session.BattleTicksPerSecond);
            return BattlePresentationTiming.Advance(0, false, time).Callbacks * BattlePresentationTiming.NativeUiServicePollsPerCallback;
        }

        bool Damage(int amount)
        {
            NativeGuardianForceVital gf = working!.GuardianForces[id];
            if (gf.HitPoints == 0)
            {
                return false;
            }
            ushort hp = (ushort)Math.Max(0, gf.HitPoints - amount);
            ushort? deaths = hp == 0 && gf.DeathCount is ushort count ? unchecked((ushort)(count + 1)) : gf.DeathCount;
            working.GuardianForces[id] = gf with { HitPoints = hp, DeathCount = deaths };
            return true;
        }
    }
}
