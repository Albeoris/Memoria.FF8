using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7GuestCommandMenuCacheTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BattleActorViewTracksItsOwnArrayAndGuestSlotReadsDoNotMaterializeBindings(bool bindGuest)
    {
        using Fixture fixture = new(bindGuest: bindGuest);
        Ff7BattleSession battle = fixture.Battle;
        IReadOnlyList<Ff7BattleActorState> view = battle.Actors;
        bool correct = true;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int pass = 0; pass < 256; pass++)
        {
            correct &= ReferenceEquals(view, battle.Actors) && battle.IsGuestVitalsSlot(0) == bindGuest && !battle.IsGuestVitalsSlot(4);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(correct);
        Assert.Equal(0L, bytes);
        Assert.True(((IList<Ff7BattleActorState>)view).IsReadOnly);

        Ff7BattleActorState[] source = fixture.State.Actors;
        int enemyIndex = Array.FindIndex(source, actor => actor.Actor.Slot == 4);
        Ff7BattleActorState enemy = source[enemyIndex];
        source[enemyIndex] = enemy with { Actor = enemy.Actor with { HitPoints = 73 } };
        Assert.Same(view, battle.Actors);
        Assert.Equal(73u, view.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints);
        fixture.ChangeActor(4, actor => actor with { Actor = actor.Actor with { HitPoints = 58 } });
        Assert.NotSame(view, battle.Actors);
        Assert.Equal(58u, battle.Actors.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints);
        Assert.Equal(73u, view.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints);
    }

    [Fact]
    public void NativePlayerMenuReusesItsReadOnlyViewAndRefreshesInPlaceChangesBeforeSubmission()
    {
        using Fixture fixture = new(bindGuest: false);
        Ff7BattleSession battle = fixture.Battle;
        IReadOnlyList<Ff7BattleCommandOption> menu = battle.PlayerMenuCommands(0);
        Assert.Equal(2, Assert.Single(menu, option => option.Command == Ff7BattleCommand.Item && option.Argument == 0).Cost);
        Assert.NotEqual(0, Assert.Single(menu, option => option.Command == Ff7BattleCommand.Attack).ValidTargets & (1 << 4));
        battle.PlayerMenuCommands(0);
        long start = GC.GetAllocatedBytesForCurrentThread();
        bool reused = true;
        for (int i = 0; i < 256; i++)
        {
            reused &= ReferenceEquals(menu, battle.PlayerMenuCommands(0));
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.True(reused);
        Assert.Equal(0, allocated);
        Assert.True(((IList<Ff7BattleCommandOption>)menu).IsReadOnly);

        fixture.State.Inventory[0] = new(0, 3);
        IReadOnlyList<Ff7BattleCommandOption> updated = battle.PlayerMenuCommands(0);
        Assert.Equal(3, Assert.Single(updated, option => option.Command == Ff7BattleCommand.Item && option.Argument == 0).Cost);
        Assert.Equal(2, Assert.Single(menu, option => option.Command == Ff7BattleCommand.Item && option.Argument == 0).Cost);
        fixture.ChangeActor(4, actor => actor with { Actor = actor.Actor with { HitPoints = 0, Statuses = 1 } });
        Assert.False(battle.Submit(0, Ff7BattleCommand.Attack, 0, 1 << 4));
        Assert.DoesNotContain(battle.PlayerMenuCommands(0), option => option.Command == Ff7BattleCommand.Attack && (option.ValidTargets & (1 << 4)) != 0);
        fixture.ChangeActor(4, actor => actor with { Actor = actor.Actor with { HitPoints = 100, Statuses = 0 } });
        Assert.NotEqual(0, Assert.Single(battle.PlayerMenuCommands(0), option => option.Command == Ff7BattleCommand.Attack).ValidTargets & (1 << 4));
        Assert.True(battle.Submit(0, Ff7BattleCommand.Attack, 0, 1 << 4));
        Assert.Empty(battle.PlayerMenuCommands(0));
    }

    [Fact]
    public void PlayerMenuRetainsGuestUnsupportedOptionsAcrossAutomaticQueries()
    {
        using Fixture fixture = new();
        fixture.ChangeActor(0, actor => actor with { Actor = actor.Actor with { Statuses = 0x80 } });
        IReadOnlyList<Ff7BattleCommandOption> player = fixture.Battle.PlayerMenuCommands(0);
        Ff7BattleCommandOption unsupported = Ability(player);
        Assert.Equal("The character's current status prevents using this ability.", unsupported.UnsupportedReason);
        Assert.Same(unsupported, Ability(fixture.Battle.Commands(0)));
        fixture.Battle.AutoPlayCommands(0);
        Assert.Same(player, fixture.Battle.PlayerMenuCommands(0));
        fixture.Guest.StateToken = new();
        Assert.NotSame(player, fixture.Battle.PlayerMenuCommands(0));
    }

    [Fact]
    public void LiveLearnedLimitBytesInvalidateTheNativeMenuAndSubmission()
    {
        using Fixture fixture = new(bindGuest: false);
        var characters = (Ff7CharacterState?[])typeof(Ff7BattleSession).GetField("characters", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Battle)!;
        byte[] record = characters[0]!.NativeRecord;
        record[14] = 1;
        record[34] = 1;
        fixture.ChangeActor(0, actor => actor with { LimitGauge = byte.MaxValue });
        IReadOnlyList<Ff7BattleCommandOption> learned = fixture.Battle.PlayerMenuCommands(0);
        Assert.Equal((ushort)0x80, Assert.Single(learned, option => option.Command == Ff7BattleCommand.Limit).Argument);
        record[34] = 0;
        Assert.DoesNotContain(fixture.Battle.PlayerMenuCommands(0), option => option.Command == Ff7BattleCommand.Limit);
        Assert.False(fixture.Battle.Submit(0, Ff7BattleCommand.Limit, 0x80, 1 << 4));
    }

    [Fact]
    public void LiveEquipmentRebuildsTheSpellSummonAndCommandGrantCatalogs()
    {
        using Fixture fixture = new(bindGuest: false);
        Ff7BattleSession battle = fixture.Battle;
        var characters = (Ff7CharacterState?[])typeof(Ff7BattleSession).GetField("characters", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(battle)!;
        byte[] record = characters[0]!.NativeRecord;
        byte[] equipped = record.AsSpan(64, 64).ToArray();
        IReadOnlyList<Ff7BattleCommandOption> initial = battle.PlayerMenuCommands(0);
        Ff7BattleCommandOption spell = initial.First(option => option.Command == Ff7BattleCommand.Magic);
        Assert.DoesNotContain(initial, option => option.Command == Ff7BattleCommand.Summon);
        Assert.DoesNotContain(battle.NativeCommandGrants(0), grant => grant.Command == (byte)Ff7BattleCommand.Sense);

        ReadOnlyMemory<byte> nativeMateria = fixture.Kernel.Single(section => section.Type == 8).Data;
        int Materia(int category, int first)
        {
            return Enumerable.Range(0, nativeMateria.Length / 20).First(id => (nativeMateria.Span[id * 20 + 13] & 15) == category && nativeMateria.Span[id * 20 + 14] == first);
        }
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), checked((uint)Materia(6, (int)Ff7BattleCommand.Sense)));
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), checked((uint)Materia(11, 0x38)));
        IReadOnlyList<Ff7BattleCommandOption> changed = battle.PlayerMenuCommands(0);
        Assert.DoesNotContain(changed, option => option.Command == Ff7BattleCommand.Magic);
        Assert.Contains(changed, option => option.Command == Ff7BattleCommand.Sense);
        Assert.Contains(changed, option => option.Command == Ff7BattleCommand.Summon && option.Argument == 0x38 && option.RemainingUses == 1);
        ushort spellTarget = checked((ushort)(spell.ValidTargets & -spell.ValidTargets));
        Assert.False(battle.Submit(0, Ff7BattleCommand.Magic, spell.Argument, spellTarget));

        equipped.CopyTo(record, 64);
        Assert.Equal(initial, battle.PlayerMenuCommands(0));
        Assert.DoesNotContain(battle.NativeCommandGrants(0), grant => grant.Command == (byte)Ff7BattleCommand.Sense);
    }

    [Fact]
    public void PendingGuestTargetsAreDisplayedWithoutAdmissionOrSpendingAndRefreshOnPublication()
    {
        using Fixture fixture = new();
        fixture.Guest.CapabilityPending = true;
        Ff7BattleSession battle = fixture.Battle;
        byte[] before = JsonSerializer.SerializeToUtf8Bytes(battle.Capture());
        IReadOnlyList<Ff7BattleCommandOption> menu = battle.PlayerMenuCommands(0);
        Ff7BattleCommandOption option = Ability(menu);
        Assert.True(option.CapabilityPending);
        Assert.Null(option.UnsupportedReason);
        Assert.NotEqual(0, option.CandidateTargets!.Value & (1 << 4));
        Assert.Equal(0, option.ValidTargets);
        Assert.True(battle.IsGuestTargetCapabilityPending(0, Ff7BattleCommand.Magic, 1, 4));
        Assert.False(battle.Submit(0, Ff7BattleCommand.Magic, 1, 1 << 4));
        Assert.Same(menu, battle.PlayerMenuCommands(0));
        Assert.Equal(before, JsonSerializer.SerializeToUtf8Bytes(battle.Capture()));
        Assert.Equal(4, fixture.Guest.MagicStock(1));

        fixture.Guest.CapabilityPending = false;
        fixture.Guest.StateToken = new();
        Assert.False(Ability(battle.PlayerMenuCommands(0)).CapabilityPending);
        Assert.False(battle.IsGuestTargetCapabilityPending(0, Ff7BattleCommand.Magic, 1, 4));
        Assert.True(battle.Submit(0, Ff7BattleCommand.Magic, 1, 1 << 4));
        Assert.False(battle.Submit(0, Ff7BattleCommand.Magic, 1, 1 << 4));
        Assert.Single(battle.Capture().Queue.Ready, command => command is { GuestAttack: true, GuestAbility: 1 });
    }

    [Fact]
    public void ReplacingTheGuestProviderInvalidatesTheMenuEvenWhenItsTokenIsUnchanged()
    {
        using Fixture fixture = new();
        IReadOnlyList<Ff7BattleCommandOption> menu = fixture.Battle.PlayerMenuCommands(0);
        Probe replacement = new(fixture.Guest.EncounterId) { StateToken = fixture.Guest.StateToken, AllowTarget = false };
        var providers = (IFf7BattleGuestAttack?[])typeof(Ff7BattleSession).GetField("guestAttacks", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Battle)!;
        providers[0] = replacement;
        IReadOnlyList<Ff7BattleCommandOption> updated = fixture.Battle.PlayerMenuCommands(0);
        Assert.NotSame(menu, updated);
        Assert.NotEqual(0, Ability(menu).ValidTargets);
        Assert.Equal(0, Ability(updated).ValidTargets);
        Assert.False(fixture.Battle.Submit(0, Ff7BattleCommand.Magic, 1, 1 << 4));
    }

    [Fact]
    public void LoadedAttackRowsPreserveQueuedResolvedAndSpecialRecordSelection()
    {
        using Fixture fixture = new(bindGuest: false);
        Ff7BattleSession battle = fixture.Battle;
        MethodInfo lookup = typeof(Ff7BattleSession).GetMethod("ReadCommandAttack", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Type role = lookup.GetParameters()[1].ParameterType;
        Ff7BattleAttack? Read(Ff7BattleQueuedCommand command, string selection)
        {
            return (Ff7BattleAttack?)lookup.Invoke(battle, [command, Enum.Parse(role, selection)]);
        }
        Ff7BattleAttack NativeKernel(int index)
        {
            return Ff7BattleAttack.Read(fixture.Kernel[1].Data.Span.Slice(index * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize));
        }

        Ff7BattleQueuedCommand spell = new(2, 0, (byte)Ff7BattleCommand.Magic, 0, 0x30, AttackId: 1);
        Assert.NotEqual(NativeKernel(0), NativeKernel(1));
        Assert.Equal(NativeKernel(0), Read(spell, "Queued"));
        Assert.Equal(NativeKernel(1), Read(spell, "ResolvedImpact"));
        Assert.Same(Read(spell, "Queued"), Read(spell, "Damage"));
        Assert.Same(Read(spell, "ResolvedImpact"), Read(spell with { Argument = 1 }, "Queued"));
        Ff7BattleQueuedCommand summon = spell with { CommandId = (byte)Ff7BattleCommand.Summon, Argument = 0x38, AttackId = 0x39 };
        Assert.Equal(NativeKernel(0x38), Read(summon, "Queued"));
        Assert.Equal(NativeKernel(0x39), Read(summon, "ResolvedImpact"));
        Assert.Equal(NativeKernel(0x48), Read(spell with { CommandId = (byte)Ff7BattleCommand.EnemySkill }, "ResolvedImpact"));
        SceneBattleAttack enemy = battle.Data.Attacks.First();
        Assert.Same(enemy.Data, Read(spell with { CommandId = 0x20, Argument = checked((ushort)enemy.Slot), AttackId = enemy.Id }, "Queued"));
        Assert.Equal(Ff7NativeBattleActionResolver.ReadItem(0, fixture.Kernel), Read(spell with { CommandId = (byte)Ff7BattleCommand.Item }, "Damage"));
        Assert.Same(fixture.Limits[0], Read(spell with { CommandId = (byte)Ff7BattleCommand.Limit, Argument = 0x80 }, "Queued"));
        Assert.Null(Read(spell with { CommandId = (byte)Ff7BattleCommand.Attack }, "Queued"));
        Assert.IsType<ArgumentOutOfRangeException>(Assert.Throws<TargetInvocationException>(() => Read(spell with { Argument = ushort.MaxValue }, "Queued")).InnerException);
        Assert.Null(Read(spell with { CommandId = (byte)Ff7BattleCommand.Item, Argument = 128 }, "Queued"));
        Assert.Equal("FFVII action references a non-battle item.", Assert.IsType<InvalidDataException>(Assert.Throws<TargetInvocationException>(() => Read(spell with { CommandId = (byte)Ff7BattleCommand.Item, Argument = 128 }, "Damage")).InnerException).Message);
    }

    [Fact]
    public void ManualOffensiveSelectionAfterAutomaticQueryFallsBackToFullValidation()
    {
        using Fixture fixture = new();
        fixture.Guest.ExpandedCatalog = true;
        Assert.DoesNotContain(fixture.Battle.AutoPlayCommands(0), command => command.Command == Ff7BattleCommand.Magic && command.Argument == 1);
        Assert.True(fixture.Battle.Submit(0, Ff7BattleCommand.Magic, 1, 1 << 4));
        Assert.True(fixture.Guest.FullCatalogReads > 0);
        Assert.True(fixture.Guest.AbilitySupportCalls.GetValueOrDefault((ushort)1) > 0);
        Assert.Contains(fixture.Battle.Capture().Queue.Ready, command => command is { GuestAttack: true, GuestAbility: 1 });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HealingTargetAdmissionAndNativeSubmissionPreserveAutomaticScope(bool doubleCast)
    {
        using Fixture fixture = new(doubleCast);
        fixture.Guest.ExpandedCatalog = true;
        fixture.ChangeActor(0, actor => actor with { Actor = actor.Actor with { HitPoints = 100, MaxHitPoints = 486 } });
        byte[] random = JsonSerializer.SerializeToUtf8Bytes(fixture.Battle.Capture().Random);
        var selected = Ff7Scene.PlanAutoPlayBattleCommand(fixture.Battle.AutoPlayCommands(0), fixture.Battle.Actors, (command, target) => fixture.Battle.GuestAbilityTargetUnsupportedReason(0, command.Command, command.Argument, target) is null, (command, target) => fixture.Battle.DescribeRecovery(0, command, target));
        Assert.NotNull(selected);
        Assert.Equal(Ff7BattleCommand.Magic, selected.Value.Command.Command);
        Assert.Equal((ushort)2, selected.Value.Command.Argument);
        Assert.True(fixture.Battle.Submit(0, selected.Value.Command.Command, selected.Value.Command.Argument, Ff7Scene.AutoPlayBattleTargetMask(selected.Value.Command, selected.Value.TargetSlot)));
        Assert.Equal(0, fixture.Guest.FullCatalogReads);
        Assert.Equal(0, fixture.Guest.AbilitySupportCalls.GetValueOrDefault((ushort)1));
        Assert.True(fixture.Guest.AbilitySupportCalls.GetValueOrDefault((ushort)2) > 0);
        Ff7BattleSnapshot submitted = fixture.Battle.Capture();
        Assert.Equal(random, JsonSerializer.SerializeToUtf8Bytes(submitted.Random));
        Assert.Contains(submitted.Queue.Ready, command => command is { GuestAttack: true, GuestAbility: 2 });
        Assert.Equal(doubleCast ? 1 : 0, submitted.GuestMagicSequences.Length);
        Assert.Equal(4, fixture.Guest.MagicStock(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutomaticScopeRefreshesForTargetAndOriginStatusChanges(bool originStatus)
    {
        using Fixture fixture = new();
        fixture.Guest.ExpandedCatalog = true;
        IReadOnlyList<Ff7BattleCommandOption> first = fixture.Battle.AutoPlayCommands(0);
        fixture.ChangeActor(0, actor => originStatus ? actor with { OriginSavedStatuses = Ff7OriginSavedStatusRules.Zombie } : actor with { Actor = actor.Actor with { HitPoints = 100, MaxHitPoints = 486 } });
        IReadOnlyList<Ff7BattleCommandOption> refreshed = fixture.Battle.AutoPlayCommands(0);
        Assert.NotSame(first, refreshed);
        var automatic = Ff7Scene.PlanAutoPlayBattleCommand(refreshed, fixture.Battle.Actors, targetSupported: (command, target) => fixture.Battle.GuestAbilityTargetUnsupportedReason(0, command.Command, command.Argument, target) is null, recoveryKind: (command, target) => fixture.Battle.DescribeRecovery(0, command, target));
        Assert.Equal(0, fixture.Guest.FullCatalogReads);
        Assert.Equal(0, fixture.Guest.AbilitySupportCalls.GetValueOrDefault((ushort)1));
        var full = Ff7Scene.PlanAutoPlayBattleCommand(fixture.Battle.Commands(0), fixture.Battle.Actors, targetSupported: (command, target) => fixture.Battle.GuestAbilityTargetUnsupportedReason(0, command.Command, command.Argument, target) is null, recoveryKind: (command, target) => fixture.Battle.DescribeRecovery(0, command, target));
        Assert.Equal(full, automatic);
    }

    [Theory]
    [InlineData("healthy")]
    [InlineData("injured")]
    [InlineData("revive")]
    [InlineData("zombie")]
    public void AutomaticScopePreservesFullMenuDecisionWithoutOffensiveAbilityProbes(string condition)
    {
        using Fixture fixture = new(knockedOutAlly: condition == "revive");
        fixture.Guest.ExpandedCatalog = true;
        fixture.Guest.OriginItems = true;
        if (condition == "injured")
        {
            fixture.ChangeActor(0, actor => actor with { Actor = actor.Actor with { HitPoints = 100, MaxHitPoints = 486 } });
        }
        if (condition == "zombie")
        {
            fixture.ChangeActor(0, actor => actor with { OriginSavedStatuses = Ff7OriginSavedStatusRules.Zombie });
        }
        byte[] before = JsonSerializer.SerializeToUtf8Bytes(fixture.Battle.Capture());
        IReadOnlyList<Ff7BattleCommandOption> scoped = fixture.Battle.AutoPlayCommands(0);
        var automatic = Ff7Scene.PlanAutoPlayBattleCommand(scoped, fixture.Battle.Actors, targetSupported: (command, target) => fixture.Battle.GuestAbilityTargetUnsupportedReason(0, command.Command, command.Argument, target) is null, recoveryKind: (command, target) => fixture.Battle.DescribeRecovery(0, command, target));
        Assert.Equal(0, fixture.Guest.FullCatalogReads);
        Assert.Equal(0, fixture.Guest.AbilitySupportCalls.GetValueOrDefault((ushort)1));
        Assert.True(fixture.Guest.AbilitySupportCalls.GetValueOrDefault((ushort)2) > 0);
        if (condition == "revive")
        {
            Assert.True(fixture.Guest.AbilitySupportCalls.GetValueOrDefault((ushort)3) > 0);
            Assert.Equal((ushort)3, automatic!.Value.Command.Argument);
            Assert.Equal(1, automatic.Value.TargetSlot);
        }
        Assert.Same(scoped, fixture.Battle.AutoPlayCommands(0));
        IReadOnlyList<Ff7BattleCommandOption> full = fixture.Battle.Commands(0);
        var manualContext = Ff7Scene.PlanAutoPlayBattleCommand(full, fixture.Battle.Actors, targetSupported: (command, target) => fixture.Battle.GuestAbilityTargetUnsupportedReason(0, command.Command, command.Argument, target) is null, recoveryKind: (command, target) => fixture.Battle.DescribeRecovery(0, command, target));
        Assert.Equal(manualContext, automatic);
        Assert.True(fixture.Guest.AbilitySupportCalls.GetValueOrDefault((ushort)1) > 0);
        Assert.Equal(before, JsonSerializer.SerializeToUtf8Bytes(fixture.Battle.Capture()));
        Assert.Equal(4, fixture.Guest.MagicStock(2));
        Assert.Equal(2, fixture.Guest.ItemStock(73));
        fixture.State = fixture.State with { Actors = fixture.State.Actors.Select(actor => actor.Actor.Slot >= 4 ? actor with { Actor = actor.Actor with { HitPoints = 0, Statuses = 1 } } : actor).ToArray() };
        IReadOnlyList<Ff7BattleCommandOption> changed = fixture.Battle.AutoPlayCommands(0);
        Assert.NotSame(scoped, changed);
        Assert.Equal((ushort)0, Assert.Single(changed, option => option.Command == Ff7BattleCommand.Attack).ValidTargets);
    }

    [Fact]
    public void UnchangedCombatInputsReuseOptionsAcrossMenuFrames()
    {
        using Fixture fixture = new();
        IReadOnlyList<Ff7BattleCommandOption> first = fixture.Battle.Commands(0);
        int supports = fixture.Guest.SupportCalls;
        for (int frame = 0; frame < 10; frame++)
        {
            fixture.State = fixture.State with
            {
                Tick = fixture.State.Tick + 1,
                Actors = fixture.State.Actors.Select(actor => actor with { Gauge = (ushort)(actor.Gauge ^ 1) }).ToArray()
            };
            Assert.Same(first, fixture.Battle.Commands(0));
        }
        Assert.Equal(1, fixture.Guest.AbilityReads);
        Assert.Equal(supports, fixture.Guest.SupportCalls);
        Assert.NotEqual(0, supports);
    }

    [Theory]
    [InlineData("hp")]
    [InlineData("status")]
    [InlineData("conditions")]
    [InlineData("mp")]
    [InlineData("source-status")]
    [InlineData("origin-saved-status")]
    [InlineData("parameter-status")]
    [InlineData("parameter-initialized")]
    [InlineData("inventory")]
    [InlineData("all-uses")]
    [InlineData("token")]
    public void MeaningfulChangesRefreshOptionsAndTargetMasks(string change)
    {
        using Fixture fixture = new();
        IReadOnlyList<Ff7BattleCommandOption> first = fixture.Battle.Commands(0);
        Assert.Equal((ushort)0x10, Ability(first).ValidTargets);
        switch (change)
        {
            case "hp":
                fixture.ChangeActor(4, actor => actor with { Actor = actor.Actor with { HitPoints = 0 } });
                break;
            case "status":
                fixture.ChangeActor(4, actor => actor with { Actor = actor.Actor with { Statuses = 1 } });
                break;
            case "conditions":
                fixture.ChangeActor(4, actor => actor with { Actor = actor.Actor with { Conditions = actor.Actor.Conditions & ~8u } });
                break;
            case "mp":
                fixture.ChangeActor(4, actor => actor with { Actor = actor.Actor with { MagicPoints = 0 } });
                break;
            case "source-status":
                fixture.ChangeActor(0, actor => actor with { Actor = actor.Actor with { Statuses = 0x80 } });
                break;
            case "origin-saved-status":
                fixture.ChangeActor(4, actor => actor with { OriginSavedStatuses = Ff7OriginSavedStatusRules.Zombie });
                break;
            case "parameter-status":
                fixture.ChangeActor(4, actor => actor with { ParameterStatus = new(Ff7GuestBattleStatuses.OriginDefenseReduction, 32, 100, 100) });
                break;
            case "parameter-initialized":
                fixture.ChangeActor(4, actor => actor with { ParameterStatusInitialized = !actor.ParameterStatusInitialized });
                break;
            case "inventory":
                fixture.State.Inventory[0] = new(0, 3);
                break;
            case "all-uses":
                fixture.State.Actors.Single(actor => actor.Actor.Slot == 0).AllUses![42] = 2;
                break;
            case "token":
                fixture.Guest.StateToken = new();
                fixture.Guest.AllowTarget = false;
                break;
        }
        IReadOnlyList<Ff7BattleCommandOption> refreshed = fixture.Battle.Commands(0);
        Assert.NotSame(first, refreshed);
        Assert.Equal(2, fixture.Guest.AbilityReads);
        if (change is "hp" or "status" or "conditions" or "mp" or "token")
        {
            Assert.Equal((ushort)0, Ability(refreshed).ValidTargets);
        }
        if (change == "source-status")
        {
            Assert.NotNull(Ability(refreshed).UnsupportedReason);
        }
        if (change == "inventory")
        {
            Assert.Equal(2, Assert.Single(first, option => option.Command == Ff7BattleCommand.Item && option.Argument == 0).Cost);
            Assert.Equal(3, Assert.Single(refreshed, option => option.Command == Ff7BattleCommand.Item && option.Argument == 0).Cost);
        }
        Assert.Same(refreshed, fixture.Battle.Commands(0));
    }

    [Fact]
    public void LosingReadinessOrChangingTheRequestedOwnerClearsTheMenu()
    {
        using Fixture fixture = new();
        IReadOnlyList<Ff7BattleCommandOption> first = fixture.Battle.Commands(0);
        Assert.Empty(fixture.Battle.Commands(1));
        IReadOnlyList<Ff7BattleCommandOption> next = fixture.Battle.Commands(0);
        Assert.NotSame(first, next);
        fixture.ChangeActor(0, actor => actor with { AwaitingTurn = false });
        Assert.Empty(fixture.Battle.Commands(0));
        fixture.ChangeActor(0, actor => actor with { AwaitingTurn = true });
        Assert.NotSame(next, fixture.Battle.Commands(0));
        Assert.Equal(3, fixture.Guest.AbilityReads);
    }

    [Fact]
    public void ProvidersWithoutATokenRemainLive()
    {
        using Fixture fixture = new();
        fixture.Guest.StateToken = null;
        IReadOnlyList<Ff7BattleCommandOption> first = fixture.Battle.Commands(0);
        fixture.Guest.AllowTarget = false;
        IReadOnlyList<Ff7BattleCommandOption> next = fixture.Battle.Commands(0);
        Assert.NotSame(first, next);
        Assert.Equal(2, fixture.Guest.AbilityReads);
        Assert.Equal((ushort)0x10, Ability(first).ValidTargets);
        Assert.Equal((ushort)0, Ability(next).ValidTargets);
    }

    [Fact]
    public void SupportMemoizationDuringConstructionRetainsTheCompletedToken()
    {
        using Fixture fixture = new();
        fixture.Guest.RefreshTokenOnSupport = true;
        IReadOnlyList<Ff7BattleCommandOption> first = fixture.Battle.Commands(0);
        Assert.Same(first, fixture.Battle.Commands(0));
        Assert.Equal(1, fixture.Guest.AbilityReads);
    }

    [Fact]
    public void RecoveryDescriptionsPreserveNativeSnapshotRngAndGuestStockWithoutPreparingCommands()
    {
        using Fixture fixture = new();
        Ff7BattleCommandOption nativeItem = Assert.Single(fixture.Battle.Commands(0), option => option.Command == Ff7BattleCommand.Item && option.Argument == 0);
        byte[] nativeBefore = JsonSerializer.SerializeToUtf8Bytes(fixture.Battle.Capture());
        Assert.Equal(Ff7BattleRecoveryKind.HitPoints, fixture.Battle.DescribeRecovery(0, nativeItem, 0));
        Assert.Equal(nativeBefore, JsonSerializer.SerializeToUtf8Bytes(fixture.Battle.Capture()));

        fixture.Guest.Recovery = true;
        fixture.Guest.OriginItems = true;
        fixture.Guest.StateToken = new();
        IReadOnlyList<Ff7BattleCommandOption> commands = fixture.Battle.Commands(0);
        Ff7BattleCommandOption magic = Assert.Single(commands, option => option.Command == Ff7BattleCommand.Magic);
        Ff7BattleCommandOption item = Assert.Single(commands, option => option.Command == Ff7BattleCommand.Item);
        Ff7BattleSnapshot before = fixture.Battle.Capture();
        byte[] saved = JsonSerializer.SerializeToUtf8Bytes(before);
        int magicStock = fixture.Guest.MagicStock(magic.Argument);
        int itemStock = fixture.Guest.ItemStock(item.Argument);
        for (int query = 0; query < 3; query++)
        {
            Assert.Equal(Ff7BattleRecoveryKind.HitPoints, fixture.Battle.DescribeRecovery(0, magic, 0));
            Assert.Equal(Ff7BattleRecoveryKind.HitPoints, fixture.Battle.DescribeRecovery(0, item, 0));
            Assert.Equal(Ff7BattleRecoveryKind.None, fixture.Battle.DescribeRecovery(0, magic with { Argument = 100 }, 0));
        }
        Ff7BattleSnapshot after = fixture.Battle.Capture();
        Assert.Equal(saved, JsonSerializer.SerializeToUtf8Bytes(after));
        Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(before.Random), JsonSerializer.SerializeToUtf8Bytes(after.Random));
        Assert.Equal(magicStock, fixture.Guest.MagicStock(magic.Argument));
        Assert.Equal(itemStock, fixture.Guest.ItemStock(item.Argument));
    }

    private static Ff7BattleCommandOption Ability(IReadOnlyList<Ff7BattleCommandOption> options) => Assert.Single(options, option => option.Command == Ff7BattleCommand.Magic);

    private sealed class Fixture : IDisposable
    {
        private static readonly FieldInfo StateField = typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private readonly Ff7Session original;
        private readonly LgpArchive archive;
        private readonly LgpArchive magic;

        public Ff7BattleSession Battle { get; }
        public IReadOnlyList<KernelSection> Kernel { get; }
        public IReadOnlyList<Ff7BattleAttack> Limits { get; }
        public Probe Guest { get; }
        public Ff7BattleSnapshot State
        {
            get => (Ff7BattleSnapshot)StateField.GetValue(Battle)!;
            set => StateField.SetValue(Battle, value);
        }

        public Fixture(bool doubleCast = false, bool bindGuest = true, bool knockedOutAlly = false)
        {
            string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
            Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the installed original FFVII resources.");
            Ff7Installation installation = Ff7Installation.Discover(directory!);
            original = Ff7Session.NewGame(installation);
            Kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
            Limits = Ff7PcExecutableData.LoadBattleLimits(installation);
            Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
            SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(item => item.FormationId == 300);
            archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
            magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
            Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
            Ff7Progress progress = knockedOutAlly ? original.Progress with { Party = [0, 1, 255] } : original.Progress;
            Ff7BattleSession initial = new(formation, progress, Kernel, executable.NativeMateriaStatModifiers, 1, animations: animations, limits: Limits);
            Guid encounter = Guid.NewGuid();
            if (bindGuest)
            {
                initial.BindGuestVitals(new(encounter, new('A', 64), 0, 0, 0, 0, 486, 486, 6, 14, 24, 17) { OriginBattleStatuses = doubleCast ? 0x20000u : 0 });
            }
            Ff7BattleSnapshot snapshot = initial.Capture();
            Ff7InventorySlot[] inventory = [new(0, 2)];
            snapshot = snapshot with
            {
                Intro = null,
                Inventory = inventory,
                Economy = snapshot.Economy! with { Inventory = Ff7NativeBattleInventory.Create(inventory, Kernel) },
                Actors = snapshot.Actors.Select(actor => actor with { Gauge = actor.Actor.Slot == 0 ? ushort.MaxValue : (ushort)0, AwaitingTurn = actor.Actor.Slot == 0 }).ToArray()
            };
            Battle = new(formation, progress, Kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations, limits: Limits);
            // Exercise defensive copying of a mutable host input after validating the guest save contract.
            ChangeActor(0, actor => actor with { AllUses = new() { [42] = 1 } });
            ChangeActor(4, actor => actor with { Actor = actor.Actor with { HitPoints = 100, MaxHitPoints = 100, MagicPoints = 10, MaxMagicPoints = 10, Statuses = 0, Conditions = actor.Actor.Conditions | 8u } });
            if (knockedOutAlly)
            {
                ChangeActor(1, actor => actor with { Actor = actor.Actor with { HitPoints = 0, Statuses = actor.Actor.Statuses | 1 } });
            }
            Guest = new(encounter);
            if (bindGuest)
            {
                Battle.BindGuestAttack(Guest);
            }
            Assert.Equal(0, Battle.ReadyPlayer);
        }

        public void ChangeActor(int slot, Func<Ff7BattleActorState, Ff7BattleActorState> change)
        {
            State = State with { Actors = State.Actors.Select(actor => actor.Actor.Slot == slot ? change(actor) : actor).ToArray() };
        }

        public void Dispose()
        {
            magic.Dispose();
            archive.Dispose();
            original.Dispose();
        }
    }

    private sealed class Probe(Guid encounter) : IFf7BattleGuestAttack, IFf7BattleGuestAbilities, IFf7BattleGuestMagic, IFf7BattleGuestItems
    {
        public bool Recovery { get; set; }
        public bool ExpandedCatalog { get; set; }
        public Dictionary<ushort, int> AbilitySupportCalls { get; } = [];
        public bool OriginItems { get; set; }
        public object? StateToken { get; set; } = new();
        public bool AllowTarget { get; set; } = true;
        public bool CapabilityPending { get; set; }
        public bool RefreshTokenOnSupport { get; set; }
        public int AbilityReads { get; private set; }
        public int FullCatalogReads { get; private set; }
        public int SupportCalls { get; private set; }
        public int ActorSlot => 0;
        public Guid EncounterId => encounter;
        public Ff7BattleGuestInvocation? Invocation => null;
        public long HostTick => 0;
        public bool ContactPublished => false;
        public object? CommandMenuState => StateToken;
        public IReadOnlyList<Ff7BattleGuestAbility> Abilities
        {
            get
            {
                FullCatalogReads++;
                return ReadAbilityCatalog();
            }
        }

        private IReadOnlyList<Ff7BattleGuestAbility> ReadAbilityCatalog()
        {
            AbilityReads++;
            if (ExpandedCatalog)
            {
                return [new(Ff7BattleCommand.Magic, 1, "Offensive", 0x12, 4), new(Ff7BattleCommand.Magic, 2, "Healing", 0x10, 4), new(Ff7BattleCommand.Magic, 3, "Revival", 0, 4) { CanTargetDead = true }];
            }
            return [new(Ff7BattleCommand.Magic, 1, "Ability", Recovery ? (byte)0x10 : (byte)0x12, 4) { CapabilityPending = CapabilityPending }];
        }

        public IReadOnlyList<Ff7BattleGuestAbility> ReadAutoPlayAbilities() => ReadAbilityCatalog().Where(ability => Ff7BattleSession.ClassifyRecovery(DescribeMagic(ability.Ability).Attack) != Ff7BattleRecoveryKind.None).ToArray();
        public Ff7BattleGuestAbility? ReadAbility(Ff7BattleCommand command, ushort ability) => ReadAbilityCatalog().SingleOrDefault(choice => choice.Command == command && choice.Ability == ability);

        public bool Supports(Ff7BattleGuestAttackTarget target) => target.Native is not null;

        public bool IsTargetCapabilityPending(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target)
        {
            return CapabilityPending && command == Ff7BattleCommand.Magic && ability == 1 && target.Slot == 4;
        }

        public bool SupportsAbility(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target)
        {
            SupportCalls++;
            AbilitySupportCalls[ability] = AbilitySupportCalls.GetValueOrDefault(ability) + 1;
            if (RefreshTokenOnSupport)
            {
                StateToken = new();
            }
            if (ExpandedCatalog)
            {
                return AllowTarget && (ability == 3 ? target.Slot < 3 && target.Actor.HitPoints == 0 : ability == 2 ? target.Slot < 3 && target.Actor.HitPoints > 0 : target.Slot == 4 && target.Actor.MagicPoints > 0);
            }
            return !CapabilityPending && AllowTarget && (Recovery ? target.Slot == 0 && target.Actor.HitPoints > 0 : target.Slot == 4 && target.Actor.MagicPoints > 0);
        }

        public int MagicStock(ushort ability) => 4;
        public IReadOnlyList<ushort> MagicIds => ExpandedCatalog ? [(ushort)1, (ushort)2, (ushort)3] : [];
        public bool SupportsMagic(ushort ability, Ff7BattleGuestAttackTarget target) => SupportsAbility(Ff7BattleCommand.Magic, ability, target);
        public Ff7BattleGuestPhysicalHit DescribeMagic(ushort ability) => new(default, new(0x22, 8, 255, Healing: ExpandedCatalog ? ability != 1 : Recovery) { RequiresKnockedOutTarget = ExpandedCatalog && ability == 3 }, 0);
        public void PrepareMagic(Ff7BattleGuestPhysicalHit prepared) => throw new InvalidOperationException("A recovery description must not prepare magic.");
        public bool HasOriginItems => OriginItems;
        public IReadOnlyList<ushort> ItemIds => [73];
        public int ItemStock(ushort item) => 2;
        public bool SupportsItem(ushort item, Ff7BattleGuestAttackTarget target) => target.Slot == 0;
        public Ff7BattleGuestItemEffect DescribeItem(ushort item) => new(100);
        public void ReserveItem(Ff7BattleGuestItemSelection selection) => throw new InvalidOperationException("A recovery description must not reserve an item.");
        public void CancelItem(int target, ushort item) => throw new InvalidOperationException("A recovery description must not cancel an item.");
        public void PrepareItem(Ff7BattleGuestPhysicalHit prepared) => throw new InvalidOperationException("A recovery description must not prepare an item.");

        public void Begin(Ff7BattleGuestInvocation invocation, Ff7BattlePlacement source, Ff7BattleGuestAttackTarget target) => throw new InvalidOperationException("The menu must not start an action.");
        public Ff7BattleGuestAttackUpdate Advance(long hostTick) => new(null, true);
        public void AdvanceIdle(long hostTick, uint statuses, long? reactionTick)
        {
        }
    }
}
