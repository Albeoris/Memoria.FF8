using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverDrawCastReceipt(ushort Ability, int SourceSlot, byte Magic, int Quantity);

internal sealed partial class CrossoverGuestHostActions
{
    internal const ushort ScanMagicId = 50;

    private const ushort DrawStockKey = 0xE000;
    private CrossoverDrawCastReceipt? preparedDrawCast;
    private ushort? completedDrawStock;
    public Ff7TargetScan? LastScan { get; private set; }
    public Action<Ff7TargetScan>? PublishTargetScan { get; init; }

    private Ff7TargetScan? activeScan;
    private ushort scanButtons;

    internal bool ScanOwnsPresentation => fire?.Presentation.HostedScan == true;
    internal Ff7TargetScan? VisibleScan => fire?.Presentation.Effect?.ScanViewerVisible == true ? activeScan : null;

    internal void PublishScanInput(ushort buttons)
    {
        // Retain a dismissal pressed between native presentation callbacks.
        scanButtons = (ushort)((scanButtons & 0x40) | buttons);
    }

    private string? BeginScan(Ff7BattleGuestInvocation invocation, Ff7BattlePlacement source, Ff7BattleGuestAttackTarget target)
    {
        if (!OperationAvailable(ScanMagicId, target.Slot))
        {
            return "Scan is unavailable.";
        }
        bool prepaid = host.GuestMagicPrepaidAbility(ActorSlot) == ScanMagicId;
        CrossoverBattleAction? stockAction = null;
        NativeCharacterVitals reserved = encounter.Working;
        if (!prepaid)
        {
            CrossoverBattleActorId targetId = roster.Participants.Single(participant => participant.HostSlot == target.Slot).Combat;
            CrossoverBattleAdmission admission = CrossoverBattleBridge.Prepare(roster, kit, encounter.Working, encounter.NextOrdinal, new(SessionGame.Ff8, CrossoverBattleAbilityKind.Spell, ScanMagicId), targetId, encounter.DrawPolicy.Rules, StockedSpellResistance(ScanMagicId));
            if (admission.Action is not { } action)
            {
                return admission.Reason ?? "Scan is unavailable.";
            }
            stockAction = action.StockReservation is null ? null : action;
            reserved = admission.Vitals;
        }

        Ff7TargetScan result = host.ReadTargetScan(target.Slot, ScanSpellName);
        CrossoverGuestFireHostState pending = PreparePresentationOnly(invocation, source, target, NativeAbility(ScanMagicId) with { PresentationOnly = true }, hostedScan: true);
        CrossoverGunbladeHostPlacement placement = pending.Placement;
        if (!fireProgram.TryPreflight(pending.Presentation, () => ReadAbilityAnchor(placement, target.Slot), () => ReadAbilityTransform(placement, target.Slot),
            CrossoverNativeSpriteRenderer.Camera(host.RenderCameraOutput, placement.Matrix), null, out string? reason, readGroupForeign: slot => ReadAbilityForeign(placement, slot)))
        {
            return reason ?? "The original Scan presentation is unavailable.";
        }
        if (stockAction is not null)
        {
            encounter.Working = CrossoverBattleBridge.CommitStock(roster, reserved, stockAction);
            encounter.CommittedSpells = encounter.CommittedSpells.Add(new(encounter.NextOrdinal++, ScanMagicId, kit.RecordRow));
            encounter.ReprojectKits(ActorSlot);
        }
        processBackground = null;
        activeScan = result;
        scanButtons = 0;
        fire = pending with { StockAction = stockAction, PrepaidMagic = prepaid };
        return null;
    }

    private void PublishScanResult()
    {
        if (VisibleScan is not { } result || ReferenceEquals(result, LastScan))
        {
            return;
        }
        LastScan = result;
        PublishTargetScan?.Invoke(result);
    }

