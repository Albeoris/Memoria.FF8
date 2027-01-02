using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

internal sealed class ExtendedGuardianLiveFixture : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("guardian-live-");
    public GameResourceHost Host { get; }
    public GameAssets Assets { get; }

    public ExtendedGuardianLiveFixture()
    {
        string mods = Path.Combine(root.FullName, "Mods");
        string package = Path.Combine(mods, "Memoria", "Guardians");
        string payload = Path.Combine(package, GuardianRosterDocument.PayloadPath);
        Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
        string? selected = Environment.GetEnvironmentVariable("MEMORIA_FF8_GUARDIAN_PACKAGE");
        if (!string.IsNullOrEmpty(selected))
        {
            File.Copy(Path.Combine(selected, "mod.json"), Path.Combine(package, "mod.json"));
            File.Copy(Path.Combine(selected, GuardianRosterDocument.PayloadPath), payload);
        }
        else
        {
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"test-guardians","name":"Guardian definitions","package":"Memoria","description":{"en":"Test definitions"}}""");
            File.WriteAllText(payload, new GuardianRosterDocument(1, Enum.GetValues<GuardianUnlock>().Skip(1).Select(rule => new GuardianDefinition
            {
                Id = "memoria/" + rule.ToString().ToLowerInvariant(),
                Name = rule.ToString(),
                Unlock = rule,
                PromptForName = true,
                Character = rule == GuardianUnlock.Angelo ? 4 : null,
                Learned = [21],
                DamagePower = rule is GuardianUnlock.Odin or GuardianUnlock.Gilgamesh ? 90 : null,
                Effects = [rule switch
                {
                    GuardianUnlock.Gilgamesh => new(GuardianEffectKind.Gilgamesh, 7),
                    GuardianUnlock.Angelo => new(GuardianEffectKind.Howl),
                    _ => new(Enum.Parse<GuardianEffectKind>(rule.ToString()))
                }]
            }).ToImmutableArray()).ToJson());
        }
        Host = new(TestResources.GameDirectory, Path.Combine(root.FullName, "Application"), watch: false, modLocations: new(mods, [mods], mods, mods));
        Assets = new(TestResources.GameDirectory, resources: Host.Resources, modelOverrides: Host);
    }

    public void Dispose()
    {
        Assets.Dispose();
        Host.Dispose();
        root.Delete(true);
    }

    public (int Id, string Name) AcquireAndName(GameWorld world, GameSession session, string key)
    {
        NativeCharacterVitals before = session.State.CharacterVitals!;
        int id = Enumerable.Range(16, before.GuardianForces.Length - 16).Single(slot => before.GetGuardianDefinition(slot)?.Id == key);
        GuardianDefinition definition = before.GetGuardianDefinition(id)!;
        Assert.False(before.IsGuardianAvailable(id));
        switch (definition.Unlock)
        {
            case GuardianUnlock.Odin:
                session.SetNativeOdin();
                break;
            case GuardianUnlock.Gilgamesh:
                EarnInBattle(world, session, succession: true);
                Assert.DoesNotContain(Enumerable.Range(16, before.GuardianForces.Length - 16), slot => before.GetGuardianDefinition(slot)?.Unlock == GuardianUnlock.Odin && session.State.CharacterVitals!.IsGuardianAvailable(slot));
                break;
            case GuardianUnlock.Phoenix:
                EarnInBattle(world, session, succession: false);
                break;
            case GuardianUnlock.Boko:
                NativePocketStationState pocket = session.State.PocketStation ?? Assets.ReadNewGamePocketStation();
                session.SetPocketStation(pocket with { Raw = pocket.Raw.SetItem(0, (byte)(pocket.Flags | 1)) });
                break;
            case GuardianUnlock.MiniMog:
            case GuardianUnlock.Moomba:
                world.ConfigureGameplayPreferences(session.State.GameplayPreferences with { ChocoboWorldMode = ChocoboWorldMode.Memoria });
                Assert.Equal(ChocoboRewardGrantStatus.Granted, session.ClaimRemainingChocoboRewards().Status);
                Assert.Equal(2, session.State.PendingEntityNames!.Length);
                break;
            case GuardianUnlock.Angelo:
                session.SetCharacterVitals(before.WithMemberFlags(4, true), updateFieldCheckpoints: true);
                break;
            default:
                throw new InvalidOperationException();
        }
        Assert.Contains(session.State.PendingEntityNames ?? [], request => request.GuardianKey == key);
        NameAll(world, session);
        string expected = $"Summon{id}";
        Assert.Equal(expected, session.State.CharacterVitals!.GuardianForces[id].CustomName);
        return (id, expected);
    }

    private void EarnInBattle(GameWorld world, GameSession session, bool succession)
    {
        ExpandedBattleInstalledEntry.Prepare(world, session, current =>
        {
            if (succession)
            {
                NativeCharacterVitals party = current.State.CharacterVitals!.DeepCopy();
                party.Records[3] = party.Records[3] with { MemberFlags = 1, Status = 0 };
                current.SetCharacterVitals((party with { CombatParty = [3, 255, 255] }).RebuildParty().Rest());
                current.SetNativeOdin();
            }
            else
            {
                ExpandedBattleGuardianTests.PrepareParty(current, learnedBoost: false, guardianId: 0);
                current.SetCharacterVitals(current.State.CharacterVitals!.SetJunctionAbility(3, 1, 23, true));
            }
            NameAll(world, current);
        }, formation: succession ? (ushort)795 : (ushort)87, allies: succession ? 3 : 4, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: ExpandedBattleInstalledEntry.Seed));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "party-3");
        BattleCombatant enemy = battle.Combatants.First(actor => !actor.IsPlayer && !actor.Suspended);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: succession ? enemy.Id : caster.Id);
        ExpandedBattleInstalledEntry.WaitForEntry(world, battle);
        int start = battle.Events.Count;
        if (succession)
        {
            NativeBattleAiDefinition ai = battle.GetCombatantDefinition(enemy.Id).NativeAi!;
            BattleDiagnosticEnemyAbility turn = new(128, 0, ai.LevelBand, -1, 236, 329, 52, null)
            {
                UseTurnScript = true,
                TurnScriptSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(ai.Scripts[1]))
            };
            enemy.Atb = BattleSession.AtbMaximum;
            Until(() => battle.CanSubmitDiagnosticEnemyAbility(enemy.Id, turn));
            battle.SubmitDiagnosticEnemyAbility(enemy.Id, turn, 326);
        }
        else
        {
            caster.Atb = BattleSession.AtbMaximum;
            BattleActionDefinition pinion = battle.ActionDefinitions.Single(action => action.Ability == BattleAbility.Item && action.Id == 31);
            world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: caster.Id, TargetId: pinion.Allies ? caster.Id : enemy.Id, Ability: BattleAbility.Item, ActionId: 31));
        }
        Until(() => battle.Events.Skip(start).Any(entry => entry.ActorId == (succession ? enemy.Id : caster.Id) && entry.Kind == "ActionComplete"));
        Assert.Null(world.PendingEntityName);
        if (succession)
        {
            enemy.CurrentHp = 1;
            caster.Atb = BattleSession.AtbMaximum;
            Until(() => battle.CanChoosePlayerCommand(caster.Id));
            world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: caster.Id, TargetId: enemy.Id));
            Until(() => battle.Outcome == BattleOutcome.Victory);
        }
        ExpandedBattleInstalledEntry.CompleteDebugVictory(world);
        Assert.Equal(succession ? 8 : 4, battle.Capture().NativeScriptState.SavedBattleFlagsSetMask & 12);
        world.ApplyBattleInput(new(BattleInputKind.Return));
        Assert.Equal(succession ? "memoria/gilgamesh" : "memoria/phoenix", world.PendingEntityName?.GuardianKey);

        void Until(Func<bool> done)
        {
            for (int tick = 0; tick < 6000 && !done(); tick++)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
            }
            Assert.True(done(), $"Outcome {battle.Outcome}, flags {battle.Capture().NativeScriptState.SavedBattleFlagsSetMask}, HP {enemy.CurrentHp}, recent events {string.Join(", ", battle.Events.TakeLast(6).Select(e => e.Kind))}");
        }
    }

    private void NameAll(GameWorld world, GameSession session)
    {
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(Assets);
        HashSet<string> named = [];
        while (world.PendingEntityName is { } pending)
        {
            Assert.True(named.Add(pending.GuardianKey!));
            Assert.True(GameNames.TryGuardianForceId(pending.Subject, out int id));
            Assert.Equal(pending.GuardianKey, session.State.CharacterVitals!.GetGuardianDefinition(id)!.Id);
            MenuController menu = new(() => LiveMenuData.Build(session.State, catalog: catalog));
            bool confirmed = false;
            world.OpenEntityNamePrompt(menu, catalog, () => confirmed = true);
            Assert.True(menu.IsNamePrompt);
            menu.PrepareViewport(960, 672);
            var view = menu.BuildView();
            view.Resize(960, 672);
            BattleUiTests.TestCanvas canvas = new();
            view.Draw(canvas, menu.CreateTheme());
            UiImageSource image = new(UiImageKind.GuardianForcePortrait, session.State.CharacterVitals.GuardianPortraitId(id));
            Assert.Contains(canvas.Images, draw => draw.Source == image && draw.Bounds.Width > 0 && draw.Bounds.Height > 0);
            menu.Execute(new MenuAction("name-clear"));
            menu.EnterNameText($"Summon{id}");
            menu.Execute(new MenuAction("name-save"));
            Assert.True(confirmed);
            Assert.Equal($"Summon{id}", LiveMenuData.GuardianForceName(session.State, id, null, catalog));
        }
    }
}
