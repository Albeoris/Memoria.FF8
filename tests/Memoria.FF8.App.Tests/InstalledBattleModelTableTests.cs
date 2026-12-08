using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using static Memoria.FF8.Tests.NativeBattleTypedFixture;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class InstalledBattleModelTableTests
{
    [Fact]
    public void SelectedActorSoundsAndBothScanCameraDirectoriesReachTheirConsumers()
    {
        string? profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_MODEL_TABLE_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profile), "Configure a verified installed battle model table profile.");
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(profile!, "Mods");
        ModDirectories locations = new(mods, [], mods, mods);
        using GameResourceHost host = new(directory, applicationBaseDirectory: profile, watch: false, modLocations: locations, compatibilityCatalogDirectory: Path.Combine(profile, "Official"));
        using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
        NativeMusicCatalog music = new(host.Resources);
        ImmutableArray<uint> soundTable = assets.ReadNativeBattleGraphicsRules().ActorSounds1120!.Value;
        Assert.Equal(216 * 7, soundTable.Length);
        for (byte model = 161; model <= 165; model++)
        {
            Assert.Equal(400000u, music.BattleActorSound(model, 0));
            NativeBattleModuleSound trigger = NativeBattleTriggerAudio.Resolve501640(model, new(0, 0, 0), 128, soundTable);
            Assert.Equal(400000u, trigger.Sound);
            var sequence = NativeBattleSequenceAudio.Resolve505AB0(new(0, true, 4, 0), OriginalOwner(3), () => null, _ => model, _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), soundTable);
            Assert.Equal(400000u, sequence?.Sound);
            Assert.Equal(0u, music.BattleActorSound(model, 6));
        }
        var bindings = assets.ReadNativeEffectCatalogForEffects([40, 68]);
        var first = Assert.Single(bindings, binding => binding.Effect == 40).ScanCameraProfiles!.Value;
        var second = Assert.Single(bindings, binding => binding.Effect == 68).Effect68Resources!;
        Assert.Equal(262, first.Length);
        AssertProfile(5, -4608, 512, -640, 640);
        AssertProfile(166, -6208, 652, -1040, 1040);
        Assert.Equal(first[261].Bytes.ToArray(), second.ReadCameraProfile(261).Bytes.ToArray());
        Assert.Throws<InvalidDataException>(() => second.ReadCameraProfile(262));

        void AssertProfile(ushort index, params short[] expected)
        {
            byte[] data = first[index].Bytes.ToArray();
            Assert.Equal(expected, Enumerable.Range(0, 4).Select(word => BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(word * 2, 2))));
            Assert.Equal(data, second.ReadCameraProfile(index).Bytes.ToArray());
        }
    }

    [Fact]
    public void ScanningAnInstalledExtendedEnemySetsItsOwnCombatModelBit()
    {
        string? profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_MODEL_TABLE_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profile), "Configure a verified extended battle model profile.");
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(profile!, "Mods");
        using GameResourceHost host = new(directory, applicationBaseDirectory: profile, watch: false, modLocations: new(mods, [], mods, mods), compatibilityCatalogDirectory: Path.Combine(profile, "Official"));
        using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
        world.EnsureField();
        int scan = Assert.Single(world.BattleResources.ActionDefinitions, spell => spell.Ability == BattleAbility.Magic && spell.Name == "Scan").Id;
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(0);
        if ((vitals.Records[0].Junction.GuardianForces & 1) == 0)
        {
            vitals = vitals.ToggleGuardianForceJunction(0, 0);
        }
        vitals = vitals.TeachGuardianForceAbility(0, 20).SetJunctionAbility(0, 0, 20, true).AddMagicUnit(0, scan, out _);
        session.SetCharacterVitals(vitals);
        BattleSession battle = world.PrepareBattleEntry(0, 0, 0, BattleAtbMode.Normal).Battle;
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        BattleCombatant target = battle.Combatants.First(actor => !actor.IsPlayer && actor.ModelId is >= 144 and <= 149);
        const string caster = "party-0";
        for (int tick = 0; tick < 2400 && !battle.CanChoosePlayerCommand(caster); tick++)
        {
            battle.Tick();
        }
        Assert.True(battle.CanChoosePlayerCommand(caster));
        Assert.True(battle.CanRecordPartyScan(target));
        NativeScannedModels before = battle.Capture().NativeScannedModels!;
        Assert.False(before.Contains(target.ModelId));
        battle.QueueAction(caster, target.Id, BattleAbility.Magic, scan);
        for (int tick = 0; tick < 2400 && battle.ScanKnowledge.Observations.IsEmpty; tick++)
        {
            battle.Tick();
        }
        Assert.Contains(battle.ScanKnowledge.Observations, observation => observation.TargetId == target.Id && observation.Observer == BattleObserverSide.Party);
        NativeScannedModels history = battle.Capture().NativeScannedModels!;
        Assert.True(history.Contains(target.ModelId));
        Assert.Equal(1u << (target.ModelId - 144), before.Words[5] ^ history.Words[5]);
        Assert.True(battle.ForkForContinuation().Capture().NativeScannedModels!.SameValue(history));
    }

    [Fact]
    public void StandalonePackageCanSupplyTheSameBinaryTables()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-battle-model-tables-");
        try
        {
            string mods = Path.Combine(temp.FullName, "Mods");
            string package = Path.Combine(mods, "Memoria", "BattleTables");
            Directory.CreateDirectory(Path.Combine(package, "exe"));
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"battle-table-fixture","name":"Battle tables","package":"Fixtures","description":{"en":"Selected binary table fixture."}}""");
            byte[] sounds = new byte[NativeBattleActorSounds.ExtendedByteLength];
            BinaryPrimitives.WriteUInt32LittleEndian(sounds.AsSpan(200 * 7 * sizeof(uint)), 220037);
            File.WriteAllBytes(Path.Combine(package, NativeDataResourceFiles.BattleActorSoundsPath), sounds);
            byte[] camera = new byte[NativeBattleScanCameraProfile.ExtendedByteLength];
            BinaryPrimitives.WriteInt16LittleEndian(camera.AsSpan(261 * 16), -4000);
            File.WriteAllBytes(Path.Combine(package, NativeDataResourceFiles.BattleScanCamerasPath), camera);
            string directory = TestResources.GameDirectory;
            using GameResourceHost host = new(directory, applicationBaseDirectory: temp.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
            Assert.Equal(220037u, new NativeMusicCatalog(host.Resources).BattleActorSound(200, 0));
            Assert.Equal(-4000, BinaryPrimitives.ReadInt16LittleEndian(assets.ReadNativeScanCameraProfile(261).Bytes.AsSpan()));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(NativeDataResourceFiles.BattleActorSoundsPath, 6048)]
    [InlineData(NativeDataResourceFiles.BattleScanCamerasPath, 4192)]
    public void NativePackageModelTablesRejectTruncatedData(string path, int size)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        using NativeDataResourceValidator validator = new(assets.Resources);
        var key = new ResourceKey(path);
        byte[] bytes = new byte[size];
        Assert.Throws<InvalidDataException>(() => validator.Validate(Content(bytes[..^1]), null));
        validator.Validate(Content(bytes), null);

        ResourceContent Content(byte[] data) => new(key, "bin", 1, "fixture", () => new MemoryStream(data, writable: false));
    }
}
