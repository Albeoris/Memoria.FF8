namespace Memoria.FF7.Runtime;

public readonly record struct Ff7BattleGuestCompletionCost(int HitPoints, bool Eject = false);

public interface IFf7BattleGuestOrdinaryCommands
{
    bool UsesWeaponAttack(ushort ability);
    bool ConsumesDarkness(ushort ability) => false;
    bool HidesBehindAlly(int hitPoints, int maximumHp) => false;
    bool PreservesOriginDefend(ushort ability);
    int ProjectTargetLevel(int currentLevel, byte power, int maximumLevel);
    string? ReadOrdinaryInvocationFailure(ushort ability);
    void ApplyOrdinaryContact(ushort ability, int targetSlot);
    string? ReadOrdinaryCompletionMessage(ushort ability);
    Ff7BattleGuestCompletionCost CompletionCost(ushort ability, int currentHp, int maximumHp);
}

public sealed partial class Ff7BattleSession
{
    private static bool UsesGuestWeaponAttack(Ff7BattleQueuedCommand command, IFf7BattleGuestAttack guest)
    {
        return command.CommandId == (byte)Ff7BattleCommand.Attack || guest is IFf7BattleGuestOrdinaryCommands ordinary && ordinary.UsesWeaponAttack(command.GuestAbility);
    }

    public bool CanChangeGuestEnemyLevel(int slot)
    {
        return slot >= 4 && (state.EnemyExtensions?.SingleOrDefault(extension => extension.ActorSlot == slot) is not { LevelProfile: null });
    }

    private (Ff7BattleActorState Target, Ff7BattleActionReceipt Receipt) ApplyGuestLevelChange(Ff7BattleQueuedCommand command, Ff7BattleActorState target, Ff7BattleActionReceipt receipt, byte power)
    {
        if (!CanChangeGuestEnemyLevel(target.Actor.Slot) || GetGuestAttack(command.ActorSlot) is not IFf7BattleGuestOrdinaryCommands origin)
        {
            throw new InvalidDataException("A guest level command requires its source rule and a host enemy.");
        }
        int slot = target.Actor.Slot;
        ushort current = target.Actor.Level ?? Enemy(slot).Level;
        int maximum = state.EnemyLevelRules?.MaximumEnemyLevel ?? 100;
        ushort next = checked((ushort)origin.ProjectTargetLevel(current, power, maximum));
        string name = Name(slot);
        state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, $"{name}: Level {current} to {next}.") };
        Ff7BattleAiActor actor = target.Actor with { Level = next };
        if (state.EnemyExtensions?.SingleOrDefault(extension => extension.ActorSlot == slot) is { LevelProfile: { } profile })
        {
            Ff7ResolvedEnemyExtension resolved = ResolveEnemyExtension(nativeBattleData.Enemies.Single(enemy => enemy.FormationSlot + 4 == slot), profile, next);
            Ff7ResolvedEnemyExtension[] extensions = state.EnemyExtensions!.Select(extension => extension.ActorSlot == slot ? resolved : extension).ToArray();
            Data = ApplyEnemyExtensions(nativeBattleData, extensions, state.EnemyLevelRules);
            state = state with { EnemyExtensions = extensions };
            uint hp = next > current
                ? Math.Max(1u, resolved.Hp - Math.Min(resolved.Hp, actor.MaxHitPoints - actor.HitPoints))
                : Math.Min(actor.HitPoints, resolved.Hp);
            ushort mp = Math.Min(actor.MagicPoints, resolved.Mp);
            actor = actor with { HitPoints = hp, MaxHitPoints = resolved.Hp, MagicPoints = mp, MaxMagicPoints = resolved.Mp, Strength = resolved.Attack, Magic = resolved.Magic };
            actor = actor with { ExperienceReward = Ff7BattleAi.ReadExperienceReward(Data, actor), GilReward = Ff7BattleAi.ReadGilReward(Data, actor) };
            receipt = receipt with { Target = receipt.Target with { Hp = hp, MaxHp = resolved.Hp, Mp = mp, MaxMp = resolved.Mp } };
        }
        return (target with { Actor = actor }, receipt);
    }

    private void CompleteGuestOrdinaryCommand(Ff7BattleQueuedCommand command)
    {
        if (command.CommandId != (byte)Ff7BattleCommand.Magic || GetGuestAttack(command.ActorSlot) is not IFf7BattleGuestOrdinaryCommands ordinary)
        {
            return;
        }
        if (ordinary.ReadOrdinaryCompletionMessage(command.GuestAbility) is { } message)
        {
            state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, message) };
        }
        Ff7BattleActorState actor = Actor(command.ActorSlot);
        if (!IsAlive(actor))
        {
            return;
        }
        Ff7BattleGuestCompletionCost cost = ordinary.CompletionCost(command.GuestAbility, checked((int)actor.Actor.HitPoints), checked((int)actor.Actor.MaxHitPoints));
        if (cost.HitPoints == 0)
        {
            return;
        }
        Ff7BattleActionVitals before = BattleContactVitals(actor);
        uint remaining = before.Hp - Math.Min(before.Hp, checked((uint)cost.HitPoints));
        uint statuses = remaining == 0 ? before.Statuses | Ff7NativeBattleActionResolver.Death : before.Statuses;
        if (cost.Eject)
        {
            actor = actor with { Actor = actor.Actor with { Conditions = actor.Actor.Conditions & ~8u } };
        }
        Ff7BattleActionVitals after = before with { Hp = remaining, Statuses = statuses };
        Ff7BattleActionReceipt change = new(before, after, new(false, false, cost.HitPoints), statuses & ~before.Statuses, 0);
        PublishHit(command with { CommandId = 0, Argument = 6, GuestAttack = false, GuestAbility = 0 }, actor, default, change, runCounters: false);
    }
}
