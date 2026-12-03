using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverDrawCastReceipt(ushort Ability, int SourceSlot, byte Magic, int Quantity);

internal sealed partial class CrossoverGuestHostActions
{
    private const ushort DrawStockKey = 0xE000;
    private CrossoverDrawCastReceipt? preparedDrawCast;
    private ushort? completedDrawStock;
    public Ff7TargetScan? LastScan { get; private set; }

    private static bool IsDrawStock(ushort ability) => (ability & 0xFF00) == DrawStockKey;

    private BattleNativeAction DrawStockPresentation(ushort ability)
    {
        BattleNativeAction action = NativeBattleDrawRules.StockAction((byte)ability);
        return action with { PresentationOnly = true, PresentationInvocation = new(action.Command, action.ActionId, fireProgram.ReadPlayerCommandSequence(10)) };
    }

    private IReadOnlyList<CrossoverGuestAbility> ReadIntegratedAbilities(IReadOnlyList<CrossoverGuestAbility> original)
    {
        if (!kit.Commands.Contains((byte)6))
        {
            return original;
        }
        var enemies = host.Actors.Where(actor => actor.Actor.Slot >= 4).Select(actor => host.EnemyExtension(actor.Actor.Slot)).OfType<Ff7ResolvedEnemyExtension>().ToArray();
        if (enemies.Length == 0)
        {
            return original;
        }
        List<CrossoverGuestAbility> choices = original.Where(choice => choice.Command != 6).ToList();
        foreach (byte magic in enemies.SelectMany(enemy => enemy.DrawSlots).Select(slot => slot.MagicId).Distinct())
        {
            BattleActionDefinition spell = assets.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == magic);
            int count = encounter.Working.GetMagicCount(kit.RecordRow, magic);
            string? reason = encounter.Working.GetMagicCapacity(kit.RecordRow, magic) == 0 ? null : "There is no room to stock this spell.";
            choices.Add(new(DrawStockAbility(magic), 6, "Draw", spell.DisplayName ?? spell.Name, null, count, reason));
        }
        foreach (var actor in host.Actors.Where(actor => actor.Actor.Slot >= 4))
        {
            if (host.EnemyExtension(actor.Actor.Slot) is not { } profile)
            {
                continue;
            }
            foreach (byte magic in profile.DrawSlots.Select(slot => slot.MagicId).Distinct())
            {
                BattleNativeAction action = assets.NativeActions.Single(action => action.Command == 2 && action.ActionId == magic);
                action = action with { PresentationInvocation = new(6, action.ActionId, fireProgram.ReadPlayerCommandSequence(9)) };
                choices.Add(new(DrawCastAbility(actor.Actor.Slot, magic), 6, "Draw", action.Name!, action, 1, null));
            }
        }
        return choices;
    }

    public bool HandlesOperation(ushort ability) => IsProcessInvocation(ability) || (ability & 0xFF00) == DrawStockKey || ability == 50;

    internal static ushort DrawStockAbility(byte magic) => (ushort)(DrawStockKey | magic);
    internal static ushort DrawCastAbility(int source, byte magic) => (ushort)(0xD000 | ((source - 4) << 6) | magic);
    internal static bool IsDrawCast(ushort ability) => (ability & 0xFC00) == 0xD000;
    internal static int DrawSource(ushort ability) => 4 + ((ability & 0x3FF) >> 6);
    internal static byte DrawMagic(ushort ability) => (byte)(ability & 63);

    public bool PrepareSource(ushort ability, Func<byte> nextRandomByte, out string? failure)
    {
        preparedDrawCast = null;
        failure = null;
        if (!IsDrawCast(ability))
        {
            return true;
        }
        int sourceSlot = DrawSource(ability);
        byte magic = DrawMagic(ability);
        if (!OperationAvailable((ushort)(DrawStockKey | magic), sourceSlot) || !host.Actors.Any(actor => actor.Actor.Slot == sourceSlot && actor.Actor.HitPoints > 0 && (actor.Actor.Conditions & 8) != 0))
        {
            failure = "The Draw source is no longer available.";
            return false;
        }
        var source = host.EnemyExtension(sourceSlot)!;
        var slot = source.DrawSlots.Single(entry => entry.MagicId == magic);
        BattleActionDefinition spell = assets.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == magic);
        int quantity = NativeBattleDrawRules.Quantity(kit.Level, source.Level, kit.Stats.Magic, spell.DrawResist, slot.Resistance, nextRandomByte());
        if (quantity == 0)
        {
            failure = "Draw failed.";
            return false;
        }
        preparedDrawCast = new(ability, sourceSlot, magic, quantity);
        encounter.Working = NativeBattleDrawRules.Resolve(encounter.Working, kit.RecordRow, magic, quantity, true, out _);
        return true;
    }

    private bool OperationAvailable(ushort ability, int target)
    {
        if (IsProcessInvocation(ability))
        {
            return ProcessInvocationUnsupportedReason(ReadOriginAbilities().Single(choice => choice.Key == ability)) is null;
        }
        if (target < 4 || !host.Actors.Any(actor => actor.Actor.Slot == target && actor.Actor.HitPoints > 0 && (actor.Actor.Conditions & 8) != 0))
        {
            return false;
        }
        if (ability == 50)
        {
            return kit.Commands.Contains((byte)2) && encounter.Working.GetMagicCount(kit.RecordRow, 50) > 0;
        }
        byte magic = (byte)(ability & 255);
        return kit.Commands.Contains((byte)6) && host.EnemyExtension(target)?.DrawSlots.Any(slot => slot.MagicId == magic) == true;
    }

    public string ExecuteOperation(ushort ability, int targetSlot, Func<byte> nextRandomByte)
    {
        if (IsProcessInvocation(ability))
        {
            return StartProcess(ability, targetSlot);
        }
        completedDrawStock = null;
        if (!OperationAvailable(ability, targetSlot))
        {
            return "The enemy is no longer available.";
        }
        if (ability == 50)
        {
            CrossoverBattleActorId targetId = roster.Participants.Single(participant => participant.HostSlot == targetSlot).Combat;
            CrossoverBattleAdmission admission = CrossoverBattleBridge.Prepare(roster, kit, encounter.Working, encounter.NextOrdinal, new(SessionGame.Ff8, CrossoverBattleAbilityKind.Spell, 50), targetId);
            if (admission.Action is not { } action)
            {
                return admission.Reason ?? "Scan is unavailable.";
            }
            encounter.Working = CrossoverBattleBridge.CommitStock(roster, admission.Vitals, action);
            encounter.CommittedSpells = encounter.CommittedSpells.Add(new(encounter.NextOrdinal++, 50, kit.RecordRow));
            encounter.ReprojectKits(ActorSlot);
            BattleActionDefinition scan = assets.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == ability);
            LastScan = host.ReadTargetScan(targetSlot, scan.DisplayName ?? scan.Name);
            return "Scan complete.";
        }
        var source = host.EnemyExtension(targetSlot)!;
        byte magic = (byte)(ability & 255);
        var slot = source.DrawSlots.Single(entry => entry.MagicId == magic);
        BattleActionDefinition spell = assets.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == magic);
        int quantity = NativeBattleDrawRules.Quantity(kit.Level, source.Level, kit.Stats.Magic, spell.DrawResist, slot.Resistance, nextRandomByte());
        encounter.Working = NativeBattleDrawRules.Resolve(encounter.Working, kit.RecordRow, magic, quantity, false, out MagicStockMutation? mutation);
        MagicStockMutation result = mutation ?? throw new InvalidDataException("Stock Draw requires its inventory receipt.");
        if (quantity > 0)
        {
            encounter.CommittedSpells = encounter.CommittedSpells.Add(new(encounter.NextOrdinal++, magic, kit.RecordRow, quantity));
            completedDrawStock = ability;
        }
        encounter.ReprojectKits(ActorSlot);
        return quantity == 0 ? "Draw failed." : result.Accepted == 0 ? "No room to stock this magic." : $"Drew {result.Accepted} {spell.DisplayName ?? spell.Name}.";
    }
}
