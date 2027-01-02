using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private static Ff7BattleSnapshot RestoreProjectilePresentation(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.PrimaryEffects is not { Slots: { } slots, Draws: { } draws } primary)
        {
            return snapshot;
        }

        // Old flights have no target slot or model basis. Retire only the visual residue.
        // The numerical hit and inventory transaction already belong to the action.
        if (slots.Any(item => item is Ff7BattlePrimaryResourceProjectile { TargetSlot: -1 }) ||
            draws.Any(item => item is Ff7BattlePrimaryResourceProjectileDraw { Basis: null }))
        {
            primary = primary with
            {
                Slots = slots.Select(item => item is Ff7BattlePrimaryResourceProjectile { TargetSlot: -1 } ? null : item).ToArray(),
                Draws = draws.Where(item => item is not Ff7BattlePrimaryResourceProjectileDraw { Basis: null }).ToArray()
            };
            snapshot = snapshot with { PrimaryEffects = primary };
        }
        return snapshot;
    }

    private static void ValidateProjectilePresentation(Ff7BattlePrimaryState primary)
    {
        foreach (Ff7BattlePrimaryCallback? item in primary.Slots)
        {
            switch (item)
            {
                case Ff7BattlePrimaryResourceProjectile shot:
                    int fragments = shot.WeaponSelector is 95 or 97 ? Math.Clamp(shot.Age - 7, 0, 7) : 0;
                    if (shot.Owner != 0 || shot.Age > Ff7BattlePrimaryEffects.ResourceProjectileMaximumAge || shot.Source is null || shot.Target is null ||
                        shot.WeaponSelector is null or > 126 || shot.Style is < 0 or > 2 || shot.TargetSlot is < 0 or > 9 or 3 ||
                        shot.Fragments.IsDefault || shot.Fragments.Length != fragments || shot.Fragments.Any(part => part.End is null || part.FinalBasis is null))
                    {
                        throw new InvalidDataException("A saved FFVII thrown weapon requires its original target, motion and fragment state.");
                    }
                    break;
                case Ff7BattlePrimaryCoinVolley volley:
                    int count = System.Numerics.BitOperations.PopCount(volley.Targets);
                    if (volley.Owner != 0 || volley.Age > Ff7BattlePrimaryEffects.ResourceProjectileMaximumAge || volley.Source is null ||
                        count == 0 || (volley.Targets & ~0x3F7) != 0 || volley.Recipients.IsDefault || volley.Recipients.Length != count ||
                        volley.Recipients.Any(target => target.Position is null || target.Radius is < 1 or > 1200) ||
                        volley.Order.IsDefault || volley.Order.Length != (volley.Age == 0 ? 0 : count) || volley.Order.Any(index => index >= count) ||
                        volley.Order.Distinct().Count() != volley.Order.Length)
                    {
                        throw new InvalidDataException("A saved FFVII coin volley requires its complete target order and model radii.");
                    }
                    break;
                case Ff7BattlePrimaryCoin coin when coin.Owner != 0 || coin.Age > 10 || coin.Source is null || coin.Basis is null:
                    throw new InvalidDataException("A saved FFVII coin requires its launch point and orientation.");
            }
        }
        foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
        {
            if (draw is Ff7BattlePrimaryThrowSpearTrailDraw trail && (trail.Edges.IsDefault || trail.Edges.Length is < 3 or > 23) ||
                draw is Ff7BattlePrimaryResourceProjectileDraw projectile && (projectile.WeaponSelector > 126 || projectile.Fade is < -1 or > 4096))
            {
                throw new InvalidDataException("Invalid FFVII projectile draw packet.");
            }
        }
    }

    private Ff7BattleActionState StartResourceProjectile(Ff7BattleActionState action)
    {
        Ff7BattleQueuedCommand command = action.Command;
        byte? selector = command.CommandId == (byte)Ff7BattleCommand.Throw ? checked((byte)(command.Argument - 128)) : null;
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleResourceProjectile(EnsurePrimaryEffects(), selector, command.ActorSlot, command.TargetMask, PrimaryContext()) };
        return action with { ResourceProjectilePending = false, PrimaryCallbacksRunning = true };
    }
}
