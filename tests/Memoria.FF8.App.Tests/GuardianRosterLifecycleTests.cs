using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class GuardianRosterLifecycleTests
{
    [Fact]
    public void RealPackageReconcilesStoryAndRewardStateAndPreservesManagedProgress()
    {
        string game = TestResources.GameDirectory;
        using TempDirectory folder = new();
        string mods = Path.Combine(folder.Path, "Mods");
        string package = Path.Combine(mods, "Memoria", "Guardians");
        string payload = Path.Combine(package, GuardianRosterDocument.PayloadPath);
        Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
        string? selected = Environment.GetEnvironmentVariable("MEMORIA_FF8_GUARDIAN_PACKAGE");
        string path = selected ?? "";
        if (!string.IsNullOrEmpty(selected))
        {
            File.Copy(Path.Combine(path, "mod.json"), Path.Combine(package, "mod.json"));
            File.Copy(Path.Combine(path, GuardianRosterDocument.PayloadPath), payload);
        }
        else
        {
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"test-guardians","name":"Guardian definitions","package":"Memoria","description":{"en":"Test definitions"}}""");
            File.WriteAllText(payload, new GuardianRosterDocument(1, Enum.GetValues<GuardianUnlock>().Skip(1).Select(rule => new GuardianDefinition
            {
                Id = "test/" + rule.ToString().ToLowerInvariant(),
                Name = rule.ToString(),
                Unlock = rule,
                Character = rule == GuardianUnlock.Angelo ? 4 : null,
                AutoSummon = Enum.TryParse(rule.ToString(), out GuardianAutoSummon passive) ? passive : GuardianAutoSummon.None,
                Effects = [new(GuardianEffectKind.Native, 2)],
                Abilities = [1]
            }).ToImmutableArray()).ToJson());
        }

        using GameResourceHost host = new(game, Path.Combine(folder.Path, "Application"), watch: false, modLocations: new(mods, [mods], mods, mods));
        using GameAssets assets = new(game, resources: host.Resources, modelOverrides: host);
        NativeCharacterVitals original = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(0);
        original.Records[4] = original.Records[4] with { MemberFlags = 1 };
        GameSession session = new(GameSession.CreateColdProcess().State with
        {
            Scene = SceneKind.Field,
            FieldId = 999,
            FieldName = "guardian-test",
            CharacterVitals = original,
            SavedBattleFlags = new(NativeInputConfiguration.OriginalInitHash, 6),
            PocketStation = new(NativeInputConfiguration.OriginalInitHash, ImmutableArray.Create(new byte[64]).SetItem(0, 1)),
            ChocoboRewards = new() { AcquiredUniqueRewardIds = ImmutableHashSet.Create("friendship", "mogs_amulet") }
        });
        GuardianForceAbilityApplyPreview preview = session.PreviewGuardianForceAbilities(original.ResolveGuardianForceTemplates(), roster: host.GuardianRules.Roster);
        Assert.Equal(16, session.State.CharacterVitals!.GuardianForces.Length);
        Assert.Equal(23, preview.Vitals.GuardianForces.Length);
        session.CommitPreparedGuardianForceAbilities(session.PrepareGuardianForceAbilities(preview));
        using GameWorld world = new(session, game, resources: host.Resources, sharedAssets: assets, modelOverrides: host, validateWorldPresentation: false);
        string packageId = Assert.Single(host.Mods.Catalog.Packages).Id;
        NativeCharacterVitals active = session.State.CharacterVitals!;
        Assert.Equal(23, active.GuardianForces.Length);
        Assert.Equal(6, Enumerable.Range(16, 7).Count(active.IsGuardianAvailable));
        int Slot(GuardianUnlock condition) => Enumerable.Range(16, 7).Single(id => active.GetGuardianDefinition(id)?.Unlock == condition);
        int odin = Slot(GuardianUnlock.Odin);
        int gilgamesh = Slot(GuardianUnlock.Gilgamesh);
        int phoenix = Slot(GuardianUnlock.Phoenix);
        int angelo = Slot(GuardianUnlock.Angelo);
        Assert.False(active.IsGuardianAvailable(gilgamesh));
        NativeJunctionMenuInput.Validate(new(PlayerActionKind.SelectGuardianForceLearning, angelo, "1"), active.GuardianForces.Length);
        Assert.Throws<ArgumentException>(() => NativeJunctionMenuInput.Validate(new(PlayerActionKind.SelectGuardianForceLearning, 23, "1"), active.GuardianForces.Length));
        Assert.False(active.CanAssignGuardian(0, angelo));
        Assert.Throws<InvalidOperationException>(() => active.ToggleGuardianForceJunction(0, angelo));
        active = active.ToggleGuardianForceJunction(4, angelo).ToggleGuardianForceJunction(0, odin);
        Assert.Contains(angelo, active.ExchangeJunctions(4, 0).Records[4].Junction.GuardianForceAssignments);
        ImmutableArray<int> starting = active.GetGuardianDefinition(odin)!.Learned;
        foreach (int ability in GuardianDefinition.DefaultLearned)
        {
            Assert.Equal(starting.IsEmpty || starting.Contains(ability), active.GuardianForces[odin].HasLearnedAbility(ability));
        }
        Assert.True(active.AllowsAutomaticSummon(GuardianAutoSummon.Phoenix));
        int toggle = active.GetGuardianDefinition(phoenix)!.PassiveAbility;
        active = active.SetGuardianForcePassiveAbilityEnabled(phoenix, toggle, false);
        Assert.False(active.AllowsAutomaticSummon(GuardianAutoSummon.Phoenix));
        active.GuardianForces[odin] = active.GuardianForces[odin] with { Experience = 1412, HitPoints = 13 };
        session.SetCharacterVitals(active);
        session.RestoreNativeSavedBattleFlags(new(NativeInputConfiguration.OriginalInitHash, 12));
        active = session.State.CharacterVitals!;
        Assert.False(active.IsGuardianAvailable(odin));
        Assert.True(active.IsGuardianAvailable(gilgamesh));
        Assert.Equal([gilgamesh], active.Records[0].Junction.GuardianForceAssignments);
        Assert.Equal(1412u, active.GuardianForces[gilgamesh].Experience);
        Assert.Equal(13, active.GuardianForces[gilgamesh].HitPoints);

        string json = JsonSerializer.Serialize(GameplaySaveCharacters.Capture(active));
        NativeCharacterVitals restored = JsonSerializer.Deserialize<GameplaySaveCharacters>(json)!.Restore(original);
        Assert.False(restored.AllowsAutomaticSummon(GuardianAutoSummon.Phoenix));
        NativeCharacterVitals equipped = active.DeepCopy();
        equipped.Records[0] = equipped.Records[0] with { Junction = equipped.Records[0].Junction with { Commands = 21 } };
        session.SetCharacterVitals(equipped);
        GuardianForceAbilityApplyPreview removal = session.PreviewGuardianForceAbilities(original.ResolveGuardianForceTemplates(), roster: []);
        Assert.NotEmpty(removal.Consequences);
        Assert.Equal(0u, removal.Vitals.Records[0].Junction.Commands);
        Assert.Equal(21u, session.State.CharacterVitals!.Records[0].Junction.Commands);
        Assert.True(host.Mods.SetEnabled(packageId, false).Success);
        Assert.True(host.Pump(force: true), string.Join(Environment.NewLine, host.Mods.Diagnostics.Select(entry => entry.Message)));
        world.SynchronizeGameplayTuning();
        Assert.Equal(16, session.State.CharacterVitals!.GuardianForces.Length);
        Assert.True(session.State.CharacterVitals.AllowsAutomaticSummon(GuardianAutoSummon.Phoenix));
        Assert.True(host.Mods.SetEnabled(packageId, true).Success);
        Assert.True(host.Pump(force: true), string.Join(Environment.NewLine, host.Mods.Diagnostics.Select(entry => entry.Message)));
        world.SynchronizeGameplayTuning();
        NativeCharacterVitals enabled = session.State.CharacterVitals!;
        Assert.True(enabled.AllowsAutomaticSummon(GuardianAutoSummon.Phoenix));
        Assert.Equal(1412u, enabled.GuardianForces[gilgamesh].Experience);
        Assert.Equal(13, enabled.GuardianForces[gilgamesh].HitPoints);
    }

    private sealed class TempDirectory : IDisposable
    {
        internal string Path { get; } = Directory.CreateTempSubdirectory("guardian-definitions-").FullName;

        public void Dispose()
        {
            Directory.Delete(Path, true);
        }
    }
}
