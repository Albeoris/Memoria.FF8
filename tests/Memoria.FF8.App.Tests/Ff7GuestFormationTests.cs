using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7GuestFormationTests(ITestOutputHelper log)
{
    [Fact]
    public void Installed_formations_run_enemy_turns_and_resume_with_FF8_guests()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        using GameAssets game = new(ff8Root!);
        using BattleAssets assets = new(ff8Root!);
        NativeCharacterVitals origin = game.ReadNewGameCharacterVitals();
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(origin) };
        CrossoverBattleBinding[] bindings = [new(0, 0, 0), new(1, 1, 1), new(2, 2, 4)];
        var guests = CrossoverBattleVitalsSettlement.PrepareBindings(Guid.NewGuid(), bindings, new string('A', 64), document, origin, assets);
        Ff7BattleGuestSlotState[] slots = guests.Select(guest => new Ff7BattleGuestSlotState(guest.Binding, CrossoverGuestHostActions.Projection(guest.Kit), CrossoverGuestHostActions.ProjectSpeed(guest.Kit.Stats.Speed))).ToArray();
        IReadOnlyList<string> languages = Ff7Installation.AvailableLanguages(ff7Root!);
        Assert.NotEmpty(languages);
        foreach (string language in languages)
        {
            CheckFormations(Ff7Installation.Discover(ff7Root!, language), slots);
        }
    }

    private void CheckFormations(Ff7Installation installation, Ff7BattleGuestSlotState[] slots)
    {
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7Progress progress = original.Progress with { Party = [0, 1, 2] };
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Load(installation);
        Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<SceneFormation> scenes = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        SceneFormation[] populated = scenes.Where(scene => SceneBattleData.Read(scene).Enemies.Count > 0).ToArray();
        Assert.NotEmpty(populated);
        foreach (Ff7BattleGuestSlotState[] visitors in new[] { slots[..1], slots })
        {
            List<string> failures = [];
            byte[] saveBank = InitialBattleBank(scenes, progress, kernel, executable, visitors, installation);
            int contacts = 0;
            int terminals = 0;
            int turns = 0;
            List<int> waiting = [];
            foreach (SceneFormation formation in populated)
            {
                try
                {
                    Ff7BattleSession Open(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, systemMessages: messages, commandResources: commands, installation: installation, openingGuests: snapshot is null ? visitors : null, japaneseText: installation.Language == "ja", initialSaveBank1: saveBank);
                    Ff7BattleSession battle = Open();
                    Assert.Equal(visitors.Length, battle.GuestVitalsBindings.Count);
                    bool acted = false;
                    for (int tick = 0; tick < 2400 && battle.Outcome == Ff7BattleOutcome.Fighting; tick++)
                    {
                        battle.Advance();
                        acted |= battle.Action?.Command.ActorSlot >= 4;
                        if (battle.LastHit is not null && battle.Action is null)
                        {
                            break;
                        }
                    }
                    Ff7BattleSession restored = Open(battle.Capture());
                    battle.Advance();
                    restored.Advance();
                    Assert.Equal(battle.Tick, restored.Tick);
                    Assert.Equal(battle.Outcome, restored.Outcome);
                    Assert.Equal(battle.LastHit, restored.LastHit);
                    Assert.Equal(battle.Action?.Command, restored.Action?.Command);
                    Assert.Equal(battle.Actors.Select(a => a.Actor), restored.Actors.Select(a => a.Actor));
                    Ff7BattleRngState expected = battle.Capture().Random;
                    Ff7BattleRngState actual = restored.Capture().Random;
                    Assert.Equal(expected.Indices, actual.Indices);
                    Assert.Equal(expected, actual with { Indices = expected.Indices });
                    Assert.Equal(visitors.Select(v => v.Binding), restored.GuestVitalsBindings);
                    if (battle.LastHit is not null)
                    {
                        contacts++;
                    }
                    else if (battle.Outcome != Ff7BattleOutcome.Fighting)
                    {
                        terminals++;
                    }
                    else if (acted)
                    {
                        turns++;
                    }
                    else
                    {
                        waiting.Add(formation.FormationId);
                    }
                }
                catch (Exception error)
                {
                    failures.Add($"Formation {formation.FormationId}, {visitors.Length} guest(s), {error.GetType().Name} in {error.TargetSite?.Name}: {error.Message.Split('\n')[0]}");
                }
            }
            log.WriteLine($"{installation.Language}: {visitors.Length} guest(s), {populated.Length}/{scenes.Count} populated, {contacts} contacts, {terminals} terminal without contact, {turns} other turns, {waiting.Count} waiting ({string.Join(',', waiting)})");
            Assert.True(failures.Count == 0, $"{installation.Language}: {failures.Count} failed encounters.\n{string.Join('\n', failures.Take(50))}");
            // Language-specific extra formations are dormant. All original banks have the same active openings.
            Assert.Equal(951, contacts);
            Assert.Equal(0, terminals);
            Assert.Equal(0, turns);
        }
    }

    private static byte[] InitialBattleBank(IReadOnlyList<SceneFormation> scenes, Ff7Progress progress, IReadOnlyList<KernelSection> kernel, Ff7PcExecutableData executable, Ff7BattleGuestSlotState[] guests, Ff7Installation installation)
    {
        // Ultimate Weapon's later appearances read persistent HP written by its first encounter.
        Ff7BattleSession first = new(scenes[280], progress, kernel, executable.NativeMateriaStatModifiers, 1, installation: installation, openingGuests: guests);
        return first.Capture().AiSaveBank1!;
    }

    [Fact]
    public void Installed_guest_takes_a_weapon_turn_in_the_original_formations()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        using GameAssets game = new(ff8Root!);
        using BattleAssets assets = new(ff8Root!);
        NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
        // Keep the attacker alive through forced opening attacks, including late-game ambushes.
        int row = origin.FindPhysicalRow(0);
        origin.Records[row] = origin.Records[row] with { BonusSources = null, HitPointBonus = 9999, HitPoints = new(9999, 9999) };
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(origin) };
        CrossoverBattleBinding[] bindings = [new(0, 0, 0)];
        var (binding, kit) = CrossoverBattleVitalsSettlement.PrepareBindings(Guid.NewGuid(), bindings, new string('A', 64), document, origin, assets).Single();
        Ff7BattleGuestSlotState guest = new(binding, CrossoverGuestHostActions.Projection(kit), CrossoverGuestHostActions.ProjectSpeed(kit.Stats.Speed));
        IReadOnlyList<string> languages = Ff7Installation.AvailableLanguages(ff7Root!);
        Assert.NotEmpty(languages);
        foreach (string language in languages)
        {
            CheckWeaponTurns(Ff7Installation.Discover(ff7Root!, language), game, assets, bindings, guest, kit);
        }
    }

    private void CheckWeaponTurns(Ff7Installation installation, GameAssets game, BattleAssets assets, CrossoverBattleBinding[] bindings, Ff7BattleGuestSlotState guest, CrossoverFf8BattleKit kit)
    {
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7Progress progress = original.Progress with { Party = [0, 1, 2] };
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Load(installation);
        Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<SceneFormation> scenes = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        var placement = Ff7PcExecutableData.LoadBattlePlacement(installation);
        var jumps = Ff7PcExecutableData.LoadBattleJumpDeltas(installation);
        var hitmarks = Ff7PcExecutableData.LoadBattleHitmarks(installation, magic);
        var actors = Ff7PcExecutableData.LoadBattleActorModelResources(installation);
        var global = game.ReadNewGameGlobalRandom();
        byte[] saveBank = InitialBattleBank(scenes, progress, kernel, executable, [guest], installation);
        List<string> failures = [];
        List<int> noTarget = [];
        int contacts = 0;
        foreach (SceneFormation formation in scenes.Where(scene => SceneBattleData.Read(scene).Enemies.Count > 0))
        {
            try
            {
                Ff7BattleAnimationResources animations = new(archive, placement, magic, jumps, hitmarks, actors);
                Ff7BattleSession Open(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations, systemMessages: messages, commandResources: commands, installation: installation, openingGuests: snapshot is null ? [guest] : null, japaneseText: installation.Language == "ja", initialSaveBank1: saveBank);
                Ff7BattleSnapshot initial = Open().Capture();
                initial.Actors[0] = initial.Actors[0] with { Gauge = ushort.MaxValue, AwaitingTurn = true };
                Ff7BattleSession battle = Open(initial);
                CrossoverBattleRoster roster = CrossoverBattleRoster.Create(guest.Binding.EncounterId, initial, bindings, []);
                CrossoverGunbladeHostAttack attack = new(roster, kit, assets, game, global, () => battle.Data.Cameras[0], _ => 128);
                battle.BindGuestAttack(attack);
                bool submitted = false;
                bool contacted = false;
                for (int tick = 0; tick < 2400 && battle.Outcome == Ff7BattleOutcome.Fighting; tick++)
                {
                    if (!submitted && battle.ReadyPlayer == 0)
                    {
                        foreach (Ff7BattleActorState target in battle.Actors)
                        {
                            if (target.Actor.Slot >= 4 && battle.SubmitGuestAttack(0, target.Actor.Slot))
                            {
                                submitted = true;
                                break;
                            }
                        }
                    }
                    battle.Advance();
                    contacted |= battle.LastHit is { Source: 0, Target: >= 4 };
                    if (contacted && battle.Action is null)
                    {
                        break;
                    }
                }
                if (!submitted)
                {
                    Assert.DoesNotContain(battle.Actors, actor => actor.Actor.Slot >= 4 && actor.Actor.HitPoints > 0 && (actor.Actor.Conditions & 8) != 0);
                    noTarget.Add(formation.FormationId);
                    continue;
                }
                Assert.True(contacted, $"No weapon contact after the guest's turn, outcome {battle.Outcome}.");
                Assert.Null(attack.Invocation);
                contacts++;
            }
            catch (Exception error)
            {
                failures.Add($"Formation {formation.FormationId}, {error.GetType().Name} in {error.TargetSite?.Name}: {error.Message.Split('\n')[0]}");
            }
        }
        log.WriteLine($"{installation.Language}: guest weapon contacts {contacts}, no target {noTarget.Count} ({string.Join(',', noTarget)})");
        Assert.True(failures.Count == 0, $"{installation.Language}: {failures.Count} failed weapon turns.\n{string.Join('\n', failures.Take(50))}");
        // These are inactive body-only variants. The party-switch script enters their populated counterparts.
        Assert.Equal(new[] { 917, 918, 919, 921, 922, 923, 937, 938, 939 }, noTarget);
    }
}