    internal static bool IsDrawStock(ushort ability) => (ability & 0xFF00) == DrawStockKey;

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
        foreach (byte magic in enemies.SelectMany(enemy => enemy.DrawSlots.Where(slot => CanDrawSelection(enemy.ActorSlot, slot))).Select(slot => slot.MagicId).Distinct())
        {
            if (magic >= 64)
            {
                choices.Add(new(DrawStockAbility(magic), 6, "Draw", "????", null, 0, null));
                continue;
            }
            BattleActionDefinition spell = SpellDefinition(magic);
            int count = encounter.Working.GetMagicCount(kit.RecordRow, magic);
            string? reason = encounter.Working.GetMagicCapacity(kit.RecordRow, magic) == 0 ? null : "There is no room to stock this spell.";
            choices.Add(new(DrawStockAbility(magic), 6, "Draw", spell.DisplayName ?? spell.Name, null, count, reason));
        }
        foreach (Ff7ResolvedEnemyExtension enemy in enemies)
        {
            foreach (byte magic in enemy.DrawSlots.Where(slot => !slot.IsGuardianForce && CanDrawSelection(enemy.ActorSlot, slot)).Select(slot => slot.MagicId).Distinct())
            {
                BattleNativeAction action = assets.NativeActions.Single(action => action.Command == 2 && action.ActionId == magic);
                action = action with { PresentationInvocation = new(6, action.ActionId, fireProgram.ReadPlayerCommandSequence(9)) };
                choices.Add(new(DrawCastAbility(enemy.ActorSlot, magic), 6, "Draw", action.Name!, action, 1, null));
            }
        }
        return choices;
    }

    public bool HandlesOperation(ushort ability) => IsProcessInvocation(ability) || IsDrawStock(ability) || IsMonsterOperation(ability) || IsTaunt(ability);

    private bool IsTargetOperation(ushort ability) => ability == ScanMagicId || HandlesOperation(ability);

    internal string ScanSpellName
    {
        get
        {
            BattleActionDefinition spell = SpellDefinition((byte)ScanMagicId);
            return spell.DisplayName ?? spell.Name;
        }
    }

    internal static ushort DrawStockAbility(byte magic) => (ushort)(DrawStockKey | magic);
    internal static ushort DrawCastAbility(int source, byte magic) => (ushort)(0xD000 | ((source - 4) << 6) | magic);
    internal static bool IsDrawCast(ushort ability) => (ability & 0xFC00) == 0xD000;
    internal static int DrawSource(ushort ability) => 4 + ((ability & 0x3FF) >> 6);
    internal static byte DrawMagic(ushort ability) => IsDrawStock(ability) ? (byte)ability : (byte)(ability & 63);

    public bool RetainsSelectedDrawSource(ushort ability) => IsDrawStock(ability) || IsMonsterOperation(ability);

    public string? QueuedMagicSourceUnavailableReason(ushort ability, int targetSlot)
    {
        if (IsMonsterOperation(ability))
        {
            return MonsterOperationAvailable(ability, targetSlot) ? null : "The selected monster is no longer available.";
        }
        if (IsGuardianForceAbility(ability))
        {
            return GuardianCharge is { Queued: true } charge && charge.Ability == ability ? GuardianUnavailableReason(ability) : "This Guardian Force has no completed charge.";
        }
        if (IsDrawCast(ability))
        {
            return OperationAvailable(DrawStockAbility(DrawMagic(ability)), DrawSource(ability)) ? null : "The Draw source is no longer available.";
        }
        if (IsDrawStock(ability))
        {
            return OperationAvailable(ability, targetSlot) ? null : "The Draw source is no longer available.";
        }
        if (kit.Spells.Any(action => action.ActionId == ability) && !angelWingCast && host.GuestMagicPrepaidAbility(ActorSlot) != ability)
        {
            MagicCastQuote quote = QuoteStockedMagic(ability);
            if (!quote.Allowed)
            {
                return quote.Reason ?? "The selected spell has no remaining stock.";
            }
        }
        return null;
    }

    public bool PrepareSource(ushort ability, Func<byte> nextRandomByte, out string? failure)
    {
        preparedDrawCast = null;
        preparedSearch = ability == 0xF00E ? PrepareAngeloSearch(nextRandomByte) : null;
        failure = null;
        if (!IsDrawCast(ability))
        {
            return true;
        }
        int sourceSlot = DrawSource(ability);
        byte magic = DrawMagic(ability);
        if (!OperationAvailable((ushort)(DrawStockKey | magic), sourceSlot))
        {
            failure = "The Draw source is no longer available.";
            return false;
        }
        Ff7ResolvedEnemyExtension source = host.EnemyExtension(sourceSlot)!;
        Ff7EnemyDrawSlot slot = source.DrawSlots.Single(entry => entry.MagicId == magic);
        BattleActionDefinition spell = SpellDefinition(magic);
        int quantity = DrawQuantity(source, slot, spell, nextRandomByte());
        if (quantity == 0)
        {
            failure = "Draw failed.";
            return false;
        }
        preparedDrawCast = new(ability, sourceSlot, magic, quantity);
        return true;
    }

    private int DrawQuantity(Ff7ResolvedEnemyExtension source, Ff7EnemyDrawSlot slot, BattleActionDefinition spell, int random)
    {
        BattleDrawQuantityRule? rule = encounter.DrawPolicy.Rules?.Quantity;
        bool assignedGuardianForce = rule?.AssignedGuardianForce is int gf && encounter.Working.Records[kit.RecordRow].Junction.GuardianForceAssignments.Contains(gf);
        int quantity = NativeBattleDrawRules.Quantity(kit.Level, source.Level, kit.Stats.Magic, spell.DrawResist, slot.Resistance, random, rule, assignedGuardianForce);
        return quantity > 0 ? Math.Min(100, quantity + encounter.DrawPolicy.Bonus) : 0;
    }

    internal bool KnowsDrawMagic(byte magic) => encounter.KnowsMagic(magic);

    internal string DrawSpellName(byte magic)
    {
        if (magic >= 64 || !KnowsDrawMagic(magic))
        {
            return "????";
        }
        BattleActionDefinition spell = SpellDefinition(magic);
        return spell.DisplayName ?? spell.Name;
    }

    internal int DrawSourceScore(int slot, byte magic, bool cast)
    {
        if (host.EnemyExtension(slot) is not { } source || Array.Find(source.DrawSlots, entry => entry.MagicId == magic) is not { } drawSlot || !CanDrawSelection(slot, drawSlot))
        {
            return 0;
        }
        if (drawSlot.IsGuardianForce)
        {
            return cast ? 0 : 1;
        }
        BattleActionDefinition spell = SpellDefinition(magic);
        int capacity = cast ? 100 : MagicInventoryResolver.Resolve(encounter.Working, kit.RecordRow).Capacity(magic);
        return spell.Available && capacity > 0 ? NativeBattleDrawRules.SourceScore(capacity, cast, random => DrawQuantity(source, drawSlot, spell, random)) : 0;
    }

    internal BattleActionDefinition SpellDefinition(byte magic)
    {
        return assets.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == magic);
    }

    private Ff7BattleGuestPhysicalHit ApplyDrawCastScale(Ff7BattleGuestPhysicalHit description)
    {
        BattleDrawCastRule scale = encounter.DrawPolicy.Rules?.Cast ?? BattleDrawCastRule.Original;
        return description with { Attack = description.Attack with { RandomScale = new(scale.RandomMask, scale.RandomBias, scale.Divisor) { SkipRandomRoll = !scale.ConsumeRandom } } };
    }

    internal static bool IsAvailableDrawSource(Ff7BattleAiActor actor)
    {
        return actor.Slot >= 4 && (actor.Conditions & 8) != 0 && Ff7GuestBattleStatuses.IsLivingTarget(actor, allowsPetrify: true);
    }

    private bool CanDrawSelection(int slot, Ff7EnemyDrawSlot selection)
    {
        return selection.IsGuardianForce ? !encounter.Working.IsGuardianRemoved(selection.MagicId - 64) && !encounter.GuardianProgress.GuardianAcquired(encounter.Working, selection.MagicId - 64) : encounter.CanDraw(slot, selection.MagicId);
    }

    private bool OperationAvailable(ushort ability, int target)
    {
        if (IsTaunt(ability))
        {
            return kit.Commands.Contains(EngineGuardianAbilities.TauntCommand) && target >= 4 &&
                host.Actors.Any(actor => actor.Actor.Slot == target && (actor.Actor.Conditions & 8) != 0 && Ff7GuestBattleStatuses.IsLivingTarget(actor.Actor, allowsPetrify: false));
        }
        if (IsMonsterOperation(ability))
        {
            return MonsterOperationAvailable(ability, target);
        }
        if (IsProcessInvocation(ability))
        {
            return ProcessInvocationUnsupportedReason(ReadOriginAbilities().Single(choice => choice.Key == ability)) is null;
        }
        if (target < 4 || !host.Actors.Any(actor => actor.Actor.Slot == target && IsAvailableDrawSource(actor.Actor)))
        {
            return false;
        }
        if (ability == ScanMagicId)
        {
            return kit.Commands.Contains((byte)2) && (MagicStock(ability) > 0 || host.GuestMagicPrepaidAbility(ActorSlot) == ability);
        }
        byte magic = (byte)(ability & 255);
        return kit.Commands.Contains((byte)6) && host.EnemyExtension(target)?.DrawSlots.Any(slot => slot.MagicId == magic && CanDrawSelection(target, slot)) == true;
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
        if (IsTaunt(ability))
        {
            host.ProvokeEnemy(ActorSlot, targetSlot);
            return "Taunt";
        }
        Ff7ResolvedEnemyExtension source = host.EnemyExtension(targetSlot)!;
        byte magic = (byte)(ability & 255);
        Ff7EnemyDrawSlot slot = source.DrawSlots.Single(entry => entry.MagicId == magic);
        if (slot.IsGuardianForce)
        {
            int id = magic - 64;
            encounter.GuardianProgress = encounter.GuardianProgress.WithDrawnGuardian(new(id, kit.RecordRow, host.Formation.FormationId, targetSlot));
            completedDrawStock = ability;
            string name = encounter.ReadGuardianName?.Invoke(id) ?? GameNames.DefaultName(GameNames.GuardianForceSubject(id));
            return $"Acquired {name}.";
        }
        BattleActionDefinition spell = SpellDefinition(magic);
        int quantity = DrawQuantity(source, slot, spell, nextRandomByte());
        encounter.Working = NativeBattleDrawRules.Resolve(encounter.Working, kit.RecordRow, magic, quantity, false, out MagicStockMutation? mutation);
        MagicStockMutation result = mutation ?? throw new InvalidDataException("Stock Draw requires its inventory receipt.");
        if (quantity > 0)
        {
            encounter.CommittedSpells = encounter.CommittedSpells.Add(new(encounter.NextOrdinal++, magic, kit.RecordRow, quantity));
            completedDrawStock = ability;
        }
        if (result.Accepted > 0)
        {
            encounter.ConsumeDrawSource(targetSlot, magic);
            encounter.DiscoverDrawMagic(magic);
        }
        encounter.ReprojectKits(ActorSlot);
        return quantity == 0 ? "Draw failed." : result.Accepted == 0 ? "No room to stock this magic." : $"Drew {result.Accepted} {spell.DisplayName ?? spell.Name}.";
    }
}
