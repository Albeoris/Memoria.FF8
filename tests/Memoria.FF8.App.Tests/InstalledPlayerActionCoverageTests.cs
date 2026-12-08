using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledPlayerActionCoverageTests(ITestOutputHelper output)
{
    [Fact]
    public void SelectedIceWindPublishesTargetGeometryAndSelectedAudioWithOneItemContact()
    {
        const string fixtureKey = "App.Tests.InstalledPlayerActionCoverageTests.SelectedIceWind";
        byte[] program = File.ReadAllBytes(TestResources.FixturePath(fixtureKey + ".program"));
        byte[] camera = File.ReadAllBytes(TestResources.FixturePath(fixtureKey + ".camera"));
        byte[] ogg = File.ReadAllBytes(TestResources.FixturePath(fixtureKey + ".sound"));
        byte[] selectedItem = File.ReadAllBytes(TestResources.FixturePath(fixtureKey + ".item"));
        Assert.Equal(24, selectedItem.Length);
        string directory = TestResources.GameDirectory;
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-ice-wind-");
        try
        {
            string mods = Path.Combine(temporary.FullName, "Mods");
            string binaries = Path.Combine(mods, "Junction", "ArchiveMembers");
            Directory.CreateDirectory(Path.Combine(binaries, "fujineffects"));
            Directory.CreateDirectory(Path.Combine(binaries, "sfx"));
            File.WriteAllText(Path.Combine(binaries, "mod.xml"), "<ModInfo><Name>Battle archive members</Name></ModInfo>");
            File.WriteAllText(Path.Combine(binaries, "mod.ini"), "enabled = 1");
            File.WriteAllBytes(Path.Combine(binaries, "fujineffects", "effect_350.fxprog"), program);
            File.WriteAllBytes(Path.Combine(binaries, "sfx", "battle_1338.ogg"), ogg);

            using IResourceSource installed = GameDataSourceFactory.Open(directory, null, "en");
            ResourceService stock = new(installed);
            byte[] kernel = stock.Read(new ResourceKey("main/kernel.bin"));
            int table = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(kernel.AsSpan(4 + 4 * 7));
            const int item = 20;
            const ushort effect = 350;
            Assert.Equal(effect, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(selectedItem.AsSpan(4)));
            selectedItem.AsSpan(4).CopyTo(kernel.AsSpan(table + item * 24 + 4));
            File.WriteAllBytes(Path.Combine(binaries, "kernel.bin"), kernel);

            string package = Path.Combine(mods, "Memoria", "IceWind");
            string payload = Path.Combine(package, NativeEffectPresentationPolicies.Directory, $"{effect}-native-program-alias.json");
            Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"ice-wind-fixture","name":"Ice wind","package":"Fixtures","description":{"en":"Ice wind fixture."}}""");
            NativeBattleIceWind options = new(2, 3, 8, 23, 38, 8, 30, 384, 400108,
                new(30, 1500, 800, 1600, 3200, 40, 40, 1, -300, 512), new(3000, 3570, 500, 10), new(5, 800, 1024, 1536, 2560), 0xF1, 1500);
            File.WriteAllText(payload, System.Text.Json.JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                effect,
                operation = "ice-wind-alias",
                sourceEffect = 173,
                texture = "mag172.tim",
                cameraProgramSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(program)),
                iceWind = options
            }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
            File.WriteAllText(Path.Combine(package, NativeBattlePresentationRateResources.DocumentPath), """{"schemaVersion":1,"hostRate":30}""");

            using GameResourceHost resources = new(directory, applicationBaseDirectory: temporary.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            NativeBattleEffectBinding selected = assets.ReadNativeEffectCatalogForEffects([effect])[effect - 1];
            Assert.Equal(camera, selected.Effect173Resources!.Camera.Data.ToArray());
            Assert.Equal(ogg, selected.Effect173Resources.SelectedOgg.ToArray());

            using PreparedBattle fixture = new(formation: 67, selectedResources: resources.Resources, itemCommand: true, extraItem: item);
            const string caster = "party-0";
            BattleSession battle = fixture.CreateReady(caster);
            BattleCombatant actor = battle.Combatants.Single(entry => entry.Id == caster);
            int before = Assert.Single(battle.Items, stock => stock.Id == item).Count;
            BattleHudController hud = Hud(battle, caster, BattleAbility.Item);
            Pick(hud, item);
            List<NativeBattleModuleSound> sounds = [];
            bool crystal = false;
            bool trail = false;
            int maximumPuffs = 0;
            int? contactAge = null;
            BattleSession? fork = null;
            Assert.Equal(new[] { effect }, Resolve(battle, actor, hud, "Ice wind", inspectFrame: current =>
            {
                BattlePresentationProcess presentation = current.Presentation!;
                sounds.AddRange(presentation.LastStep.Sounds.Where(sound => sound.Sound == options.Sound));
                if (fork is not null)
                {
                    fork.Tick();
                    Assert.Equal(presentation.Graphics.OriginalEffect?.RequestedEffect, fork.Presentation!.Graphics.OriginalEffect?.RequestedEffect);
                    Assert.Equal(current.Items.ToArray(), fork.Items.ToArray());
                    Assert.Equal(presentation.NativeEffectMemory!.Effect173!.IceTrailSpots.AsEnumerable(), fork.Presentation.NativeEffectMemory!.Effect173!.IceTrailSpots.AsEnumerable());
                    Assert.Equal(current.Combatants.Select(entry => entry.CurrentHp), fork.Combatants.Select(entry => entry.CurrentHp));
                }
                if (presentation.Graphics.OriginalEffect is not { RequestedEffect: effect } active || presentation.NativeEffectMemory?.Effect173 is not { } state)
                {
                    return;
                }
                maximumPuffs = Math.Max(maximumPuffs, Enumerable.Range(0, 100).Count(index => (state.ReadDword(NativeBattleEffect173Profile.FirstRecordsAddress + (uint)(24 * index)) & 2) != 0));
                var tasks = active.Pools.SelectMany(pool => pool.Slots).Where(task => (task.Flags & 1) != 0);
                crystal |= tasks.Any(task => task.Callback == 0x5D90B0);
                trail |= tasks.Any(task => task.Callback == 0x5D83E0);
                if (contactAge is null && current.Events.Any(entry => entry.Kind == "EffectContact" && entry.ActorId == caster))
                {
                    contactAge = Assert.Single(tasks, task => task.Callback == NativeBattleEffect173Profile.MainCallback).ReadWord(12) - 1;
                }
                if (fork is null && trail)
                {
                    fork = current.ForkForContinuation();
                }
            }));
            Assert.Equal(30, maximumPuffs);
            Assert.True(crystal);
            Assert.True(trail);
            Assert.NotNull(fork);
            Assert.Equal(options.ContactTick, contactAge);
            Assert.Equal(ogg, Assert.Single(sounds).SelectedOgg.ToArray());
            string tools = new MovieClock(GameSession.CreateColdProcess(), directory).ToolsDirectory;
            PcmAudio sound = FieldAudioPresentation.DecodeSelectedBattleSound(tools, Assert.Single(sounds).SelectedOgg);
            Assert.NotEmpty(sound.Bytes);
            Assert.Contains(sound.Bytes, value => value != 0);
            Assert.Single(battle.Events, entry => entry.Kind == "EffectContact" && entry.ActorId == caster);
            Assert.Equal(before - 1, Assert.Single(battle.Items, entry => entry.Id == item).Count);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Fact]
    public void SelectedCannonSmokePublishesTheCanisterAndCloudWithOneItemContact()
    {
        const string fixtureKey = "App.Tests.InstalledPlayerActionCoverageTests.SelectedSmoke";
        string textureFile = TestResources.FixturePath(fixtureKey + ".texture");
        string cameraFile = TestResources.FixturePath(fixtureKey + ".camera");
        byte[] selectedItem = File.ReadAllBytes(TestResources.FixturePath(fixtureKey + ".item"));
        Assert.Equal(24, selectedItem.Length);
        string directory = TestResources.GameDirectory;
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-cannon-smoke-");
        try
        {
            string mods = Path.Combine(temporary.FullName, "Mods");
            string binaries = Path.Combine(mods, "Junction", "ArchiveMembers");
            Directory.CreateDirectory(Path.Combine(binaries, "magic"));
            File.WriteAllText(Path.Combine(binaries, "mod.xml"), "<ModInfo><Name>Battle archive members</Name></ModInfo>");
            File.WriteAllText(Path.Combine(binaries, "mod.ini"), "enabled = 1");
            File.Copy(textureFile, Path.Combine(binaries, "magic", "smokegr.tim"));

            using IResourceSource installed = GameDataSourceFactory.Open(directory, null, "en");
            ResourceService stock = new(installed);
            byte[] kernel = stock.Read(new ResourceKey("main/kernel.bin"));
            int table = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(kernel.AsSpan(4 + 4 * 7));
            const int item = 20;
            const ushort effect = 360;
            Assert.Equal(effect, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(selectedItem.AsSpan(4)));
            selectedItem.AsSpan(4).CopyTo(kernel.AsSpan(table + item * 24 + 4));
            File.WriteAllBytes(Path.Combine(binaries, "kernel.bin"), kernel);

            string package = Path.Combine(mods, "Memoria", "CannonSmoke");
            string payload = Path.Combine(package, NativeEffectPresentationPolicies.Directory, $"{effect}-native-program-alias.json");
            Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"cannon-smoke-fixture","name":"Cannon smoke","package":"Fixtures","description":{"en":"Smoke renderer fixture."}}""");
            NativeBattleCannonSmoke options = new(249, 12, 10, 14,
                new(140, 5, 60, 60, 200, 20, 170, 5, 768, 3072, 2560, 4, 2, 14, 6, 4, 6, 4, 118, 118, 118, 118, 30, 40),
                new(1024, 300, 40, 255, 9), new(2, 60, 896, 512, 80, 12, 6, 110, 120));
            File.WriteAllText(payload, System.Text.Json.JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                effect,
                operation = "cannon-smoke-alias",
                sourceEffect = 151,
                texture = "smokegr.tim",
                cameraDurationMultiplier = 2,
                smoke = options
            }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
            File.WriteAllText(Path.Combine(package, NativeBattlePresentationRateResources.DocumentPath), """{"schemaVersion":1,"hostRate":30}""");

            using GameResourceHost resources = new(directory, applicationBaseDirectory: temporary.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            NativeBattleEffectBinding selected = assets.ReadNativeEffectCatalogForEffects([effect])[effect - 1];
            Assert.Equal(File.ReadAllBytes(cameraFile), selected.CannonBlow151Resources!.Camera.Data.ToArray());
            Assert.Equal(File.ReadAllBytes(textureFile), selected.InitializerAsset!.Data.ToArray());
            var bank = Assert.IsType<NativeBattleCannonSmokeSprites>(selected.CannonBlow151Resources.Smoke);
            Assert.False(bank.Additive.Bytes.AsSpan().SequenceEqual(bank.Subtractive.Bytes.AsSpan()));

            using PreparedBattle fixture = new(formation: 67, selectedResources: resources.Resources, itemCommand: true, extraItem: item);
            const string caster = "party-0";
            BattleSession battle = fixture.CreateReady(caster);
            BattleCombatant actor = battle.Combatants.Single(entry => entry.Id == caster);
            int before = Assert.Single(battle.Items, stock => stock.Id == item).Count;
            BattleHudController hud = Hud(battle, caster, BattleAbility.Item);
            Pick(hud, item);
            int maximumPuffs = 0;
            int sounds = 0;
            HashSet<uint> blendModes = [];
            bool canister = false;
            BattleSession? fork = null;
            Assert.Equal(new[] { effect }, Resolve(battle, actor, hud, "Smoke projectile", inspectFrame: current =>
            {
                BattlePresentationProcess presentation = current.Presentation!;
                sounds += presentation.LastStep.Sounds.Count(sound => sound.Sound == 400089);
                foreach (var packet in presentation.Graphics.PrimitiveFrame!.LastCommands.Select(entry => entry.Command))
                {
                    if (packet.Words.Length == 9 && packet.Words[2] >> 22 == 249)
                    {
                        blendModes.Add((packet.Words[4] >> 21) & 3);
                    }
                }
                if (fork is not null)
                {
                    fork.Tick();
                    Assert.Equal(presentation.NativeEffectMemory?.CannonBlow151?.Smoke, fork.Presentation!.NativeEffectMemory?.CannonBlow151?.Smoke, SmokeStateComparer.Instance);
                }
                if (presentation.NativeEffectMemory?.CannonBlow151?.Smoke is not { } state)
                {
                    return;
                }
                canister |= state.PathPoint is > 0 and < 32;
                int alive = state.Puffs.Count(puff => puff is not null);
                maximumPuffs = Math.Max(maximumPuffs, alive);
                if (fork is null && alive >= 140)
                {
                    fork = current.ForkForContinuation();
                }
            }));
            Assert.True(canister);
            Assert.True(maximumPuffs >= 140);
            Assert.Contains(1u, blendModes);
            Assert.Contains(2u, blendModes);
            Assert.NotNull(fork);
            Assert.Null(battle.Presentation!.NativeEffectMemory?.CannonBlow151?.Smoke);
            Assert.Equal(1, sounds);
            Assert.Single(battle.Events, entry => entry.Kind == "EffectContact" && entry.ActorId == caster);
            Assert.Equal(before - 1, Assert.Single(battle.Items, entry => entry.Id == item).Count);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    private sealed class SmokeStateComparer : IEqualityComparer<NativeBattleCannonSmokeState?>
    {
        internal static SmokeStateComparer Instance { get; } = new();

        public bool Equals(NativeBattleCannonSmokeState? first, NativeBattleCannonSmokeState? second)
        {
            return first is null ? second is null : second is not null && first.Tick == second.Tick && first.PathPoint == second.PathPoint &&
                first.PathStep == second.PathStep && first.CanisterAge == second.CanisterAge && first.Puffs.SequenceEqual(second.Puffs);
        }

        public int GetHashCode(NativeBattleCannonSmokeState? value) => value?.Tick ?? 0;
    }

    [Theory]
    [InlineData("Cure", 1, 356, "curesq.tim")]
    [InlineData("Potion", 50, 353, "mag000-049.tim")]
    [InlineData("X-Potion", 50, 355, "mag000-049.tim")]
    [InlineData("Cura", 25, 357, "curasq.tim")]
    [InlineData("Curaga", 28, 358, "curagasq.tim")]
    public void SelectedHealingAliasUsesItsAlternateTextureAndRetimedCamera(string spellName, ushort source, ushort alias, string filename)
    {
        string fixtureKey = $"App.Tests.InstalledPlayerActionCoverageTests.SelectedHealing.{source}";
        bool item = source == 50;
        BattleAbility ability = item ? BattleAbility.Item : BattleAbility.Magic;
        string? authoredTexture = item ? null : TestResources.FixturePath(fixtureKey + ".texture");
        string authoredCamera = TestResources.FixturePath(fixtureKey + ".camera");
        string directory = TestResources.GameDirectory;
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-healing-alias-");
        try
        {
            string mods = Path.Combine(temporary.FullName, "Mods");
            string binaries = Path.Combine(mods, "Junction", "ArchiveMembers");
            Directory.CreateDirectory(Path.Combine(binaries, "magic"));
            File.WriteAllText(Path.Combine(binaries, "mod.xml"), "<ModInfo><Name>Battle archive members</Name></ModInfo>");
            File.WriteAllText(Path.Combine(binaries, "mod.ini"), "enabled = 1");
            if (authoredTexture is not null)
            {
                File.Copy(authoredTexture, Path.Combine(binaries, "magic", filename));
            }
            string? expectedAura = null;
            string? programDigest = null;
            if (source == 25)
            {
                string guide = TestResources.FixturePath(fixtureKey + ".program");
                byte[] program = File.ReadAllBytes(guide);
                programDigest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(program));
                expectedAura = File.ReadLines(guide).Single(line => line.StartsWith("data layouts.aura ", StringComparison.Ordinal))["data layouts.aura ".Length..];
                string programPath = Path.Combine(binaries, "FujinEffects", $"effect_{alias:000}.fxprog");
                Directory.CreateDirectory(Path.GetDirectoryName(programPath)!);
                File.WriteAllBytes(programPath, program);
            }

            using IResourceSource installed = GameDataSourceFactory.Open(directory, null, "en");
            ResourceService stock = new(installed);
            using BattleAssets originalBattle = new(directory, resources: stock);
            int actionId = Assert.Single(originalBattle.ActionDefinitions, action => action.Ability == ability && action.Name == spellName).Id;
            byte[] kernel = stock.Read(new ResourceKey("main/kernel.bin"));
            int table = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(kernel.AsSpan(4 + 4 * (item ? 7 : 1)));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(kernel.AsSpan(table + actionId * (item ? 24 : 60) + 4), alias);
            File.WriteAllBytes(Path.Combine(binaries, "kernel.bin"), kernel);

            string package = Path.Combine(mods, "Memoria", "HealingAlias");
            string payload = Path.Combine(package, NativeEffectPresentationPolicies.Directory, $"{alias}-native-program-alias.json");
            Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"healing-alias-fixture","name":"Healing alias","package":"Fixtures","description":{"en":"Healing renderer fixture."}}""");
            File.WriteAllText(payload, System.Text.Json.JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                effect = alias,
                operation = "healing-program-alias",
                sourceEffect = source,
                texture = filename,
                cameraDurationMultiplier = 2,
                auraProgramSha256 = programDigest,
                ringTuning = alias switch
                {
                    353 => new NativeBattleCureRingTuning
                    {
                        RingScale = 3072,
                        RingEndTick = 16,
                        GlowTicks = 16,
                        GlowBrightness = 40,
                        SparkleLastTick = 6,
                        MoteCounts = [1, 1, 1, 1],
                        GlintsEnabled = false
                    },
                    355 => new NativeBattleCureRingTuning
                    {
                        RingScale = 6144,
                        RingRadiusNumerator = 0,
                        RingAngleStep = 0,
                        RingClimbAbove = 400,
                        RingClimbTicks = 18,
                        RingEndTick = 22,
                        SecondaryRingTick = 6,
                        GlowTicks = 24,
                        GlowBrightness = 110,
                        GlowFade = 4,
                        SparkleFirstTick = 4,
                        SparkleLastTick = 20,
                        SparkleScale = 5120,
                        SparkleFrames = 14,
                        SparkleSpread = 64,
                        SparkleRiseMinimum = 24,
                        SparkleRiseMaximum = 56,
                        MoteTicks = [2, 6, 10, 16],
                        MoteCounts = [2, 3, 3, 1],
                        MoteRadiusNumerator = 2,
                        MoteRadiusDenominator = 1,
                        MoteRadiusMaximum = 1400,
                        MoteDropMinimum = 44,
                        MoteDropMaximum = 48,
                        MoteRiseMinimum = 14,
                        MoteRiseMaximum = 30,
                        GlintLastTick = 17,
                        GlintTicks = [15, 16, 17, 99],
                        GlintCounts = [2, 2, 1, 0]
                    },
                    _ => null
                }
            }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
            File.WriteAllText(Path.Combine(package, NativeBattlePresentationRateResources.DocumentPath), """{"schemaVersion":1,"hostRate":30}""");

            using GameResourceHost resources = new(directory, applicationBaseDirectory: temporary.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            var effects = assets.ReadNativeEffectCatalogForEffects([source, alias]);
            NativeBattleEffectBinding selected = effects[alias - 1];
            Assert.Equal(alias, selected.Effect);
            Assert.Equal(effects[source - 1].Entry, selected.Entry);
            Assert.Equal(effects[source - 1].Initializer, selected.Initializer);
            NativeBattleEffectHeapAllocation camera = selected.CureResources?.Animation ?? selected.CuraResources?.Animation ?? selected.CuragaResources!.Animation;
            Assert.Equal(File.ReadAllBytes(authoredCamera), camera.Data.ToArray());
            if (expectedAura is not null)
            {
                Assert.Equal(Convert.FromHexString(expectedAura), selected.CuraResources!.Scenes[1].Data.ToArray());
            }
            NativeBattleEffectInitializerAsset texture = Assert.Single(NativeBattleEffectInitializerPolicy.Assets(selected));
            Assert.Equal(filename, texture.Name);
            byte[] expectedTexture = authoredTexture is null ? stock.Read(new ResourceKey($"magic/{filename}")) : File.ReadAllBytes(authoredTexture);
            Assert.Equal(expectedTexture, texture.Data.ToArray());

            using PreparedBattle fixture = new(selectedResources: resources.Resources, itemCommand: item, extraItem: item ? actionId : null);
            string caster = item || actionId <= 25 ? "party-0" : "party-1";
            BattleSession battle = fixture.CreateReady(caster);
            BattleCombatant actor = battle.Combatants.Single(entry => entry.Id == caster);
            actor.CurrentHp = 1;
            int RemainingStock() => item ? battle.Items.FirstOrDefault(entry => entry.Id == actionId)?.Count ?? 0 : Stock(actor, actionId);
            int before = RemainingStock();
            Assert.True(before > 0);
            BattleHudController hud = Hud(battle, caster, ability);
            while (hud.MagicNextSectionAvailable && !hud.ActionChoices.Any(choice => choice.Id == actionId))
            {
                hud.Navigate(MenuInput.PageRight);
            }
            Pick(hud, actionId);
            int simultaneousRings = 0;
            int firstSecondaryTick = -1;
            Assert.Equal(new[] { alias }, Resolve(battle, actor, hud, spellName, actor.Id, inspectFrame: current =>
            {
                if (!item || current.Presentation!.Graphics.OriginalEffect is not { Cure: not null } active)
                {
                    return;
                }
                NativeBattleCureFamilyProfile profile = NativeBattleCureFamilyProfile.ForEffect(source);
                NativeBattleModulePoolTask[] live = active.Pools[2].Slots.Where(task => (task.Flags & 1) != 0 && task.Callback == profile.Callback(0x8D6D80)).ToArray();
                simultaneousRings = Math.Max(simultaneousRings, live.Length);
                if (alias == 355 && firstSecondaryTick < 0 && live.Any(task => task.ReadWord(NativeBattleCureParticles.RingRoleOffset) == 1))
                {
                    firstSecondaryTick = Assert.Single(active.Pools[1].Slots, task => (task.Flags & 1) != 0).ReadWord(0x24);
                }
            }));
            Assert.Equal(alias == 355 ? 2 : item ? 1 : 0, simultaneousRings);
            Assert.Equal(alias == 355 ? 7 : -1, firstSecondaryTick);
            Assert.Single(battle.Events, entry => entry.Kind == "EffectContact" && entry.ActorId == caster);
            Assert.True(actor.CurrentHp > 1);
            Assert.Equal(before - 1, RemainingStock());
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Fact]
    public void SelectedBioCinematicPlaysItsTwoFilesThroughTheExistingBattleOwner()
    {
        const string fixtureKey = "App.Tests.InstalledPlayerActionCoverageTests.SelectedCinematic";
        string source0 = TestResources.FixturePath(fixtureKey + ".0");
        string source1 = TestResources.FixturePath(fixtureKey + ".1");
        string directory = TestResources.GameDirectory;
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-cinematic-alias-");
        try
        {
            string mods = Path.Combine(temporary.FullName, "Mods");
            string binaries = Path.Combine(mods, "Junction", "ArchiveMembers");
            Directory.CreateDirectory(Path.Combine(binaries, "magic"));
            File.WriteAllText(Path.Combine(binaries, "mod.xml"), "<ModInfo><Name>Battle archive members</Name></ModInfo>");
            File.WriteAllText(Path.Combine(binaries, "mod.ini"), "enabled = 1");
            File.Copy(source0, Path.Combine(binaries, "magic", "mag348_b.00"));
            File.Copy(source1, Path.Combine(binaries, "magic", "mag348_b.01"));

            using IResourceSource installed = GameDataSourceFactory.Open(directory, null, "en");
            ResourceService stock = new(installed);
            using BattleAssets originalBattle = new(directory, resources: stock);
            int spellId = Assert.Single(originalBattle.ActionDefinitions, action => action.Ability == BattleAbility.Magic && action.Name == "Bio").Id;
            byte[] kernel = stock.Read(new ResourceKey("main/kernel.bin"));
            int spellTable = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(kernel.AsSpan(8));
            // Select the alias on the existing spell without replacing any unrelated gameplay records.
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(kernel.AsSpan(spellTable + spellId * 60 + 4), 349);
            File.WriteAllBytes(Path.Combine(binaries, "kernel.bin"), kernel);

            string package = Path.Combine(mods, "Memoria", "CinematicAlias");
            string payload = Path.Combine(package, NativeEffectPresentationPolicies.Directory, "349-cinematic-program-alias.json");
            Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"cinematic-alias-fixture","name":"Cinematic alias","package":"Fixtures","description":{"en":"Paired cinematic fixture."}}""");
            File.WriteAllText(payload, """{"schemaVersion":1,"effect":349,"sourceEffect":231,"initializerStem":"mag348_b"}""");

            using GameResourceHost resources = new(directory, applicationBaseDirectory: temporary.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            var effects = assets.ReadNativeEffectCatalogForEffects([231, 349]);
            NativeBattleEffectBinding selected = effects[348];
            NativeBattleEffectBinding unchanged = effects[230];
            Assert.Equal(349, selected.Effect);
            Assert.Equal(231, selected.CinematicProgramEffect);
            Assert.Equal(unchanged.Entry, selected.Entry);
            Assert.Equal(unchanged.Initializer, selected.Initializer);
            Assert.Equal("mag348_b", selected.CinematicResources!.InitializerFileStem);
            var files = NativeBattleEffectInitializerPolicy.Assets(selected);
            Assert.Equal(new[] { "mag348_b.00", "mag348_b.01" }, files.Select(file => file.Name));
            Assert.Equal(File.ReadAllBytes(source0), files[0].Data.ToArray());
            Assert.Equal(File.ReadAllBytes(source1), files[1].Data.ToArray());
            Assert.Equal("mag230_b.00", NativeBattleEffectInitializerPolicy.Assets(unchanged)[0].Name);

            using PreparedBattle fixture = new(selectedResources: resources.Resources);
            string caster = spellId <= 25 ? "party-0" : "party-1";
            BattleSession battle = fixture.CreateReady(caster);
            BattleCombatant actor = battle.Combatants.Single(item => item.Id == caster);
            BattleHudController hud = Hud(battle, caster, BattleAbility.Magic);
            while (hud.MagicNextSectionAvailable && !hud.ActionChoices.Any(choice => choice.Id == spellId))
            {
                hud.Navigate(MenuInput.PageRight);
            }
            Pick(hud, spellId);
            Assert.Equal(new ushort[] { 349 }, Resolve(battle, actor, hud, "Bio"));
            Assert.Single(battle.Events, item => item.Kind == "EffectContact" && item.ActorId == caster);
            Assert.Equal(1, Stock(actor, spellId));
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectedEntityShatterUsesItsResidentGeometryAlongsideAnOrdinaryFireCast(bool splitCadence)
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-entity-shatter-");
        try
        {
            string directory = TestResources.GameDirectory;
            string mods = Path.Combine(temporary.FullName, "Mods");
            string package = Path.Combine(mods, "Memoria", "EntityShatter");
            string payload = Path.Combine(package, NativeEffectPresentationPolicies.Directory, "359-entity-shatter.json");
            Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"entity-shatter-fixture","name":"Entity shatter","package":"Fixtures","description":{"en":"Resident shatter fixture."}}""");
            File.WriteAllText(payload, """{"schemaVersion":1,"effect":359,"operation":"entity-shatter","shatter":{"model":8,"scale":5120,"turn":0,"wholeTicks":3,"sound":114,"breakSound":null,"speed":20,"speedRandom":16,"rise":12,"gravity":4,"spin":160,"life":14,"fadeAfter":6,"burstModel":4,"burstScale":1024,"burstTicks":0}}""");
            if (splitCadence)
            {
                File.WriteAllText(Path.Combine(package, NativeBattlePresentationRateResources.DocumentPath), """{"schemaVersion":1,"hostRate":30}""");
            }
            using GameResourceHost resources = new(directory, applicationBaseDirectory: temporary.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            NativeBattleShatterProgram program = Assert.IsType<NativeBattleShatterProgram>(assets.ReadNativeShatterProgram(359));
            Assert.Equal(8, program.Whole.Id);
            Assert.NotEmpty(program.Fragments);
            Assert.All(program.Fragments, face => Assert.True(face.Mesh.Bytes.Length < program.Whole.Bytes.Length));
            using PreparedBattle fixture = new(selectedResources: resources.Resources);
            const string caster = "party-0";
            BattleSession battle = fixture.CreateReady(caster);
            SelectInstalledMagic(battle, caster, "Fire");
            BattlePresentationProcess presentation = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
            for (int callback = 0; callback < 480 && presentation.Graphics.OriginalEffect is not { Binding.Entry: 0x6298A0, ReturnedDescriptor: > 0 }; callback++)
            {
                battle.Tick();
            }
            NativeBattleOriginalEffectState fire = Assert.IsType<NativeBattleOriginalEffectState>(presentation.Graphics.OriginalEffect);
            Assert.Equal(0x6298A0u, fire.Binding.Entry);
            BattleEnemyActorModel target = battle.ReadBattlePresentationRoster().Owners.OfType<BattleEnemyActorModel>().First();
            BattleSession withoutShatter = battle.ForkForContinuation();
            Assert.False(presentation.TryScheduleNativeShatter(358, target));
            Assert.True(presentation.TryScheduleNativeShatter(359, target));
            Assert.Equal(fire.ReturnedDescriptor, presentation.Graphics.OriginalEffect!.ReturnedDescriptor);
            int startSounds = 0;
            for (int callback = 0; callback < 2 && Assert.Single(presentation.CaptureSnapshot().EntityShatters).NextTick == 0; callback++)
            {
                battle.Tick();
                withoutShatter.Tick();
                startSounds += presentation.LastStep.Sounds.Count(sound => sound.Sound == 114 && sound.Flags == 0x8000);
            }
            Assert.Equal(1, startSounds);
            Assert.Equal(1, Assert.Single(presentation.CaptureSnapshot().EntityShatters).NextTick);
            BattleSession fork = battle.ForkForContinuation();
            BattlePresentationProcess restored = Assert.IsType<BattlePresentationProcess>(fork.Presentation);
            int visibleWhole = 0;
            int visibleShards = 0;
            for (int callback = 1; callback <= 34 && !presentation.CaptureSnapshot().EntityShatters.IsEmpty; callback++)
            {
                battle.Tick();
                withoutShatter.Tick();
                fork.Tick();
                Assert.DoesNotContain(presentation.LastStep.Sounds, sound => sound.Sound == 114);
                var actual = Commands(presentation);
                Assert.Equal(actual, Commands(restored));
                if (presentation.CaptureSnapshot().EntityShatters.FirstOrDefault() is { } run)
                {
                    if (run.LastDrawnTick < 3)
                    {
                        visibleWhole += actual.Length;
                    }
                    else
                    {
                        visibleShards += actual.Length;
                    }
                }
            }
            Assert.True(visibleWhole > 0);
            Assert.True(visibleShards > 0);
            Assert.Empty(presentation.CaptureSnapshot().EntityShatters);
            Assert.Empty(restored.CaptureSnapshot().EntityShatters);
            BattleSnapshot effectBranch = battle.CaptureForContinuation();
            BattleSnapshot plain = withoutShatter.CaptureForContinuation();
            Assert.Equal(plain.Random!.Indexes, effectBranch.Random!.Indexes);
            Assert.Equal(plain.NativeCrtRandom, effectBranch.NativeCrtRandom);
            Assert.Equal(plain.MagicVitals!.MagicSystem.CommittedActionIds, effectBranch.MagicVitals!.MagicSystem.CommittedActionIds);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }

        static (int Primitive, string Words)[] Commands(BattlePresentationProcess process) => process.Graphics.PrimitiveFrame!.LastCommands
            .Where(item => item.Command.PilotGeometry?.Identity.Effect == 359)
            .Select(item => (item.Command.PilotGeometry!.Identity.Primitive, string.Join(" ", item.Command.Words))).ToArray();
    }

    [Fact]
    public void SelectedThirtyHertzBattleRunsCommonClockStageAndFireAcrossAFork()
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-battle-rate-");
        try
        {
            string directory = TestResources.GameDirectory;
            string mods = Path.Combine(temporary.FullName, "Mods");
            string package = Path.Combine(mods, "Memoria", "BattlePresentation");
            Directory.CreateDirectory(Path.Combine(package, "tables"));
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"battle-rate-fixture","name":"Battle presentation","package":"Fixtures","description":{"en":"Original battle timing fixture."}}""");
            File.WriteAllText(Path.Combine(package, NativeBattlePresentationRateResources.DocumentPath), """{"schemaVersion":1,"hostRate":30}""");
            File.WriteAllText(Path.Combine(package, NativeBattleStageMotionResources.DocumentPath), """{"schemaVersion":1,"motion":{"skyRotationShift":4,"textureFrameShift":4,"shakePhaseBit":1,"pulseAngleStep":64,"colorTransitionTicks":10,"colorTransitionShift":11,"windDurationUnit":60,"windCameraAngleStep":4,"vertexSineScale":2,"vertexBias":9216}}""");
            using GameResourceHost resources = new(directory, applicationBaseDirectory: temporary.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            Assert.Equal(30, assets.ReadNativeBattleGraphicsRules().PresentationHostRate);
            Assert.Equal(0x2400, assets.ReadNativeBattleGraphicsRules().StageMotion!.VertexBias);
            using PreparedBattle fixture = new(formation: 104, selectedResources: resources.Resources);
            const string caster = "party-0";
            BattleSession battle = fixture.Battle;
            BattlePresentationProcess presentation = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
            Assert.Equal(19, battle.ReadDefinition().StageId);
            Assert.Equal(30, presentation.Cadence.CallbacksPerSecond);
            BattleCombatant casterActor = battle.Combatants.Single(actor => actor.Id == caster);
            casterActor.NativeAtb = casterActor.NativeAtb! with { Current = 0 };
            long logicBefore = battle.Frame;
            long dataBefore = presentation.Graphics.Callback;
            uint uiBefore = presentation.Graphics.UiServices!.Counter;
            uint publicationsBefore = presentation.Graphics.UiServices.WindowPublicationCount;
            byte phaseBefore = presentation.Graphics.UiServices.WindowFrame.GetValueOrDefault();
            long examBefore = battle.NativeExamTimer!.ClockCalls;
            Assert.False(battle.WillAdvanceNativeGraphicsPresentation(TimeSpan.FromMilliseconds(20)));
            Assert.True(battle.WillAdvanceNativeGraphicsPresentation(TimeSpan.FromMilliseconds(40)));
            battle.AdvanceNativeGraphicsPresentation(TimeSpan.FromSeconds(1));
            Assert.Equal(logicBefore + 15, battle.Frame);
            Assert.Equal(dataBefore + 30, presentation.Graphics.Callback);
            Assert.Equal(uiBefore + 60, presentation.Graphics.UiServices!.Counter);
            Assert.Equal(examBefore + 60, battle.NativeExamTimer!.ClockCalls);
            uint publications = presentation.Graphics.UiServices.WindowPublicationCount - publicationsBefore;
            Assert.InRange(publications, 29u, 30u);
            Assert.Equal((byte)15, unchecked((byte)(presentation.Graphics.UiServices.WindowFrame!.Value - phaseBefore)));
            Assert.True(casterActor.NativeAtb!.Current > 0);
            int stagePhase = presentation.Stage.Specialized!.Counter19;
            Assert.Equal((short)((stagePhase & 2) == 0 ? 107 : 108), presentation.Camera.Projection?.OffsetY);
            fixture.TickHosted();
            BattleSnapshot clocked = battle.CaptureForContinuation();
            BattleDefinition bound = GameWorld.BindBattleEntryClock(battle.ReadDefinition(), clocked, battle.NativeExamTimer);
            Assert.Equal(clocked.Definition.NativeExamTimerAtEntry!.ClockCalls, bound.NativeExamTimerAtEntry!.ClockCalls);

            PreparedBattle.Ready(battle, caster);
            BattleActionDefinition fire = SelectInstalledMagic(battle, caster, "Fire");
            int firstEvent = battle.Events.Count;
            for (int callback = 0; callback < 720; callback++)
            {
                if (presentation.Graphics.OriginalEffect is { Binding.Entry: 0x6298A0, ReturnedDescriptor: > 0 } && (presentation.Graphics.Callback & 1) != 0)
                {
                    break;
                }
                battle.Tick();
            }
            Assert.Equal(0x6298A0u, presentation.Graphics.OriginalEffect?.Binding.Entry);
            Assert.Equal(1, presentation.Graphics.Callback & 1);
            BattleSession fork = battle.ForkForContinuation();
            long onData = battle.Frame;
            battle.Tick();
            fork.Tick();
            Assert.Equal(onData, battle.Frame);
            Assert.Equal(onData, fork.Frame);
            for (int callback = 0; callback < 720 && (presentation.HasActiveAction || fork.Presentation!.HasActiveAction); callback++)
            {
                battle.Tick();
                fork.Tick();
            }
            Assert.False(presentation.HasActiveAction);
            Assert.False(fork.Presentation!.HasActiveAction);
            BattleSnapshot live = battle.CaptureForContinuation();
            BattleSnapshot restored = fork.CaptureForContinuation();
            Assert.Equal(live.Random!.Indexes, restored.Random!.Indexes);
            Assert.Equal(live.NativeCrtRandom, restored.NativeCrtRandom);
            Assert.Equal(live.NativeExamTimer!.ClockCalls, restored.NativeExamTimer!.ClockCalls);
            Assert.Equal(live.NativeExamTimer.Alternatives, restored.NativeExamTimer.Alternatives);
            Assert.Equal(live.NativeHostCallbacks, restored.NativeHostCallbacks);
            Assert.Equal(presentation.Stage.Specialized.Counter19, fork.Presentation.Stage.Specialized!.Counter19);
            Assert.Equal(Assert.Single(live.MagicVitals!.MagicSystem.CommittedActionIds), Assert.Single(restored.MagicVitals!.MagicSystem.CommittedActionIds));
            Assert.Single(battle.Events.Skip(firstEvent), item => item.Kind == "EffectContact" && item.ActorId == caster);
            Assert.Equal(1, Stock(casterActor, fire.Id));
            Assert.Equal(1, Stock(fork.Combatants.Single(actor => actor.Id == caster), fire.Id));
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HeldInstalledFireRedrawsMovingParticlesAcrossAFork(bool ember)
    {
        using PreparedBattle fixture = new();
        const string caster = "party-0";
        BattleSession battle = fixture.CreateReady(caster);
        BattleActionDefinition fire = SelectInstalledMagic(battle, caster, "Fire");
        BattlePresentationProcess presentation = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        NativeBattleHeldEffectPackets? observed = null;
        for (int callback = 0; callback < 480; callback++)
        {
            if (presentation.Graphics.OriginalEffect is { Binding.Entry: 0x6298A0, ReturnedDescriptor: > 0 })
            {
                presentation.CaptureNextReturnedEffectPackets(packets => observed = packets);
            }
            battle.Tick();
            if (observed is not null && presentation.Graphics.OriginalEffect is { ReturnedDescriptor: > 0 } &&
                observed.FireMotions.Any(motion => IsVisibleMovingParticle(observed, motion)))
            {
                break;
            }
        }
        NativeBattleHeldEffectPackets captured = Assert.IsType<NativeBattleHeldEffectPackets>(observed);
        NativeBattleOriginalEffectState effect = Assert.IsType<NativeBattleOriginalEffectState>(presentation.Graphics.OriginalEffect);
        NativeBattleFireHeldMotion moving = captured.FireMotions.First(motion => IsVisibleMovingParticle(captured, motion));
        NativeBattleModuleDraw source = captured.Draws[moving.Draw];
        NativeBattleModuleAnchor anchor = Assert.IsType<NativeBattleModuleAnchor>(source.Anchor);
        Assert.Equal(captured.Draws, NativeBattleFireEffect.RedrawHalfFrame(captured.Draws, captured.FireMotions, 0x201));
        Assert.Throws<InvalidDataException>(() => presentation.RedrawNextReturnedEffectHalfFrame(captured with { SourceCallback = captured.SourceCallback - 1 }));
        presentation.RedrawNextReturnedEffectHalfFrame(captured);
        BattleSession fork = battle.ForkForContinuation();
        BattlePresentationProcess forkPresentation = Assert.IsType<BattlePresentationProcess>(fork.Presentation);
        BattleSnapshot before = battle.CaptureForContinuation();

        battle.Tick();
        fork.Tick();

        Assert.Same(effect, presentation.Graphics.OriginalEffect);
        Assert.NotNull(source.PilotIdentity);
        (NativeBattleModuleDraw midpoint, int currentIndex) = Assert.Single(presentation.Graphics.ModuleDraws.Select((draw, index) => (draw, index)), pair => pair.draw.PilotIdentity == source.PilotIdentity);
        Assert.Equal(anchor.X + moving.DeltaX / 2, midpoint.Anchor!.X);
        Assert.Equal(anchor.Y + moving.DeltaY / 2, midpoint.Anchor.Y);
        Assert.Equal(anchor.Z + moving.DeltaZ / 2, midpoint.Anchor.Z);
        Assert.Equal(source.Scale + moving.DeltaScale / 2, midpoint.Scale);
        Assert.Equal(-(midpoint.Scale >> 3), midpoint.DepthOffset);
        Assert.NotEqual(anchor.Y, midpoint.Anchor.Y);
        Assert.Equal(midpoint.Anchor, forkPresentation.Graphics.ModuleDraws[currentIndex].Anchor);
        NativeBattleHeldEffectView view = Assert.IsType<NativeBattleHeldEffectView>(captured.RedrawView);
        NativeBattleModulePacketBatch batch = NativeBattleModulePackets.EmitSprite571DC0(midpoint, view.Projection, view.Roll, 17, 2);
        string[] packets = Submitted(presentation, currentIndex);
        Assert.NotEmpty(packets);
        Assert.Equal(batch.Primitives.Select(item => string.Join(" ", item.Primitive.Words.Skip(1))).Order(), packets.Order());
        Assert.Equal(packets, Submitted(forkPresentation, currentIndex));
        BattleSnapshot after = battle.CaptureForContinuation();
        Assert.Equal(before.NativeCrtRandom, after.NativeCrtRandom);
        Assert.Equal(before.Random!.Indexes, after.Random!.Indexes);
        Assert.Equal(Assert.Single(before.MagicVitals!.MagicSystem.CommittedActionIds), Assert.Single(after.MagicVitals!.MagicSystem.CommittedActionIds));
        Assert.Equal(1, Stock(battle.Combatants.Single(actor => actor.Id == caster), fire.Id));
        Assert.Throws<InvalidDataException>(() => presentation.RedrawNextReturnedEffectHalfFrame(captured));

        bool IsVisibleMovingParticle(NativeBattleHeldEffectPackets packets, NativeBattleFireHeldMotion motion) =>
            (packets.Draws[motion.Draw].Resource?.Address == 0xDEDF84) == ember &&
            motion.DeltaY < -2 && motion.DeltaY % 2 != 0 && packets.Submitted.Any(packet => packet.ModuleDraw == motion.Draw);

        static string[] Submitted(BattlePresentationProcess process, int draw) => process.Graphics.PrimitiveFrame!.LastCommands
            .Where(item => item.Command.ModuleDraw == draw && item.Command.Packet.Bank != NativeBattleHeldEffectPackets.SubmittedBank)
            .DistinctBy(item => (item.Command.Packet, item.Command.WordOffset))
            .Select(item => string.Join(" ", item.Command.Words)).ToArray();
    }

    [Fact]
    public void TerminalInstalledFireKeepsItsReturnedDescriptorUntilTheNextLogicFrame()
    {
        using PreparedBattle fixture = new();
        const string caster = "party-0";
        BattleSession battle = fixture.CreateReady(caster);
        BattleActionDefinition fire = SelectInstalledMagic(battle, caster, "Fire");
        BattlePresentationProcess presentation = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        NativeBattleHeldEffectPackets? observed = null;
        for (int callback = 0; callback < 720; callback++)
        {
            if (presentation.Graphics.OriginalEffect is { Binding.Effect: 2, ReturnedDescriptor: > 0 })
            {
                presentation.CaptureNextReturnedEffectPackets(packets => observed = packets, deferRetirement: true);
            }
            battle.Tick();
            if (observed is { RetirementDeferred: true })
            {
                break;
            }
        }
        NativeBattleHeldEffectPackets terminal = Assert.IsType<NativeBattleHeldEffectPackets>(observed);
        Assert.True(terminal.RetirementDeferred);
        Assert.Equal(terminal.Source.Descriptor, presentation.Graphics.OriginalEffect?.ReturnedDescriptor);
        string receipt = Assert.Single(battle.CaptureForContinuation().MagicVitals!.MagicSystem.CommittedActionIds);
        Assert.Throws<InvalidDataException>(() => presentation.ReplayNextReturnedEffectPackets(terminal with { RetirementDeferred = false }));
        presentation.ReplayNextReturnedEffectPackets(terminal);
        BattleSession fork = battle.ForkForContinuation();
        BattlePresentationProcess forkPresentation = Assert.IsType<BattlePresentationProcess>(fork.Presentation);

        battle.Tick();
        fork.Tick();
        Assert.Equal(terminal.Source.Descriptor, presentation.Graphics.OriginalEffect?.ReturnedDescriptor);
        Assert.Equal(terminal.Source.Descriptor, forkPresentation.Graphics.OriginalEffect?.ReturnedDescriptor);

        battle.Tick();
        fork.Tick();
        Assert.NotEqual(terminal.Source.Descriptor, presentation.Graphics.OriginalEffect?.ReturnedDescriptor);
        Assert.NotEqual(terminal.Source.Descriptor, forkPresentation.Graphics.OriginalEffect?.ReturnedDescriptor);
        Assert.Null(battle.CaptureForContinuation().PresentationContinuation!.PendingReturnedEffectRetirement);
        Assert.Null(fork.CaptureForContinuation().PresentationContinuation!.PendingReturnedEffectRetirement);
        Assert.Equal(receipt, Assert.Single(battle.CaptureForContinuation().MagicVitals!.MagicSystem.CommittedActionIds));
        Assert.Equal(receipt, Assert.Single(fork.CaptureForContinuation().MagicVitals!.MagicSystem.CommittedActionIds));
        Assert.Equal(1, Stock(battle.Combatants.Single(actor => actor.Id == caster), fire.Id));
        Assert.Equal(1, Stock(fork.Combatants.Single(actor => actor.Id == caster), fire.Id));
    }

    [Fact]
    public void HeldInstalledCastingRedrawsTheFourRegisteredChildrenAcrossAFork()
    {
        using PreparedBattle fixture = new();
        const string caster = "party-0";
        BattleSession battle = fixture.CreateReady(caster);
        SelectInstalledMagic(battle, caster, "Blizzard");
        BattlePresentationProcess presentation = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        NativeBattleHeldModulePackets? observed = null;
        for (int callback = 0; callback < 480; callback++)
        {
            presentation.CaptureNextModuleEffectPackets(packets => observed = packets);
            battle.Tick();
            if (observed is { Casting: { Frozen: false } casting } && MovingChildren(observed, casting).Count() == 4)
            {
                break;
            }
        }
        NativeBattleHeldModulePackets held = Assert.IsType<NativeBattleHeldModulePackets>(observed);
        NativeBattleHeldCastingFrame source = Assert.IsType<NativeBattleHeldCastingFrame>(held.Casting);
        int[] moving = MovingChildren(held, source).ToArray();
        Assert.Equal(4, moving.Length);
        Assert.True(held.Draws.SequenceEqual(NativeBattleModuleState.RedrawCastingHalfFrame(held.Draws, source with { Frozen = true })));
        Assert.Throws<InvalidDataException>(() => presentation.RedrawNextModuleEffectHalfFrame(held with { SourceCallback = held.SourceCallback - 1 }));
        Assert.Throws<NotSupportedException>(() => presentation.RedrawNextModuleEffectHalfFrame(held with { Casting = null }));
        presentation.RedrawNextModuleEffectHalfFrame(held);
        BattleSession fork = battle.ForkForContinuation();
        BattlePresentationProcess forkPresentation = Assert.IsType<BattlePresentationProcess>(fork.Presentation);
        BattleSnapshot before = battle.CaptureForContinuation();
        NativeBattleModuleState modules = presentation.Graphics.ModuleEffects;

        battle.Tick();
        fork.Tick();

        Assert.Same(modules, presentation.Graphics.ModuleEffects);
        foreach (int i in moving)
        {
            NativeBattleModuleDraw initial = held.Draws[i];
            NativeBattleModuleDraw redraw = presentation.Graphics.ModuleDraws[i];
            Assert.Equal(initial.PilotIdentity, redraw.PilotIdentity);
            Assert.Equal(initial.Phase, redraw.Phase);
            Assert.Equal(initial.MeshFlags, redraw.MeshFlags);
            Assert.NotEqual(initial, redraw);
            NativeBattleHeldCastingTask task = Assert.IsType<NativeBattleHeldCastingTask>(source.Tasks[i]);
            switch (task.Kind)
            {
                case NativeBattleModuleKind.CastingRing5753A0:
                {
                    NativeBattleVector oldScale = Assert.IsType<NativeBattleVector>(initial.MeshScale);
                    NativeBattleVector newScale = Assert.IsType<NativeBattleVector>(redraw.MeshScale);
                    Assert.Equal(oldScale.Y + Word(task, 22) / 2, newScale.Y);
                    Assert.Equal(oldScale.X, newScale.X);
                    break;
                }
                case NativeBattleModuleKind.CastingGround575250:
                {
                    NativeBattleVector oldScale = Assert.IsType<NativeBattleVector>(initial.MeshScale);
                    NativeBattleVector newScale = Assert.IsType<NativeBattleVector>(redraw.MeshScale);
                    Assert.Equal(oldScale.X + Word(task, 18) / 2, newScale.X);
                    Assert.Equal(newScale.X, newScale.Z);
                    Assert.Equal(initial.MeshFade + 146, redraw.MeshFade);
                    break;
                }
                case NativeBattleModuleKind.CastingParticle574F50:
                    Assert.Equal(initial.Anchor!.Y + Word(task, 10) / 2, redraw.Anchor!.Y);
                    Assert.Equal(initial.Scale, redraw.Scale);
                    break;
                case NativeBattleModuleKind.CastingTrail5751A0:
                    Assert.Equal(initial.Anchor!.Y + Word(task, 10) / 2, redraw.Anchor!.Y);
                    Assert.Equal(initial.Scale - 32, redraw.Scale);
                    break;
            }
            Assert.Equal(redraw, forkPresentation.Graphics.ModuleDraws[i]);
            string[] packets = Submitted(presentation, i);
            if (task.Kind != NativeBattleModuleKind.CastingGround575250 || held.Submitted.Any(packet => packet.ModuleDraw == i))
            {
                Assert.NotEmpty(packets);
            }
            Assert.Equal(packets, Submitted(forkPresentation, i));
        }
        Assert.Equal(before.NativeCrtRandom, battle.CaptureForContinuation().NativeCrtRandom);
        Assert.Equal(before.NativeCrtRandom, fork.CaptureForContinuation().NativeCrtRandom);
        Assert.Throws<InvalidDataException>(() => presentation.RedrawNextModuleEffectHalfFrame(held));

        static short Word(NativeBattleHeldCastingTask task, int offset) => System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(task.Payload.AsSpan().Slice(offset));

        static IEnumerable<int> MovingChildren(NativeBattleHeldModulePackets packets, NativeBattleHeldCastingFrame casting)
        {
            System.Collections.Immutable.ImmutableArray<NativeBattleModuleDraw> redraw = NativeBattleModuleState.RedrawCastingHalfFrame(packets.Draws, casting);
            return Enumerable.Range(0, redraw.Length)
                .Where(i => casting.Tasks[i] is { } task && redraw[i] != packets.Draws[i] &&
                    (task.Kind == NativeBattleModuleKind.CastingGround575250 || packets.Submitted.Any(packet => packet.ModuleDraw == i)))
                .DistinctBy(i => casting.Tasks[i]!.Kind);
        }

        static string[] Submitted(BattlePresentationProcess process, int draw) => process.Graphics.PrimitiveFrame!.LastCommands
            .Where(item => item.Command.ModuleDraw == draw && item.Command.Packet.Bank != NativeBattleHeldModulePackets.SubmittedBank)
            .Select(item => string.Join(" ", item.Command.Words)).ToArray();
    }

    [Fact]
    public void HeldInstalledModuleDrawsKeepTheirDeferredSourceIndicesAcrossAFork()
    {
        using PreparedBattle fixture = new();
        const string caster = "party-0";
        BattleSession battle = fixture.CreateReady(caster);
        SelectInstalledMagic(battle, caster, "Blizzard");
        BattlePresentationProcess presentation = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        NativeBattleHeldModulePackets? retained = null;
        for (int callback = 0; callback < 480; callback++)
        {
            presentation.CaptureNextModuleEffectPackets(packets => retained = packets);
            battle.Tick();
            if (retained is { Submitted.IsEmpty: false })
            {
                break;
            }
        }
        NativeBattleHeldModulePackets held = Assert.IsType<NativeBattleHeldModulePackets>(retained);
        Assert.NotEmpty(held.Submitted);
        Assert.Contains(held.Submitted, packet => packet.ModuleDraw.HasValue);
        Assert.Equal(held.SourceCallback + 1, presentation.Graphics.Callback);
        presentation.ReplayNextModuleEffectPackets(held);
        BattleSession fork = battle.ForkForContinuation();
        BattlePresentationProcess forkPresentation = Assert.IsType<BattlePresentationProcess>(fork.Presentation);

        battle.Tick();
        fork.Tick();

        Assert.Equal(held.SourceCallback + 2, presentation.Graphics.Callback);
        Assert.Equal(held.SourceCallback + 2, forkPresentation.Graphics.Callback);
        Assert.Equal(held.Draws.Select(draw => (draw.Kind, draw.Phase)), presentation.Graphics.ModuleDraws.Take(held.Draws.Length).Select(draw => (draw.Kind, draw.Phase)));
        Assert.All(held.Submitted, packet => Assert.InRange(packet.ModuleDraw ?? -1, 0, held.Draws.Length - 1));
        var commands = presentation.Graphics.PrimitiveFrame!.LastCommands;
        Assert.Contains(commands, command => command.Command.Packet.Bank != NativeBattleHeldModulePackets.SubmittedBank);
        string[] liveHeld = HeldCommands(presentation);
        Assert.NotEmpty(liveHeld);
        Assert.Equal(liveHeld, HeldCommands(forkPresentation));
        Assert.Throws<InvalidDataException>(() => presentation.ReplayNextModuleEffectPackets(held));

        static string[] HeldCommands(BattlePresentationProcess process) => process.Graphics.PrimitiveFrame!.LastCommands
            .Where(item => item.Command.Packet.Bank == NativeBattleHeldModulePackets.SubmittedBank)
            .Select(item => $"{item.Command.ModuleDraw}:{string.Join(" ", item.Command.Words.Select(word => word.ToString("X8")))}")
            .ToArray();
    }

    [Theory]
    [InlineData("Blizzard", false)]
    [InlineData("Fire", true)]
    public void HeldInstalledReturnedEffectPacketsRejoinTheCurrentBattleFrameAcrossAFork(string spellName, bool deferred)
    {
        using PreparedBattle fixture = new();
        const string caster = "party-0";
        BattleSession battle = fixture.CreateReady(caster);
        BattleActionDefinition spell = SelectInstalledMagic(battle, caster, spellName);
        BattlePresentationProcess presentation = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        NativeBattleHeldEffectPackets? captured = null;
        for (int callback = 0; callback < 480; callback++)
        {
            if (presentation.Graphics.OriginalEffect is { ReturnedDescriptor: > 0 } source && (deferred ? source.Binding.Entry == 0x6298A0 : source.Binding.Effect == 144))
            {
                presentation.CaptureNextReturnedEffectPackets(packets => captured = packets);
            }
            battle.Tick();
            if (captured is not null && !(deferred ? captured.Submitted : captured.Packets).IsEmpty && presentation.Graphics.OriginalEffect?.ReturnedDescriptor == captured.Source.Descriptor)
            {
                break;
            }
        }
        NativeBattleHeldEffectPackets held = Assert.IsType<NativeBattleHeldEffectPackets>(captured);
        Assert.NotEmpty(deferred ? held.Submitted : held.Packets);
        string replayBank = deferred ? NativeBattleHeldEffectPackets.SubmittedBank : NativeBattleHeldEffectPackets.BankName;
        if (deferred)
        {
            Assert.All(held.Submitted, packet => Assert.InRange(packet.ModuleDraw ?? -1, 0, held.Draws.Length - 1));
        }
        BattleSnapshot checkpoint = battle.CaptureForContinuation();
        BattleSession.BattleLogicalContinuation continuation = Assert.IsType<BattleSession.BattleLogicalContinuation>(checkpoint.LogicalContinuation);
        BattleSession.ExpandedHostedEvent casting = Assert.IsType<BattleSession.ExpandedHostedEvent>(continuation.Event);
        string receipt = Assert.IsType<string>(casting.Command.MagicReservationId);
        Assert.Same(casting.ActivePresentation, checkpoint.ActiveAction);
        BattleSession.ExpandedHostedInvocation nativeCast = Assert.Single(continuation.Operations.Operations.OfType<BattleSession.ExpandedHostedInvocation>());
        Assert.Equal(receipt, nativeCast.Command.MagicReservationId);
        Assert.Equal(2, nativeCast.Header.Command);
        Assert.Equal(spell.Id, nativeCast.Header.Action);
        Assert.Equal(receipt, Assert.Single(checkpoint.MagicVitals!.MagicSystem.CommittedActionIds));
        Assert.Equal(1, Stock(battle.Combatants.Single(actor => actor.Id == caster), spell.Id));
        const string differentReceipt = "another-committed-cast";
        BattleSnapshot mismatched = checkpoint with
        {
            LogicalContinuation = continuation with { Event = casting with { Command = casting.Command with { MagicReservationId = differentReceipt } } },
            MagicVitals = checkpoint.MagicVitals with { MagicSystem = checkpoint.MagicVitals.MagicSystem with { CommittedActionIds = [receipt, differentReceipt] } }
        };
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(mismatched));
        presentation.ReplayNextReturnedEffectPackets(held);
        BattleSession fork = battle.ForkForContinuation();
        BattlePresentationProcess forkPresentation = Assert.IsType<BattlePresentationProcess>(fork.Presentation);
        NativeBattleOriginalEffectState before = Assert.IsType<NativeBattleOriginalEffectState>(presentation.Graphics.OriginalEffect);
        long graphicsCallback = presentation.Graphics.Callback;

        battle.Tick();
        fork.Tick();

        Assert.Equal(graphicsCallback + 1, presentation.Graphics.Callback);
        Assert.Equal(graphicsCallback + 1, forkPresentation.Graphics.Callback);
        Assert.Same(before, presentation.Graphics.OriginalEffect);
        var commands = presentation.Graphics.PrimitiveFrame!.LastCommands;
        Assert.Contains(commands, command => command.Command.Packet.Bank != replayBank);
        string[] liveHeld = HeldCommands(presentation);
        Assert.NotEmpty(liveHeld);
        Assert.Equal(liveHeld, HeldCommands(forkPresentation));

        battle.Tick();
        fork.Tick();
        Assert.DoesNotContain(presentation.Graphics.PrimitiveFrame!.LastCommands, command => command.Command.Packet.Bank == replayBank);
        Assert.Equal(presentation.Graphics.OriginalEffect?.ReturnedDescriptor, forkPresentation.Graphics.OriginalEffect?.ReturnedDescriptor);
        for (int callback = 0; callback < 1024 && (presentation.HasActiveAction || forkPresentation.HasActiveAction); callback++)
        {
            battle.Tick();
            fork.Tick();
        }
        Assert.False(presentation.HasActiveAction);
        Assert.False(forkPresentation.HasActiveAction);
        BattleSnapshot liveResult = battle.CaptureForContinuation();
        BattleSnapshot forkResult = fork.CaptureForContinuation();
        Assert.Equal(liveResult.Random!.Indexes, forkResult.Random!.Indexes);
        Assert.Equal(liveResult.Random.Lane, forkResult.Random.Lane);
        Assert.Equal(liveResult.NativeCrtRandom, forkResult.NativeCrtRandom);
        Assert.Equal(receipt, Assert.Single(liveResult.MagicVitals!.MagicSystem.CommittedActionIds));
        Assert.Equal(receipt, Assert.Single(forkResult.MagicVitals!.MagicSystem.CommittedActionIds));
        Assert.Equal(1, Stock(battle.Combatants.Single(actor => actor.Id == caster), spell.Id));
        Assert.Equal(1, Stock(fork.Combatants.Single(actor => actor.Id == caster), spell.Id));

        string[] HeldCommands(BattlePresentationProcess process) => process.Graphics.PrimitiveFrame!.LastCommands
            .Where(item => item.Command.Packet.Bank == replayBank)
            .Select(item => $"{item.Command.ModuleDraw}:{string.Join(" ", item.Command.Words.Select(word => word.ToString("X8")))}")
            .ToArray();
    }

    private static BattleActionDefinition SelectInstalledMagic(BattleSession battle, string caster, string name)
    {
        BattleActionDefinition spell = Assert.Single(Enumerable.Range(1, 25)
            .Select(id => battle.GetActionDefinition(BattleAbility.Magic, id))
            .OfType<BattleActionDefinition>(), action => action.Name == name);
        BattleHudController hud = Hud(battle, caster, BattleAbility.Magic);
        while (hud.MagicNextSectionAvailable && !hud.ActionChoices.Any(choice => choice.Id == spell.Id))
        {
            hud.Navigate(MenuInput.PageRight);
        }
        Pick(hud, spell.Id);
        ConfirmTarget(hud, null);
        return spell;
    }

    [Fact]
    public void StockMagicOneThroughFiftyCompletesThroughTheInstalledHud()
    {
        using PreparedBattle fixture = new();
        List<string> failures = [];
        for (int id = 1; id <= 50; id++)
        {
            int row = id <= 25 ? 0 : 1;
            Check($"Magic {id:D2}", failures, () =>
            {
                string actorId = $"party-{row}";
                BattleSession battle = fixture.CreateReady(actorId);
                BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == actorId);
                BattleActionDefinition action = Assert.IsType<BattleActionDefinition>(battle.GetActionDefinition(BattleAbility.Magic, id));
                Assert.True(action.Available);
                Assert.True(battle.SupportsExpandedAction(action));
                Assert.Equal(2, Stock(caster, id));
                BattleHudController hud = Hud(battle, actorId, BattleAbility.Magic);
                while (hud.MagicNextSectionAvailable && !hud.ActionChoices.Any(choice => choice.Id == id))
                {
                    hud.Navigate(MenuInput.PageRight);
                }
                Pick(hud, id);
                Resolve(battle, caster, hud, action.Name);
                Assert.Equal(1, Stock(caster, id));
            });
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void AllJunctionableGuardianForcesCompleteThroughTheInstalledHud()
    {
        using PreparedBattle fixture = new();
        List<string> failures = [];
        for (int id = 0; id < 16; id++)
        {
            Check($"Guardian Force {id:D2}", failures, () =>
            {
                BattleSession battle = fixture.CreateReady("party-0");
                BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "party-0");
                BattleActionDefinition action = Assert.IsType<BattleActionDefinition>(battle.GetActionDefinition(BattleAbility.GuardianForce, id));
                Assert.True(battle.CanSelectExpandedGuardianForce(caster.Id, id));
                BattleHudController hud = Hud(battle, caster.Id, BattleAbility.GuardianForce);
                Pick(hud, id);
                Assert.NotEmpty(Resolve(battle, caster, hud, action.Name));
                Assert.Contains(battle.Events, item => item.Kind == "GuardianForceReady" && item.ActorId == caster.Id);
                Assert.Empty(battle.GuardianForceCasts);
            });
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void DoomtrainContinuationReachesSubsequentEnemyAndPlayerActionsAndVictory()
    {
        using PreparedBattle fixture = new(formation: 147, holdEnemyCommands: false);
        BattleSession battle = fixture.CreateReady("party-0");
        bool remastered = battle.ReadDefinition().NativeRetainedMemory?.ColdExecutableSha256 == NativeFieldRuntimeProfile.RemasteredEnImageHash;
        Assert.Equal(remastered, battle.Presentation!.Memory.PrimitiveProcess!.UsesRemasteredCommonLayout);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "party-0");
        BattleHudController hud = Hud(battle, caster.Id, BattleAbility.GuardianForce);
        Pick(hud, 11);
        ConfirmTarget(hud);
        for (int callback = 0; callback < 1600 && caster.IsBusy; callback++)
        {
            battle.Tick();
            if (battle.Presentation.Memory.PrimitiveProcess!.CommonPacketMemory?.RemasteredBank070Extension is not null)
            {
                break;
            }
        }

        Assert.Equal(remastered, battle.Presentation.Memory.PrimitiveProcess!.CommonPacketMemory?.RemasteredBank070Extension is not null);
        battle = battle.ForkForContinuation();
        caster = battle.Combatants.Single(actor => actor.Id == "party-0");
        for (int callback = 0; callback < 1600 && caster.IsBusy; callback++)
        {
            battle.Tick();
        }
        Assert.False(caster.IsBusy);
        Assert.Contains(battle.Events, item => item is { Kind: "ActionComplete", ActorId: "party-0" });
        Assert.Equal(BattleOutcome.Active, battle.Outcome);

        foreach (BattleCombatant enemy in battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive && actor.IsAlive))
        {
            enemy.Atb = BattleSession.AtbMaximum;
        }
        int first = battle.Events.Count;
        for (int callback = 0; callback < 1600 && !EnemyCompleted(); callback++)
        {
            battle.Tick();
        }
        Assert.True(EnemyCompleted());

        int attacks = 0;
        while (attacks < 40 && battle.Combatants.Any(actor => !actor.IsPlayer && actor.IsActive && actor.IsAlive && !actor.Untargetable))
        {
            PreparedBattle.Ready(battle, caster.Id);
            Resolve(battle, caster, Hud(battle, caster.Id, BattleAbility.Attack), "Attack after Doomtrain");
            attacks++;
        }
        Assert.InRange(attacks, 1, 40);
        for (int callback = 0; callback < 1600 && !battle.CanReturnToField; callback++)
        {
            battle.Tick();
        }
        Assert.Equal(BattleOutcome.Victory, battle.Outcome);
        Assert.True(battle.CanReturnToField);

        bool EnemyCompleted() => battle.Events.Skip(first).Any(item => item.Kind == "ActionComplete" && item.ActorId is { } actorId && battle.Combatants.Any(actor => actor.Id == actorId && !actor.IsPlayer));
    }

    [Fact]
    public void EachInstalledPartyModelCompletesItsOrdinaryAttackThroughTheHud()
    {
        using PreparedBattle fixture = new(includeAllPartyModels: true);
        Assert.Equal(Enumerable.Range(0, 11), fixture.Battle.Combatants.Where(actor => actor.IsPlayer).Select(actor => actor.ModelId));
        List<string> failures = [];
        for (int row = 0; row < 11; row++)
        {
            string actorId = $"party-{row}";
            Check(actorId, failures, () =>
            {
                BattleSession battle = fixture.CreateReady(actorId);
                BattleCombatant actor = battle.Combatants.Single(entry => entry.Id == actorId);
                Attack(battle, actor, "Attack");
            });
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void EveryInstalledWeaponCompletesItsOwnersOrdinaryAttack()
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        BattleWeaponDefinition[][] owners = assets.WeaponDefinitions.GroupBy(weapon => weapon.CharacterId).Select(group => group.ToArray()).ToArray();
        Assert.Equal(33, owners.Sum(weapons => weapons.Length));
        List<string> failures = [];
        for (int variant = 0; variant < owners.Max(weapons => weapons.Length); variant++)
        {
            BattleWeaponDefinition[] selected = owners.Where(weapons => variant < weapons.Length).Select(weapons => weapons[variant]).ToArray();
            using PreparedBattle fixture = new(includeAllPartyModels: true, weapons: selected);
            foreach (BattleWeaponDefinition weapon in selected)
            {
                Check($"Weapon {weapon.Id:D2}", failures, () =>
                {
                    bool gunblade = assets.ReadWeaponProfile(weapon.Id).Supports(BattleWeaponCapabilities.Gunblade);
                    string actorId = $"party-{weapon.CharacterId}";
                    BattleSession battle = fixture.CreateReady(actorId);
                    BattleCombatant actor = Assert.Single(battle.Combatants, entry => entry.Id == actorId);
                    Assert.Equal(weapon.CharacterId, actor.ModelId);
                    Assert.Equal(weapon.Id, actor.WeaponId);
                    Attack(battle, actor, $"Attack weapon {weapon.Id:D2} {weapon.Name}", gunblade);
                });
            }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private void Attack(BattleSession battle, BattleCombatant actor, string label, bool triggerGunblade = false)
    {
        Assert.NotNull(battle.GetCombatantDefinition(actor.Id).NativeAttack);
        if (triggerGunblade)
        {
            battle.SetGunbladeMode(BattleGunbladeMode.Manual);
        }
        Resolve(battle, actor, Hud(battle, actor.Id, BattleAbility.Attack), label, triggerGunblade: triggerGunblade);
        Assert.Single(battle.Events, entry => entry is { Kind: "EffectContact", Ability: BattleAbility.Attack, TargetId: not null } && entry.ActorId == actor.Id);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 100)]
    public void DrawStockAndDrawCastUseTheInstalledDonorAndHud(bool cast, int fireStock)
    {
        using PreparedBattle fixture = new(fireStock: fireStock);
        BattleSession battle = fixture.CreateReady("party-0");
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "party-0");
        BattleHudController hud = Hud(battle, caster.Id, BattleAbility.Draw);
        Assert.True(hud.ShowingDrawList);
        hud.ChangeDrawPage(cast);
        Assert.Equal(cast, hud.DrawCast);
        const int fire = 1;
        int before = Stock(caster, fire);
        Assert.Equal(fireStock, before);
        if (fireStock == 100)
        {
            Assert.DoesNotContain(hud.ActionChoices, action => action.Id == fire);
            hud.ChangeDrawPage(true);
            Assert.Contains(hud.ActionChoices, action => action.Id == fire);
            Assert.False(caster.IsBusy);
            return;
        }
        Pick(hud, fire);
        const string ally = "party-1";
        const string knockedOut = "party-2";
        if (cast)
        {
            Assert.True(hud.SelectingDrawCastRecipient);
            Assert.Contains(hud.SelectableTargets, target => target.Id == ally);
            Assert.DoesNotContain(hud.SelectableTargets, target => target.Id == knockedOut);
            BattleCombatant source = battle.Combatants.First(actor => !actor.IsPlayer && BattleSession.IsAvailableDrawSource(actor) && actor.NativeDrawSlots.Any(slot => slot.Id == fire));
            BattleInput invalid = new(BattleInputKind.Action, ActorId: caster.Id, TargetId: source.Id, Ability: BattleAbility.Draw, ActionId: fire, DrawCast: true) { DrawCastTargetId = knockedOut };
            Assert.Throws<InvalidOperationException>(() => GameWorld.ExecuteBattleCommand(battle, invalid));
            Assert.False(caster.IsBusy);
            Assert.Equal(before, Stock(caster, fire));
            hud.SelectTarget(ally, false);
        }
        Assert.Equal([cast ? (ushort)2 : (ushort)15], Resolve(battle, caster, hud, cast ? "Draw Cast Fire" : "Draw Stock Fire", cast ? ally : null));
        BattleEvent draw = Assert.Single(battle.Events, entry => entry.Kind == "Draw" && entry.ActorId == caster.Id);
        BattleCombatant donor = Assert.IsType<BattleCombatant>(battle.Combatants.SingleOrDefault(actor => actor.Id == draw.TargetId));
        Assert.Contains(donor.NativeDrawSlots, slot => slot.Id == fire);
        Assert.Equal(cast ? before : before + draw.Amount, Stock(caster, fire));
        if (cast)
        {
            Assert.Single(battle.Events, entry => entry is { Kind: "EffectContact", TargetId: ally } && entry.ActorId == caster.Id);
        }
        else
        {
            Assert.True(draw.Amount > 0);
        }
    }

    [Fact]
    public void DrawExtractsTheInstalledCarbuncleOnceAndOnlyFromStock()
    {
        const int carbuncle = 6;
        const int selection = 64 + carbuncle;
        using PreparedBattle fixture = new(formation: 147, unacquiredGuardian: carbuncle);
        BattleSession battle = fixture.CreateReady("party-0");
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "party-0");
        BattleCombatant[] donors = battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive && actor.NativeDrawSlots.Any(slot => slot.Id == selection)).ToArray();
        Assert.NotEmpty(donors);
        Assert.False(battle.GuardianForces.Single(guardian => guardian.Id == carbuncle).Acquired);
        BattleHudController hud = Hud(battle, caster.Id, BattleAbility.Draw);
        hud.ChangeDrawPage(true);
        Assert.DoesNotContain(hud.ActionChoices, action => action.Id == selection);
        hud.ChangeDrawPage(false);
        Assert.True(hud.IsDrawGuardianForce(Assert.Single(hud.ActionChoices, action => action.Id == selection)));
        Pick(hud, selection);
        Assert.Equal([15], Resolve(battle, caster, hud, "Draw Stock Carbuncle"));
        Assert.True(battle.GuardianForces.Single(guardian => guardian.Id == carbuncle).Acquired);
        Assert.All(donors, donor => Assert.DoesNotContain(donor.NativeDrawSlots, slot => slot.Id == selection));
        PreparedBattle.Ready(battle, caster.Id);
        Assert.DoesNotContain(Hud(battle, caster.Id, BattleAbility.Draw).ActionChoices, action => action.Id == selection);
        BattleInput repeat = new(BattleInputKind.Action, ActorId: caster.Id, TargetId: donors[0].Id, Ability: BattleAbility.Draw, ActionId: selection);
        Assert.Throws<InvalidOperationException>(() => GameWorld.ExecuteBattleCommand(battle, repeat));
        Assert.False(caster.IsBusy);
        Assert.Single(battle.Events, entry => entry.Kind == "Draw" && entry.ActorId == caster.Id);
    }

    private void Check(string identity, List<string> failures, Action check)
    {
        try
        {
            check();
        }
        catch (Exception error)
        {
            output.WriteLine($"{identity}: {error.Message.Split(Environment.NewLine)[0]}");
            failures.Add($"{identity}: {error}");
        }
    }

    private static int Stock(BattleCombatant caster, int id) => caster.MagicStocks.FirstOrDefault(stock => stock.Id == id)?.Count ?? 0;

    private static BattleHudController Hud(BattleSession battle, string actor, BattleAbility ability)
    {
        BattleHudController hud = new(battle, (attacker, target) => GameWorld.ExecuteBattleCommand(battle, new(BattleInputKind.Attack, ActorId: attacker, TargetId: target, Mode: battle.Mode) { ForcePhysical = true }), () => Assert.Fail("Unexpected debug selection."), () => battle.AdvanceTurn(), execute: input => GameWorld.ExecuteBattleCommand(battle, input));
        hud.SelectParty(actor);
        Assert.Equal(actor, hud.SelectedActor?.Id);
        int command = hud.Commands.ToList().IndexOf(ability);
        Assert.InRange(command, 0, hud.Commands.Count - 1);
        hud.Choose(command);
        return hud;
    }

    private static void Pick(BattleHudController hud, int id)
    {
        int choice = hud.ActionChoices.ToList().FindIndex(action => action.Id == id);
        Assert.InRange(choice, 0, hud.ActionChoices.Count - 1);
        hud.Choose(choice);
    }

    private ushort[] Resolve(BattleSession battle, BattleCombatant actor, BattleHudController hud, string name, string? targetId = null, bool triggerGunblade = false, Action<BattleSession>? inspectFrame = null)
    {
        int before = battle.Events.Count;
        long firstFrame = battle.Frame;
        ConfirmTarget(hud, targetId);
        Assert.True(actor.IsBusy, $"{name} did not queue a command.");
        HashSet<ushort> descriptors = [];
        bool pressedTrigger = false;
        int callback = 0;
        for (; callback < 4096 && (actor.IsBusy || battle.Presentation!.HasActiveAction); callback++)
        {
            if (triggerGunblade && !pressedTrigger && battle.GunbladeTriggerWindowOpen)
            {
                GameWorld.ExecuteBattleCommand(battle, new(BattleInputKind.GunbladeTrigger));
                pressedTrigger = true;
            }
            if (battle.CanQueueNativeScanInput)
            {
                battle.QueueNativeScanInput(BattleScanButton.Confirm);
            }
            battle.Tick();
            inspectFrame?.Invoke(battle);
            if (battle.Presentation!.Graphics.OriginalEffect is { ReturnedDescriptor: > 0 } effect)
            {
                descriptors.Add(effect.RequestedEffect);
            }
        }
        if (actor.IsBusy)
        {
            BattlePresentationProcess process = battle.Presentation!;
            NativeBattleOriginalEffectState? effect = process.Graphics.OriginalEffect;
            string tasks = effect is null ? "" : string.Join(", ", effect.Pools.SelectMany(pool => pool.Slots).Where(task => task.Flags != 0).Select(task => $"{task.Callback:X}:{task.ReadWord(0xC)}"));
            string io = "";
            if (process.NativeEffectMemory is { EffectIo.BaseOffset: int offset, Arena: { } arena })
            {
                io = Convert.ToHexString(arena.Read(offset, 5));
            }
            Assert.Fail($"{name} still owned its invocation after {callback} callbacks at effect {effect?.RequestedEffect}, tasks [{tasks}], IO {io} result {process.NativeEffectIoResult}.");
        }
        Assert.False(battle.Presentation!.HasActiveAction, $"{name} retained its active presentation.");
        if (triggerGunblade)
        {
            Assert.True(pressedTrigger);
            NativeBattleWeaponSetupMemory timing = Assert.IsType<NativeBattleWeaponSetupMemory>(battle.CaptureForContinuation().NativeActionScratch!.WeaponSetupMemory);
            Assert.Equal<short?>(1, timing.LastGunbladeContactCount);
            Assert.True(NativeGunbladeAttack.TriggerSucceeded(timing.LastGunbladeTiming!.Value));
        }
        BattleEvent[] events = battle.Events.Skip(before).Where(item => item.ActorId == actor.Id).ToArray();
        Assert.Contains(events, item => item.Kind == "ActionComplete");
        ushort[] requestedEffects = descriptors.Order().ToArray();
        output.WriteLine($"{actor.Id} {name} entered at {firstFrame}, completed in {callback} callbacks; native descriptors [{string.Join(", ", requestedEffects)}]; contacts {events.Count(item => item.Kind == "EffectContact")}.");
        return requestedEffects;
    }

    private static void ConfirmTarget(BattleHudController hud, string? targetId = null)
    {
        if (hud.SelectingTarget)
        {
            BattleCombatant target = Assert.IsType<BattleCombatant>(hud.Targets.LastOrDefault(entry => targetId is null || entry.Id == targetId));
            hud.SelectTarget(target.Id, false);
            hud.Navigate(MenuInput.Confirm);
        }
    }

    private sealed class PreparedBattle : IDisposable
    {
        private readonly GameWorld world;
        internal BattleSession Battle { get; }

        internal PreparedBattle(bool includeAllPartyModels = false, ushort formation = ExpandedBattleInstalledEntry.Formation, int? unacquiredGuardian = null, int fireStock = 2, BattleWeaponDefinition[]? weapons = null, bool holdEnemyCommands = true, ResourceService? selectedResources = null, bool itemCommand = false, int? extraItem = null)
        {
            string directory = TestResources.GameDirectory;
            GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory, selectedResources: selectedResources);
            if (extraItem is int item)
            {
                field = field with { Economy = field.Economy!.AddItem(item, 2, out _) };
            }
            world = ExpandedBattleEffectMatrixTests.StartBattle(directory, field, formation, requireMaximumParty: false, nativeSeed: ExpandedBattleInstalledEntry.Seed, prepareVitals: vitals => Prepare(vitals, reviveTarget: !includeAllPartyModels, unacquiredGuardian, fireStock, weapons, itemCommand), allies: includeAllPartyModels ? 11 : 3, additionalEnemies: 0, selectedResources: selectedResources);
            Battle = Assert.IsType<BattleSession>(world.Battle);
            Battle.ConfigureDiagnosticScheduling(holdEnemyCommands);
            Battle.SetMode(BattleAtbMode.Normal);
            ExpandedBattleInstalledEntry.WaitForEntry(world, Battle);
        }

        internal void TickHosted() => world.ApplyBattleInput(new(BattleInputKind.Tick));

        internal BattleSession CreateReady(string actorId)
        {
            BattleSession fork = Battle.ForkForContinuation();
            Ready(fork, actorId);
            return fork;
        }

        internal static void Ready(BattleSession fork, string actorId)
        {
            fork.Combatants.Single(actor => actor.Id == actorId).Atb = BattleSession.AtbMaximum;
            for (int callback = 0; callback < 1200 && !fork.CanChoosePlayerCommand(actorId); callback++)
            {
                fork.Tick();
            }
            Assert.True(fork.CanChoosePlayerCommand(actorId));
        }

        private static NativeCharacterVitals Prepare(NativeCharacterVitals vitals, bool reviveTarget, int? unacquiredGuardian, int fireStock, BattleWeaponDefinition[]? weapons, bool itemCommand)
        {
            for (int id = 0; id < 16; id++)
            {
                if (id == unacquiredGuardian)
                {
                    continue;
                }
                vitals = vitals.AcquireGuardianForce(id);
                if (!vitals.Records[0].Junction.GuardianForceAssignments.Contains(id))
                {
                    vitals = vitals.ToggleGuardianForceJunction(0, id);
                }
            }
            NativeCharacterVital[] records = vitals.Records.ToArray();
            foreach (BattleWeaponDefinition weapon in weapons ?? [])
            {
                int row = Array.FindIndex(records, vital => vital.CharacterId == weapon.CharacterId);
                Assert.InRange(row, 0, records.Length - 1);
                records[row] = records[row] with { Weapon = checked((byte)weapon.Id) };
            }
            uint Command(byte id)
            {
                int index = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf(id);
                Assert.True(index >= 0);
                return (uint)(20 + index);
            }
            for (int row = 0; row < 2; row++)
            {
                NativeCharacterVital caster = records[row];
                int first = row * 25 + 1;
                NativeMagicStock[] magic = Enumerable.Range(0, caster.MagicInventory.Length).Select(index => index < 25 ? new NativeMagicStock((byte)(first + index), 2) : new NativeMagicStock(0, 0)).ToArray();
                if (row == 0)
                {
                    magic[0] = new(1, (byte)fireStock);
                }
                uint commands = row == 0 ? Command(2) | (Command(3) << 8) | (Command(itemCommand ? (byte)4 : (byte)6) << 16) : Command(2);
                records[row] = caster with { Junction = caster.Junction with { Commands = commands }, MagicInventory = magic, GuardianForceCompatibility = Enumerable.Repeat((ushort)1000, 16).ToArray() };
            }
            if (reviveTarget)
            {
                records[2] = records[2] with { HitPoints = new(0, 0), Status = 1 };
            }
            return vitals with { Records = records };
        }

        public void Dispose() => world.Dispose();
    }
}
