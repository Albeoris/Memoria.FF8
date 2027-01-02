using Memoria.Battle;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverFf9ProcessTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void CombineUsesTheLearnedFinisherAndRespectsSourceStoryAvailability(bool unlocked, bool known)
    {
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(viii) && Directory.Exists(ix), "Select installed FFVIII and FFIX resources.");
        using GameAssets game = new(viii!);
        using Ff9Resources resources = new(ix!);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        NativeCharacterVitals initial = game.ReadNewGameCharacterVitals();
        byte identity = checked((byte)BattleLimitFamilyRules.SourceCharacter(BattleLimitFamily.Combine));
        int row = initial.FindPhysicalRow(identity);
        initial.Records[row] = initial.Records[row] with { HitPoints = new(1, 1) };
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(initial) };
        GameplaySaveProgression progress = document.Progression!;
        using BattleAssets assets = new(viii!);
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(initial, assets, identity);
        string name = kit.ReadLimitFamily(BattleLimitFamily.Combine)!.InvocationChoices[0].Name;
        GameplaySaveBattleFlags flags = known
            ? new(unlocked ? (byte)0 : (byte)16, null, null, null)
            : new(0, 0x21, null, new(72, new string('A', 64), 0, 0, 0, 0, 0));
        document = document with
        {
            Limits = document.Limits with { AngeloFlags = 0x10 },
            Progression = progress with { Story = progress.Story with { BattleFlags = flags } }
        };
        CombinedSessionSave envelope = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff9Payload = session.Capture(),
            Mappings = [new(SessionGame.Ff9, 0, SessionGame.Ff8, identity, CharacterMappingAssociations.GuestProfile)]
        }, document);
        LaunchOptions options = new() { GameDirectory = viii!, Ff9GameDirectory = ix };
        using CrossoverAppearance? appearance = CrossoverAppearance.Create(envelope, options);
        CrossoverFf9Host visitors = CrossoverFf9Host.Attach(session, envelope, options, appearance);
        session.Progress.Party.Slots = [0, 1, -1, -1];
        Ff9Battle battle = new(resources.LoadBattle(305), session.Progress, resources.Party, new byte[2048], seed: 26, retainEffectGraphics: false, guests: visitors);
        IBattleEventHost host = battle;
        foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
        {
            host.WriteMember(enemy.Slot, 35, ushort.MaxValue);
            host.WriteMember(enemy.Slot, 36, ushort.MaxValue);
        }
        BattleGuestCommand[] commands = battle.Units[0].Guest!.Spells.Where(command => command.Name == name).ToArray();
        if (!unlocked)
        {
            Assert.Empty(commands);
            return;
        }
        Assert.NotEmpty(commands);
        Assert.All(commands, command => Assert.Null(command.UnavailableReason));
        for (int tick = 0; tick < 240 && !commands.Any(command => command.Visible!()); tick++)
        {
            foreach (BattleUnit unit in battle.Units)
            {
                host.WriteMember(unit.Slot, 40, unit.Slot == 0 && tick % 2 == 1 ? ushort.MaxValue : 0);
            }
            battle.Tick(new FieldInput(0));
        }
        BattleGuestCommand active = Assert.Single(commands, command => command.Visible!());
        int EnemyHp() => battle.Units.Where(unit => !unit.IsPlayer).Sum(unit => unit.Hp);
        int before = EnemyHp();
        CrossoverFf9HostTests.SelectGuestOrder(battle, command => ReferenceEquals(command, active));
        for (int tick = 0; tick < 360 && EnemyHp() == before; tick++)
        {
            battle.Tick(new FieldInput(0));
        }
        Assert.True(EnemyHp() < before);
        Assert.Same(envelope, visitors.Current);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RenzokukenUsesEachTriggerReceiptOnceBeforeTheSelectedFinisher(bool press)
    {
        BattleNativeRenzokukenBlock block = new(1, [12, 12, 6], NativeBattleRenzokukenRules.Timeline([12, 12, 6]));
        CombatContact baseHit = new(new(CombatOperation.Damage), new(TargetScope.Single, false, false), 32, 100) { Physical = true, AlwaysHits = true };
        BattleGuestCommand start = Ff9BattleProfile.BindContact("Start", 0, baseHit);
        BattleGuestCommand finish = start with { Name = "Finish" };
        int commits = 0;
        CrossoverFf9Host.LimitTrigger trigger = new("Limit", 0, 40, block, 1, 0, BattleGunbladeMode.Manual, new NativeBattleUiRandomState(123), _ => commits++, finish);
        for (int i = 0; i < 180; i++)
        {
            int button = press && trigger.AcceptsInput ? Ff9Session.SpecialButton : 0;
            if (trigger.Advance(button, button))
            {
                break;
            }
        }
        Assert.Equal(1, commits);
        BattleGuestCommand first = trigger.Resolve(start);
        BattleGuestCommand second = Assert.IsType<BattleGuestCommand>(first.NextContact!(default));
        Assert.Equal(press ? 48 : 32, first.Attack.Power);
        Assert.Equal(press ? 48 : 32, second.Attack.Power);
        Assert.Same(finish, second.NextContact!(default));
    }

    [Fact]
    public void BoostWindowUsesTheOriginalTimerAndCommitsBeforeTheDamageRoll()
    {
        BattleNativeAction guardian = NativeBattleDrawRules.StockAction(1) with { Command = 254, AttackType = 11, Power = 44, LevelModifier = 30, PowerModifier = 20, TargetFlags = 0x40 };
        int commits = 0;
        CrossoverFf9Host.GuardianBoost boost = new(guardian.ActionId, 1, () => new CrossoverGuestGuardianBoost(0, 2, true, NativePlaytimeState.FromColdProcess().CreateBattleUiRandom(), NativeBattleUiServices.Initialize()), _ => commits++);
        CombatContact contact = Assert.IsType<CombatContact>(Ff8CombatActions.DescribeContact(guardian, guardian, false, 20, 0, null, () => boost.Percent));
        Play(false);
        Assert.Equal(100, boost.Percent);
        Play(true);
        Assert.InRange(boost.Percent, 76, 99);
        Assert.Equal(2, commits);
        Assert.Equal(NativeBattleDamage.GuardianForce(25, 44, 20, 30, 20, 0, 5, boost.Percent), contact.MagicDamage!(25, 5));

        void Play(bool interact)
        {
            boost.Start();
            for (int i = 0; i < 180; i++)
            {
                int press = interact && boost.AcceptsInput && i % 2 == 0 ? Ff9Session.SpecialButton : 0;
                if (boost.Advance(interact ? Ff9Session.MenuButton | press : 0, press))
                {
                    return;
                }
            }
            Assert.Fail("Boost did not unregister.");
        }
    }

    [Fact]
    public void HowlSelectsOnlyEffectiveOptionsForTheFriendlyPartyAfterAnEnemyAttack()
    {
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ix), "Select installed FFIX resources.");
        using Ff9Resources resources = new(ix!);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        session.Progress.Party.Slots = [0, 1, -1, -1];
        Ff9Battle battle = new(resources.LoadBattle(305), session.Progress, resources.Party, new byte[2048], seed: 26, retainEffectGraphics: false);
        BattleNativeAction offense = NativeBattleDrawRules.StockAction(1) with { Command = 254, AttackType = 11, Power = 44, TargetFlags = 0x40 };
        BattleNativeAction howl = offense with { TargetFlags = 0x80, SummonEffect = new(GuardianEffectKind.Howl), Power = 0 };
        BattleGuardianSummon guardian = new(GuardianEffectMode.Sequential, [offense, howl]);
        BattleGuestCommand invocation = CrossoverFf9Host.GuardianSequence(guardian, 0, Bind);
        Assert.Null(invocation.UnavailableReason);
        BattleGuestSelection selection = new(battle.Units[0], battle.Units, 48, () => 0);
        BattleGuestCommand first = Assert.IsType<BattleGuestCommand>(invocation.SelectContact!(selection));
        Assert.Equal(48, selection.Targets(first));
        BattleGuestCommand support = Assert.IsType<BattleGuestCommand>(first.NextContact!(selection));
        Assert.Equal(3, selection.Targets(support));
        Assert.Equal(BattleCondition.Shell, support.Statuses);
        Assert.Null(support.NextContact);
        PartyMember member = session.Progress.Party.Members[0];
        member.Status = (int)BattleCondition.Shell;
        BattleUnit protectedMember = session.CreateVisitor(member);
        Assert.Equal(BattleCondition.Protect, first.NextContact!(new(protectedMember, [protectedMember], 1, () => 0))!.Statuses);

        BattleGuestCommand Bind(BattleNativeAction attack) => Ff9BattleProfile.BindContact("GF", 0, Ff8CombatActions.DescribeContact(attack, offense, false, 20, 0, null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstalledDrawUsesTheEnemyLearnableSpellAndPublishesOnlyAcceptedStock(bool cast)
    {
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(viii) && Directory.Exists(ix), "Select installed FFVIII and FFIX resources.");
        using GameAssets game = new(viii!);
        using Ff9Resources resources = new(ix!);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        NativeCharacterVitals initial = game.ReadNewGameCharacterVitals().AcquireGuardianForce(2);
        int row = initial.FindPhysicalRow(0);
        NativeCharacterVital original = initial.Records[row];
        int magic = initial.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2) + 20;
        int draw = initial.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)6) + 20;
        initial.Records[row] = original with { Experience = 99000, Junction = original.Junction with { Commands = (uint)(magic | draw << 8), GuardianForces = 1u << 2 } };
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(initial) };
        GameplaySaveProgression progression = Assert.IsType<GameplaySaveProgression>(document.Progression);
        document = document with
        {
            Progression = progression with
            {
                Rules = progression.Rules with { Preferences = progression.Rules.Preferences with { DrawOncePerSpell = true } },
                Collections = progression.Collections with { KnownMagic = [0, 0] }
            }
        };
        CombinedSessionSave envelope = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff9Payload = session.Capture(),
            Mappings = [new(SessionGame.Ff9, 0, SessionGame.Ff8, 0, CharacterMappingAssociations.GuestProfile)]
        }, document);
        LaunchOptions options = new() { GameDirectory = viii!, Ff9GameDirectory = ix };
        using CrossoverAppearance? appearance = CrossoverAppearance.Create(envelope, options);
        CrossoverFf9Host visitors = CrossoverFf9Host.Attach(session, envelope, options, appearance);
        GameProgress progress = session.Progress;
        progress.Party.Slots = [0, -1, 1, -1];
        BattleResources source = resources.LoadBattle(2);
        using BattleAssets assets = new(options.GameDirectory, game.Resources);
        BattleActionDefinition quake = Assert.Single(source.Scene.Monsters.Select(monster => CrossoverFf9Host.DrawSpell(resources.Party, monster, assets.ActionDefinitions)).OfType<BattleActionDefinition>().DistinctBy(action => action.Id));
        Assert.Equal(CombatElement.Earth, Ff8CombatActions.DescribeSpell(quake)!.Value.Effect.Elements);
        Assert.All(resources.LoadBattle(1).Scene.Monsters, monster => Assert.Null(CrossoverFf9Host.DrawSpell(resources.Party, monster, assets.ActionDefinitions)));
        int formation = source.Scene.Patterns.ToList().FindIndex(pattern => pattern.Spawns.Any(spawn => CrossoverFf9Host.DrawSpell(resources.Party, source.Scene.Monsters[spawn.MonsterIndex], assets.ActionDefinitions) == quake));
        Assert.True(formation >= 0);
        Ff9Battle battle = new(source, progress, resources.Party, new byte[2048], seed: 26, pattern: formation, retainEffectGraphics: false, guests: session.BattleGuests);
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
        BattleGuest guest = battle.Units[0].Guest!;
        string name = quake.DisplayName ?? quake.Name;
        BattleGuestCommand option = guest.Spells.First(entry => entry.Name == $"Draw {(cast ? "Cast" : "Stock")} {name}" && entry.HasSource!(battle.Units));
        BattleGuestCommand stored = Assert.Single(guest.Spells, entry => entry.Name == name);
        Assert.Null(option.UnavailableReason);
        Assert.False(stored.Visible!());
        CrossoverFf9HostTests.SelectGuestOrder(battle, entry => ReferenceEquals(entry, option));
        for (int i = 0; i < 900 && !battle.Finished && (cast ? !battle.Actions.Any(action => action.Slot == 0) : !stored.Visible()); i++)
        {
            foreach (BattleUnit unit in battle.Units.Skip(1))
            {
                host.WriteMember(unit.Slot, 40, 0);
            }
            battle.Tick();
        }
        Assert.False(battle.Finished);
        Assert.Same(envelope, visitors.Current);
        Assert.Equal(!cast, stored.Visible());
        Assert.False(option.HasSource!(battle.Units));
        Assert.True(cast == battle.Actions.Any(action => action.Slot == 0), $"Draw (cast = {cast}) at {battle.Frame}, timing = {battle.CurrentTiming}, selected = {battle.SelectedGuestCommand?.Name}, label = {option.MenuLabel!()}");
        Assert.Contains(name, option.MenuLabel!());
        int stock = stored.Stock!();
        Assert.Equal(cast, stock == 0);
        if (!cast)
        {
            Assert.False(battle.Units[0].CommandIdle);
            CheckLimitAfterStockDraw(battle, host, stored, stock);
        }
        foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
        {
            host.WriteMember(enemy.Slot, 36, 0);
        }
        for (int i = 0; i < 600 && !battle.Finished; i++)
        {
            battle.Tick();
        }
        Assert.True(battle.Finished);
        GameplaySaveComponentDocument restored = CrossoverSaveAdapter.ReadFf8(visitors.Current);
        NativeCharacterVitals result = restored.RestoreCharacterVitals(game.ReadNewGameCharacterVitals());
        Assert.Equal(stock, result.GetMagicCount(row, quake.Id));
        Assert.True(new NativeKnownMagic(NativeInputConfiguration.OriginalInitHash, restored.Progression!.Collections.KnownMagic!.Value).Contains(quake.Id));
    }

    private static void CheckLimitAfterStockDraw(Ff9Battle battle, IBattleEventHost host, BattleGuestCommand stored, int stock)
    {
        BattleGuestCommand limit = Assert.Single(battle.Units[0].Guest!.Spells, command => command.SelectContact != null);
        host.WriteMember(0, 36, 1);
        foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
        {
            host.WriteMember(enemy.Slot, 35, ushort.MaxValue);
            host.WriteMember(enemy.Slot, 36, ushort.MaxValue);
        }
        for (int i = 0; i < 32; i++)
        {
            host.WriteMember(0, 40, 0);
            Step();
            host.WriteMember(0, 40, ushort.MaxValue);
            Step();
            if (battle.ReadySlot == 0 && limit.Visible!())
            {
                break;
            }
        }
        Assert.True(limit.Visible!());
        CrossoverFf9HostTests.SelectGuestOrder(battle, command => ReferenceEquals(command, limit));
        bool trigger = false;
        for (int i = 0; i < 600 && battle.Actions.Count(action => action.Slot == 0) < 2; i++)
        {
            trigger |= battle.Interaction is CrossoverFf9Host.LimitTrigger;
            Step();
        }
        Assert.True(trigger);
        Assert.True(battle.Actions.Count(action => action.Slot == 0) >= 2);
        Assert.Equal(stock, stored.Stock!());

        void Step()
        {
            foreach (BattleUnit unit in battle.Units.Skip(1))
            {
                host.WriteMember(unit.Slot, 40, 0);
            }
            battle.Tick(new FieldInput(battle.Interaction?.AcceptsInput == true ? Ff9Session.SpecialButton : 0));
        }
    }
}
