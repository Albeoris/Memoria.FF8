using Memoria.Battle;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverFf9AngelWingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StoryUnlockAllowsAutomaticStockFreeMagicUntilKnockout(bool unlocked)
    {
        Run(unlocked, null);
    }

    [Fact]
    public void TacticsHealThenAttackThroughHostForecastWithoutSpendingStock()
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory();
        try
        {
            string mods = Path.Combine(temporary.FullName, "Mods");
            AngelWingTacticsBattleTests.WriteTacticsPackage(mods, """
                {
                  "schemaVersion": 1,
                  "policy": {
                    "sequences": [{ "requiredStatuses": [], "slots": ["AllyUtility", "Attack"] }],
                    "elements": ["Fire", "Ice", "Lightning"],
                    "enemyStatusResistanceBelowPercent": 100,
                    "allyMissingHpAbovePercent": 20,
                    "preferDifferentEnemies": true,
                    "blockedIncomingStatuses": ["Sleep"]
                  }
                }
                """, true);
            Run(true, mods);
        }
        finally
        {
            temporary.Delete(true);
        }
    }

    private static void Run(bool unlocked, string? mods)
    {
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(viii) && Directory.Exists(ix), "Select installed FFVIII and FFIX resources.");
        using GameAssets game = new(viii!);
        using Ff9Resources resources = new(ix!);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        using BattleAssets assets = new(viii!);
        NativeCharacterVitals initial = game.ReadNewGameCharacterVitals().AcquireGuardianForce(2);
        byte identity = checked((byte)BattleLimitFamilyRules.SourceCharacter(BattleLimitFamily.AngelWing));
        int row = initial.FindPhysicalRow(identity);
        NativeCharacterVital original = initial.Records[row];
        int magic = initial.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2) + 20;
        initial.Records[row] = original with
        {
            HitPoints = new(1, 1),
            Junction = original.Junction with { Commands = (uint)magic, GuardianForces = 1u << 2 }
        };
        BattleNativeAction fire = Assert.Single(assets.NativeActions, action => action.Command == 2 && action.ActionId == 1);
        initial = initial.ChangeMagicStock(row, fire.ActionId, 4, MagicOperationReason.ScriptReward, out _);
        BattleNativeAction cure = assets.NativeActions.Where(action => action.Command == 2 && action.AttackType == 3 && action.Power > 0).MinBy(action => action.Power)!;
        if (mods != null)
        {
            initial = initial.ChangeMagicStock(row, cure.ActionId, 4, MagicOperationReason.ScriptReward, out _);
        }
        int stock = initial.GetMagicCount(row, fire.ActionId);
        Assert.True(stock > 0);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(initial) };
        GameplaySaveProgression progress = document.Progression!;
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(initial, assets, identity);
        string name = kit.ReadLimitFamily(BattleLimitFamily.AngelWing)!.InvocationChoices[1].Name;
        document = document with
        {
            Progression = progress with { Story = progress.Story with { BattleFlags = new(unlocked ? (byte)0x20 : (byte)0, null, null, null) } }
        };
        CombinedSessionSave envelope = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff9Payload = session.Capture(),
            Mappings = [new(SessionGame.Ff9, 0, SessionGame.Ff8, identity, CharacterMappingAssociations.GuestProfile)]
        }, document);
        LaunchOptions options = new() { GameDirectory = viii!, Ff9GameDirectory = ix, ModLocations = mods == null ? null : new(mods, [mods], mods, mods) };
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
        BattleUnit actor = battle.Units[0];
        uint initialImmunity = actor.ImmuneStatuses;
        Assert.Equal(1, actor.Hp);
        Assert.Null(actor.AutomaticAbility);
        BattleGuestCommand manual = Assert.Single(actor.Guest!.Spells, command => command.Name == fire.Name && command.Stock != null);
        BattleGuestCommand sleep = Ff9BattleProfile.BindContact("Sleep", 0, new(new(CombatOperation.Inflict, Conditions: CombatCondition.Sleep), new(TargetScope.Single, true, false), 0, 100));
        Assert.Equal(stock, manual.Stock!());
        if (mods != null)
        {
            Assert.NotNull(appearance!.Ff8Host!.GameplayPolicy.AngelWingPolicy);
            BattleUnit enemy = battle.Units.First(unit => !unit.IsPlayer);
            BattleGuestCommand healing = Assert.Single(actor.Guest.Spells, command => command.Name == cure.Name && command.Stock != null);
            var beforePreview = (actor.Hp, actor.Status, enemy.Hp, enemy.Status, session.Progress.Random.State, battle.Actions.Count);
            int[] timers = [.. actor.StatusTime];
            Assert.True(battle.ForecastGuestMagic(actor, manual, enemy, enemy.Mask).Damage > 0);
            Assert.True(battle.ForecastGuestMagic(actor, healing, actor, actor.Mask).Healing > 0);
            Assert.NotEqual(0UL, battle.ForecastGuestMagic(actor, sleep, actor, actor.Mask).Added & (uint)BattleCondition.Sleep);
            Assert.Equal(beforePreview, (actor.Hp, actor.Status, enemy.Hp, enemy.Status, session.Progress.Random.State, battle.Actions.Count));
            Assert.Equal(timers, actor.StatusTime);
        }
        BattleGuestCommand[] commands = actor.Guest.Spells.Where(command => command.Name == name).ToArray();
        if (!unlocked)
        {
            Assert.Empty(commands);
            return;
        }
        Assert.NotEmpty(commands);
        for (int tick = 0; tick < 240 && (battle.ReadySlot != 0 || !commands.Any(command => command.Visible?.Invoke() != false)); tick++)
        {
            Advance(tick % 2 == 1);
        }
        BattleGuestCommand active = Assert.Single(commands, command => command.Visible?.Invoke() != false);
        Assert.Null(active.UnavailableReason);
        Assert.Equal(0, battle.ReadySlot);
        CrossoverFf9HostTests.SelectGuestOrder(battle, command => ReferenceEquals(command, active));
        for (int tick = 0; tick < 360 && !actor.AutomaticAbility.HasValue; tick++)
        {
            Advance(false);
        }
        Assert.NotNull(actor.AutomaticAbility);
        if (mods != null)
        {
            Assert.NotEqual(0u, actor.ImmuneStatuses & (uint)BattleCondition.Sleep);
            Assert.Equal(0UL, battle.ForecastGuestMagic(actor, sleep, actor, actor.Mask).Added);
        }
        int before = EnemyHp();
        int actions = battle.Actions.Count;
        for (int tick = 0; tick < 600 && EnemyHp() == before; tick++)
        {
            // Stop refilling initiative after Cure. The attack must complete within this same turn.
            Advance(mods == null || actor.Hp == 1);
            Assert.NotEqual(0, battle.ReadySlot);
        }
        Assert.True(EnemyHp() < before);
        if (mods != null)
        {
            Assert.Contains(battle.Actions.Skip(actions), action => action.Slot == actor.Slot && action.TargetMask == actor.Mask && action.Damage < 0);
            Assert.True(actor.Hp > 1);
        }
        Assert.Contains(battle.Actions.Skip(actions), action => action.Slot == actor.Slot && action.Kind == BattleActionKind.Spell && action.Program == manual.Attack.Program && action.TargetMask >= 16 && action.Damage > 0);
        Assert.Equal(stock, manual.Stock());
        Assert.NotNull(actor.AutomaticAbility);
        Assert.Same(envelope, visitors.Current);

        host.WriteMember(actor.Slot, 36, 0);
        for (int tick = 0; tick < 120 && actor.AutomaticAbility.HasValue; tick++)
        {
            Advance(false);
        }
        Assert.False(actor.Alive);
        Assert.Null(actor.AutomaticAbility);
        Assert.Equal(initialImmunity, actor.ImmuneStatuses);
        foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
        {
            host.WriteMember(enemy.Slot, 36, 0);
        }
        for (int tick = 0; tick < 900 && !battle.Finished; tick++)
        {
            battle.Tick();
        }
        Assert.True(battle.Finished);
        GameplaySaveComponentDocument restored = CrossoverSaveAdapter.ReadFf8(visitors.Current);
        NativeCharacterVitals result = restored.RestoreCharacterVitals(game.ReadNewGameCharacterVitals());
        Assert.Equal(stock, result.GetMagicCount(row, fire.ActionId));
        Assert.Equal(initial.GetMagicCount(row, cure.ActionId), result.GetMagicCount(row, cure.ActionId));
        Assert.Empty(result.MagicSystem.Reservations);

        int EnemyHp() => battle.Units.Where(unit => !unit.IsPlayer).Sum(unit => unit.Hp);

        void Advance(bool ready)
        {
            foreach (BattleUnit unit in battle.Units)
            {
                host.WriteMember(unit.Slot, 40, ready && unit == actor ? ushort.MaxValue : 0);
            }
            battle.Tick(new FieldInput(0));
        }
    }
}
