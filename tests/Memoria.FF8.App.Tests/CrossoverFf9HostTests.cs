using System.Buffers.Binary;
using Memoria.Battle;
using Memoria.Battle.Profiles;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverFf9HostTests
{
    [Fact]
    public void SharedMasksRoundTripWithoutGivingUnknownBitsNewMeanings()
    {
        const uint seven = Ff7NativeBattleStatuses.Haste | Ff7NativeBattleStatuses.MagicBarrier | Ff7NativeBattleStatuses.Reflect | Ff7NativeBattleStatuses.Small | Ff7NativeBattleStatuses.SlowNumb;
        const BattleCondition nine = BattleCondition.Haste | BattleCondition.Shell | BattleCondition.Reflect | BattleCondition.Mini | BattleCondition.GradualPetrify;
        Assert.Equal((uint)nine, CrossoverFf9Affinity.NineStatuses(seven | Ff7NativeBattleStatuses.Frog));
        Assert.Equal(seven, CrossoverFf9Affinity.SevenStatuses((uint)(nine | BattleCondition.Trance)));
        Assert.Equal((ushort)0xCF, CrossoverFf9Affinity.ToEight(CrossoverFf9Affinity.FromEight(0xCF, 0), 0x80));
        Assert.Equal(BattleCondition.Float, CrossoverFf9Affinity.FromEight(0, Ff7GuestBattleStatuses.OriginFloat));
        Assert.Equal(0x1CF, CrossoverFf9Affinity.SevenElements(0xFF));
        Assert.Equal(0x7F, CrossoverFf9Affinity.NineElements(0x1FF));
        Assert.Equal(new Memoria.FF9.Formats.BattleElementDefense(1, 2, 4, 8), CrossoverFf9Host.Defense([900, 920, 820, 700, 800, 800, 800, 800]));
        int[] values = [900, 920, 820, 700, 800, 800, 800, 800];
        Assert.Equal(-20, CrossoverFf9Host.ElementPercent(values, 2, 0));
        Assert.Equal(80, CrossoverFf9Host.ElementPercent(values, 4, 0));
        Assert.Equal(200, CrossoverFf9Host.ElementPercent(values, 64, BattleCondition.Zombie));
        Assert.Null(CrossoverFf9Host.ElementPercent(values, 128, 0));
    }

    [Fact]
    public void SpellOperationsUseTheContactDescriptionAndSourceTargetFlags()
    {
        Ff7BattleDamageAction action = new(0x22, 38, 100) { Reflectable = true };
        BattleGuestCommand spell = CrossoverFf9Host.Spell("A", action, null, 0x80, 0x1E, 12);
        Assert.Null(spell.UnavailableReason);
        Assert.Equal(12, spell.Cost);
        Assert.Equal(5, spell.Attack.Cursor);
        Assert.Equal(32, spell.Attack.Element);
        Assert.Equal(9, spell.Attack.Program);
        Assert.True((spell.Attack.Category & 1) != 0);
        Ff7BattleAttack record = new(100, 0, 0, 1, 0, 0, 0, 0x10, 0, 0, 0, 0, 63, 255, 0, Ff7NativeBattleStatuses.Haste, 0, ushort.MaxValue);
        BattleGuestCommand haste = CrossoverFf9Host.Spell("B", Ff7BattleDamageAction.FromAttack(record), record, 0, record.TargetFlags, 1);
        Assert.Null(haste.UnavailableReason);
        Assert.Equal(BattleCondition.Haste, haste.Statuses);
        Assert.Equal(103, haste.Attack.Program);
        Assert.NotNull(CrossoverFf9Host.Spell("C", action, null, 0x10, 2, 0).UnavailableReason);
        Assert.NotNull(CrossoverFf9Host.Spell("D", action, record with { StatusMask = Ff7NativeBattleStatuses.Frog }, 0, 2, 0).UnavailableReason);
        BattleGuestCommand random = CrossoverFf9Host.Spell("E", action, null, 0, 0x96, 7);
        Assert.Null(random.UnavailableReason);
        Assert.True(random.RandomTarget);
        Assert.Equal(8, random.Attack.Cursor);
        BattleGuestCommand physical = CrossoverFf9Host.Spell("F", new(0x11, 25, 100, UsePhysicalStats: true, LongRange: false), null, 0, 0x12, 0);
        Assert.Null(physical.UnavailableReason);
        Assert.True(physical.RequiresReach);
        Assert.Equal(8, physical.Attack.Program);
        Assert.Equal(0, physical.Attack.Category & 2);
    }

    [Fact]
    public void OriginalTargetsKeepTheSelectionPoolAndContactPolicyAcrossHosts()
    {
        CombatTargeting self = Ff8BattleProfile.Targets(0x18);
        CombatTargeting everyone = Ff8BattleProfile.Targets(0x20);
        CombatTargeting random = Ff8BattleProfile.Targets(0x42);
        Assert.Equal(TargetScope.Self, self.Scope);
        Assert.Equal(TargetScope.Everyone, everyone.Scope);
        Assert.Equal(TargetScope.Random, random.Scope);
        Assert.Equal(13u, Ff9BattleProfile.Targets(self) & 15);
        Assert.Equal(12u, Ff9BattleProfile.Targets(everyone) & 15);
        Assert.Equal(8u, Ff9BattleProfile.Targets(random) & 15);
        Assert.Equal(0x10, CrossoverBattleAbilityRules.HostTargetFlags(0x18));
        Assert.Equal(4, CrossoverBattleAbilityRules.HostTargetFlags(0x20));
        Assert.Equal(0x16, CrossoverBattleAbilityRules.HostTargetFlags(0x42));
    }

    [Fact]
    public void LinkedCastsRespectNativePriorityAndRecoveryBounds()
    {
        Assert.Equal(60, Ff7NativeBattleDamage.LinkedDamage(100, true, true, false, 2));
        Assert.Equal(79, Ff7NativeBattleDamage.LinkedDamage(100, false, true, false, 2));
        const Ff7MateriaCommandEffect drains = Ff7MateriaCommandEffect.AbsorbHp | Ff7MateriaCommandEffect.AbsorbMp;
        Assert.Equal((25, 2), Ff7NativeBattleActionResolver.LinkedRecovery(drains, 250, 40, 4));
        Assert.Equal((-15, -1), Ff7NativeBattleActionResolver.LinkedRecovery(drains, -250, 15, 1));
        Assert.Equal((0, 0), Ff7NativeBattleActionResolver.LinkedRecovery(Ff7MateriaCommandEffect.None, 250, 40, 4));
        Assert.Equal(2, Ff7BattleSession.ContactCount(Ff7BattleCommand.DoubleCut, null));
        Assert.Equal(4, Ff7BattleSession.ContactCount(Ff7BattleCommand.FourCut, null));
        Assert.Equal(1, Ff7BattleSession.ContactCount(Ff7BattleCommand.Attack, null));
    }

    [Fact]
    public void InstalledSummonAndLinkedMateriaUseSourceChargesWithoutSpendingDuringSelection()
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(ix), "Select installed FFVII and FFIX resources.");
        Ff7Installation installation = Ff7Installation.Discover(vii!);
        using Ff7Session source = Ff7Session.NewGame(installation);
        Ff7SessionSave saved = source.Capture();
        var kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        byte[] materia = kernel[8].Data.ToArray();
        int[] ids = Enumerable.Range(0, materia.Length / 20).ToArray();
        int master = ids.Single(id => (materia[id * 20 + 13] & 15) == 12);
        int quadra = ids.Single(id => materia[id * 20 + 14] == 0x63 && (materia[id * 20 + 13] & 15) == 5);
        Ff7CharacterState[] members = saved.Progress.Characters.ToArray();
        byte[] record = members[0].NativeRecord.ToArray();
        record[15] = 0;
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), (uint)master);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), (uint)quadra);
        members[0] = members[0] with { NativeRecord = record };
        saved = saved with { Progress = saved.Progress with { Characters = members } };
        using Ff9Resources resources = new(ix!);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        CombinedSessionSave envelope = new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff7 = saved,
            Ff9Payload = session.Capture(),
            Mappings = [new(SessionGame.Ff9, 0, SessionGame.Ff7, 0, CharacterMappingAssociations.GuestProfile)]
        };
        LaunchOptions options = new() { Ff7GameDirectory = vii, Ff9GameDirectory = ix };
        using CrossoverAppearance? appearance = CrossoverAppearance.Create(envelope, options);
        CrossoverFf9Host visitors = CrossoverFf9Host.Attach(session, envelope, options, appearance);
        BattleGuest guest = Assert.IsType<BattleGuest>(visitors.Enter(session.Progress.Party.Members[0]));
        CrossoverFf7Guest origin = new(installation, saved, 0);
        Ff7BattleSummon summon = origin.Summons.First(entry => entry.Attack.AdditionalEffect == byte.MaxValue && entry.Attack.DamageCalculation == 0x22);
        Ff7LinkedCommandEffect link = Ff7NativeLinkedCommandEffects.ActionEntry(origin.Stats.LinkedCommandEffects, (byte)Ff7BattleCommand.Summon, summon.AttackId);
        Assert.True(link.QuadraMagicUses > 0);
        BattleGuestCommand option = Assert.Single(guest.Spells, spell => spell.Name == origin.SpellName(summon.AttackId));
        Assert.Null(option.UnavailableReason);
        Assert.Equal(8, option.Attack.Cursor);
        Assert.Equal(summon.Attack.CastingCost, option.Cost);
        Assert.Equal(summon.InitialUses + link.QuadraMagicUses, option.Stock!.Invoke());
        Assert.True(option.Spend!.Invoke());
        Assert.Equal(link.QuadraMagicCasts, option.ActivateLinks!.Invoke(true).Casts);
        Assert.Equal(summon.InitialUses + link.QuadraMagicUses - 1, option.Stock());
        Assert.Same(envelope, visitors.Current);
        BattleGuestCommand limit = Assert.Single(guest.Spells, spell => spell.Name == origin.LimitName(origin.Stats.LimitTechniques[0]));
        Assert.False(limit.Visible!.Invoke());
        Assert.False(limit.Spend!.Invoke());
        for (int i = 0; i < 10 && !limit.Visible(); i++)
        {
            guest.EnemyDamage!.Invoke(guest.Stats.MaxHp / 2, guest.Stats.MaxHp);
        }
        Assert.True(limit.Visible());
        Assert.Null(limit.UnavailableReason);
        Assert.True(limit.Spend());
        Assert.False(limit.Visible());
        guest.EnemyDamage!.Invoke(guest.Stats.MaxHp / 2, guest.Stats.MaxHp);
        visitors.Settle([new(0, guest.Stats.Hp, guest.Stats.Mp, 0, 0, 0)], false);
        Assert.True(visitors.Current.Ff7!.Progress.Characters[0].NativeRecord[15] > 0);
        Assert.Equal(0, saved.Progress.Characters[0].NativeRecord[15]);
    }

    [Fact]
    public void InstalledGuestsUseOneFormationAndSettleTheirOwnWorldOnce()
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(viii) && Directory.Exists(ix), "Select installed FFVII, FFVIII and FFIX resources.");
        using GameAssets game = new(viii!);
        using Ff9Resources resources = new(ix!);
        using Ff7Session source = Ff7Session.NewGame(Ff7Installation.Discover(vii!));
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        NativeCharacterVitals initial = game.ReadNewGameCharacterVitals().AcquireGuardianForce(2);
        int row = initial.FindPhysicalRow(0);
        NativeCharacterVital original = initial.Records[row];
        int magic = initial.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2) + 20;
        int guardian = initial.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)3) + 20;
        initial.Records[row] = original with { Junction = original.Junction with { Commands = (uint)(magic | guardian << 8), GuardianForces = 1u << 2 } };
        initial = initial.ChangeMagicStock(row, 1, 4, MagicOperationReason.ScriptReward, out _);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(initial) };
        CombinedSessionSave envelope = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff7 = source.Capture(),
            Ff9Payload = session.Capture(),
            Mappings = [new(SessionGame.Ff9, 0, SessionGame.Ff8, 0, CharacterMappingAssociations.GuestProfile), new(SessionGame.Ff9, 1, SessionGame.Ff7, 0, CharacterMappingAssociations.GuestProfile)]
        }, document);
        LaunchOptions options = new() { GameDirectory = viii!, Ff7GameDirectory = vii, Ff9GameDirectory = ix };
        using CrossoverAppearance? appearance = CrossoverAppearance.Create(envelope, options);
        CrossoverFf9Host visitors = CrossoverFf9Host.Attach(session, envelope, options, appearance);
        GameProgress progress = session.Progress;
        progress.Party.Slots = [0, -1, 1, 2];
        int dormant = progress.Party.Members[0].Hp;
        int previous = progress.Party.FieldMember(0).Hp;
        Assert.True(previous > 24);
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], seed: 26, retainEffectGraphics: false, guests: session.BattleGuests);
        Assert.Equal(2, battle.Units.Count(unit => unit.Guest != null));
        IBattleEventHost host = battle;
        foreach (BattleUnit unit in battle.Units)
        {
            host.WriteMember(unit.Slot, 40, unit.Slot == 0 ? ushort.MaxValue : 0);
        }
        for (int i = 0; i < 80 && battle.ReadySlot == null; i++)
        {
            battle.Tick();
        }
        Assert.Equal(0, battle.ReadySlot);
        Assert.Contains(battle.Units[0].Guest!.Spells, spell => spell.UnavailableReason == null && spell.Stock?.Invoke() == 4);
        host.WriteMember(0, 36, 24);
        host.WriteMember(1, 36, 35);
        SelectGuestOrder(battle, spell => spell.Stock?.Invoke() == 4);
        for (int i = 0; i < 600 && battle.Actions.Count == 0; i++)
        {
            battle.Tick();
        }
        Assert.Contains(battle.Actions, action => action.Kind == BattleActionKind.Spell && action.Slot == 0);
        Assert.Same(envelope, visitors.Current);
        foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
        {
            host.WriteMember(enemy.Slot, 36, 0);
        }
        for (int i = 0; i < 300 && !battle.Finished; i++)
        {
            battle.Tick();
        }
        Assert.True(battle.Rewards.Paid);
        CombinedSessionSave settled = visitors.Current;
        battle.Tick();
        Assert.Same(settled, visitors.Current);
        Assert.Equal(dormant, progress.Party.Members[0].Hp);
        Assert.Equal(24, progress.Party.FieldMember(0).Hp);
        Assert.Equal(35, settled.Ff7!.Progress.Characters.Single(character => character.Id == 0).HitPoints);
        NativeCharacterVitals result = CrossoverSaveAdapter.ReadFf8(settled).RestoreCharacterVitals(game.ReadNewGameCharacterVitals());
        Assert.Equal(24, result.Records[row].HitPoints.Minimum);
        Assert.Equal(3, result.GetMagicCount(row, 1));
        Assert.Empty(result.MagicSystem.Reservations);
        Assert.True(settled.Ff7.Progress.Characters[0].Experience > envelope.Ff7!.Progress.Characters[0].Experience);
        Assert.True(result.Records[row].Experience > original.Experience);
        Assert.True(result.IsGuardianAvailable(2));
        Assert.True(result.GuardianForces[2].Experience > initial.GuardianForces[2].Experience);
        using MemoryStream payload = new();
        CombinedSessionCodec.Write(payload, settled with { Ff9Payload = session.Capture() });
        payload.Position = 0;
        CombinedSessionSave saved = CombinedSessionCodec.Read(payload);
        Ff9Session restored = Ff9Session.Restore(resources, saved.Ff9Payload!, retainEffectGraphics: false);
        CrossoverFf9Host resumed = CrossoverFf9Host.Attach(restored, saved, options, appearance);
        PartyState party = restored.Progress.Party;
        Assert.Equal(24, party.FieldMember(0).Hp);
        Assert.Equal(35, party.FieldMember(1).Hp);
        int sleeping = party.Members[1].Hp;
        party.SetFieldVitals(0, hp: 0);
        Assert.Equal(1, CrossoverSaveAdapter.ReadFf8(resumed.Current).Characters.Records[row].Status & 1);
        UseItem(72, 0);
        Assert.Equal(0, CrossoverSaveAdapter.ReadFf8(resumed.Current).Characters.Records[row].Status & 1);
        int potion = UseItem(69, 0);
        int remaining = restored.Progress.ItemCount(potion);
        int healed = party.FieldMember(0).Hp;
        Assert.True(healed > 24);
        party.SetFieldVitals(1, hp: 12, mp: 0);
        UseItem(70, 1);
        int recovered = party.FieldMember(1).Mp;
        Assert.True(recovered > 0);
        Assert.Equal(12, resumed.Current.Ff7!.Progress.Characters.Single(character => character.Id == 0).HitPoints);
        Assert.Equal(saved.Ff7!.Progress.Inventory, resumed.Current.Ff7.Progress.Inventory);
        Assert.Equal(dormant, party.Members[0].Hp);
        Assert.Equal(sleeping, party.Members[1].Hp);
        restored.State.Menu = null;
        using MemoryStream field = new();
        CombinedSessionCodec.Write(field, resumed.Current with { Ff9Payload = restored.Capture() });
        field.Position = 0;
        CombinedSessionSave recoveredSave = CombinedSessionCodec.Read(field);
        Ff9Session after = Ff9Session.Restore(resources, recoveredSave.Ff9Payload!, retainEffectGraphics: false);
        CrossoverFf9Host provider = CrossoverFf9Host.Attach(after, recoveredSave, options, appearance);
        Assert.Equal(remaining, after.Progress.ItemCount(potion));
        Ff9Battle next = new(resources.LoadBattle(305), after.Progress, resources.Party, after.Machine.Globals, seed: 26, retainEffectGraphics: false, guests: provider);
        Assert.Equal(healed, next.Units[0].Hp);
        Assert.Equal(12, next.Units[1].Hp);
        Assert.Equal(recovered, next.Units[1].Mp);
        Assert.Contains(next.Units[0].Guest!.Spells, spell => spell.Stock?.Invoke() == 3);
        BattleGuestCommand summon = Assert.Single(next.Units[0].Guest!.Spells, spell => spell.Charge != null);
        Assert.Null(summon.UnavailableReason);
        int charge = summon.Charge!.Duration();
        Assert.True(charge > 0);
        IBattleEventHost resumedHost = next;
        resumedHost.WriteMember(0, 40, ushort.MaxValue);
        for (int i = 0; i < 80 && next.ReadySlot == null; i++)
        {
            next.Tick();
        }
        SelectGuestOrder(next, spell => spell == summon);
        Assert.Empty(next.Actions);
        for (int i = 0; i < charge + 600 && next.Actions.Count == 0; i++)
        {
            foreach (BattleUnit unit in next.Units.Skip(1))
            {
                resumedHost.WriteMember(unit.Slot, 40, 0);
            }
            next.Tick();
        }
        Assert.Contains(next.Actions, action => action.Kind == BattleActionKind.Spell && action.Slot == 0 && action.Damage > 0);
        foreach (BattleUnit enemy in next.Units.Where(unit => !unit.IsPlayer && unit.Alive))
        {
            resumedHost.WriteMember(enemy.Slot, 36, 0);
        }
        for (int i = 0; i < 300 && !next.Finished; i++)
        {
            next.Tick();
        }
        Assert.True(next.Rewards.Paid);
        NativeCharacterVitals afterSummon = CrossoverSaveAdapter.ReadFf8(provider.Current).RestoreCharacterVitals(game.ReadNewGameCharacterVitals());
        Assert.Equal(3, afterSummon.GetMagicCount(row, 1));
        Assert.True(afterSummon.Records[row].GuardianForceCompatibility![2] < result.Records[row].GuardianForceCompatibility![2]);

        static void SelectGuestOrder(Ff9Battle target, Func<BattleGuestCommand, bool> match)
        {
            void Press(int button)
            {
                target.Tick(new FieldInput(button));
                target.Tick();
            }
            Press(Ff9Session.MenuButton);
            for (int i = 0; i < target.Choices.Count && (target.SelectedGuestCommand is not { } ability || !match(ability)); i++)
            {
                Press(0x40);
            }
            Assert.NotNull(target.SelectedGuestCommand);
            Assert.True(match(target.SelectedGuestCommand));
            Press(Ff9Session.ConfirmButton);
            Assert.True(target.ChoosingTarget);
            Press(Ff9Session.ConfirmButton);
        }

        int UseItem(int program, int recipient)
        {
            int offset = resources.Party.Items.Length - resources.Party.ItemEffects.Length;
            int item = Enumerable.Range(offset, resources.Party.ItemEffects.Length).First(id => id < 255 && (resources.Party.Items[id].Type & 1) != 0 && resources.Party.ItemEffects[id - offset].Program == program);
            restored.Progress.AddItem(item, 1);
            int count = restored.Progress.ItemCount(item);
            PartyMenu menu = new() { Action = PartyAction.Item, Page = PartyPage.Target, Character = recipient };
            menu.Cursor = Array.IndexOf(menu.Choices(resources.Party, restored.Progress), item);
            restored.State.Menu = menu;
            restored.Tick(new FieldInput(Ff9Session.ConfirmButton));
            restored.Tick();
            Assert.Equal(count - 1, restored.Progress.ItemCount(item));
            return item;
        }
    }
}
