using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Runtime;
using Memoria.FF8.Events;

namespace Memoria.FF8.App.Tests;

public sealed class StatusEffectAudioTests(InstalledBattleResourceFixture fixture) : IClassFixture<InstalledBattleResourceFixture>
{
    [Theory]
    [InlineData((ushort)121, false)]
    [InlineData((ushort)122, false)]
    [InlineData((ushort)145, false)]
    [InlineData((ushort)121, true)]
    [InlineData((ushort)122, true)]
    [InlineData((ushort)145, true)]
    public void InstalledStatusEffectAudioReachesOutput(ushort effect, bool ordinaryCast)
    {
        VerifyStatusEffectAudio(effect, ordinaryCast);
    }

    private void VerifyStatusEffectAudio(ushort effect, bool ordinaryCast, BattleActionDefinition? selectedAction = null)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory, resources: fixture.Host.Resources);
        uint[] expectedSounds = effect switch
        {
            106 => [game.ReadNativeReflectResources().Sound],
            109 => [game.ReadNativeDispel109Resources().Sound],
            111 => [game.ReadNativeAuraResources().Sound],
            114 => [game.ReadNativeZombieResources().Sound],
            121 => [game.ReadNativeBlindResources().Sound],
            122 => [game.ReadNativeStatusMagicResources(effect).Sound],
            145 => [game.ReadNativeSleep145Resources().Sound],
            146 => [game.ReadNativeTornado146Resources().WindSound, game.ReadNativeTornado146Resources().LandSound],
            _ => throw new InvalidOperationException()
        };
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: fixture.Host.Resources, sharedAssets: game, modelOverrides: fixture.Host);
        using BattleAssets assets = new(directory, game.Resources, fixture.Host);
        BattleSession battle;
        if (ordinaryCast || effect == 109)
        {
            BattleDefinition original = NativeBattleTestDefinitions.CreateTargetGuardianDefinition(game, assets, 3, 95, out NativeBattleGraphicsDefinition graphics);
            BattleActionDefinition magic = selectedAction ?? assets.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.NativeAction?.MagicId == effect);
            BattleCombatantDefinition player = original.Combatants[0] with { Abilities = [magic.Ability], EquipmentIds = [], NativeMagicInventory = Enumerable.Range(0, 32).Select(slot => slot == 0 && magic.Ability == BattleAbility.Magic ? new NativeMagicStock((byte)magic.Id, 10) : new NativeMagicStock(0, 0)).ToArray() };
            BattleDefinition definition = original with { Combatants = [player, original.Combatants[1]], ActionDefinitions = [magic], Items = magic.Ability == BattleAbility.Item ? [new(magic.Id, 10)] : [], GuardianForces = [], NativeEffectCatalog = game.ReadNativeEffectCatalogForEffects([effect]) };
            battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
            for (int callback = 0; callback < 400 && (!battle.NativeEntryReady || !battle.Combatants.Single(actor => actor.Id == "party").IsReady); callback++)
            {
                battle.Tick();
            }
            Assert.True(battle.NativeEntryReady);
            battle.QueueAction("party", "enemy", magic.Ability, magic.Id);
            if (!ordinaryCast)
            {
                for (int callback = 0; callback < 1000 && battle.Presentation!.Graphics.OriginalEffect is not { RequestedEffect: 109, ReturnedDescriptor: > 0 }; callback++)
                {
                    battle.Tick();
                }
                Assert.True(battle.Presentation!.Graphics.OriginalEffect is { RequestedEffect: 109, ReturnedDescriptor: > 0 });
                Assert.DoesNotContain(battle.Presentation.LastStep.Sounds, sound => expectedSounds.Contains(sound.Sound));
                battle = battle.ForkForContinuation();
                TestContext.Current.TestOutputHelper!.WriteLine($"Dispel component retained its authentic {magic.Ability} action {magic.Id} entry and caller context before the first sound.");
            }
        }
        else
        {
            battle = NativeBattleComponentSourceTests.PrepareComponentSource(world, NativeBattleComponentSourceTests.CreateComponentRequest(effect));
        }
        AssertStatusSound(battle, expectedSounds, directory, true);
    }

    [Theory]
    [InlineData((ushort)106, false)]
    [InlineData((ushort)109, false)]
    [InlineData((ushort)114, false)]
    [InlineData((ushort)146, false)]
    [InlineData((ushort)106, true)]
    [InlineData((ushort)109, true)]
    [InlineData((ushort)114, true)]
    [InlineData((ushort)146, true)]
    public void InstalledPositionalEffectAudioReachesOutput(ushort effect, bool ordinaryCast)
    {
        BattleActionDefinition? action = null;
        if (ordinaryCast)
        {
            using BattleAssets assets = new(TestResources.GameDirectory, fixture.Host.Resources, fixture.Host);
            action = assets.ActionDefinitions.FirstOrDefault(action => action.Ability == BattleAbility.Magic && action.NativeAction?.MagicId == effect)
                ?? assets.ActionDefinitions.FirstOrDefault(action => action.Ability == BattleAbility.Item && action.NativeAction?.MagicId == effect);
            Assert.NotNull(action);
            TestContext.Current.TestOutputHelper!.WriteLine($"Selected positional {action.Ability} action {action.Id} ({action.Name}) uses graphics {effect}.");
        }
        VerifyStatusEffectAudio(effect, ordinaryCast, action);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstalledAuraAudioReachesOutput(bool ordinaryCast)
    {
        if (!ordinaryCast)
        {
            VerifyStatusEffectAudio(111, false);
            return;
        }
        using BattleAssets assets = new(TestResources.GameDirectory, fixture.Host.Resources, fixture.Host);
        BattleActionDefinition? aura = assets.ActionDefinitions.SingleOrDefault(action => action.Ability == BattleAbility.Magic && action.NativeAction is { AttackType: 2 } native && (native.Statuses1 & 0x100) != 0)
            ?? assets.ActionDefinitions.SingleOrDefault(action => action.Ability == BattleAbility.Item && action.NativeAction is { AttackType: 2, MagicId: 111 } native && (native.Statuses1 & 0x100) != 0);
        Assert.SkipUnless(aura is not null, "The selected native spell and item tables do not define a player Aura action.");
        TestContext.Current.TestOutputHelper!.WriteLine($"Selected Aura {aura!.Ability} action {aura.Id} ({aura.Name}) uses graphics {aura.NativeAction!.MagicId}.");
        VerifyStatusEffectAudio(aura.NativeAction.MagicId, true, aura);
    }

    private static void AssertStatusSound(BattleSession battle, IReadOnlyList<uint> expectedSounds, string directory, bool requireAll)
    {
        BattleSession restored = battle.ForkForContinuation();
        List<NativeBattleModuleSound> restoredSounds = [];
        BattleAudioPresentation restoredAudio = BattleAudioTestOutput.Create(sound =>
        {
            if (expectedSounds.Contains(sound.Sound))
            {
                restoredSounds.Add(sound);
            }
        });
        restoredAudio.Update(restored);
        PcmMixer mixer = new();
        using FieldAudioPresentation output = new(directory, string.Empty) { OutputFactory = () => new(mixer) };
        List<NativeBattleModuleSound> sounds = [];
        BattleAudioPresentation audio = BattleAudioTestOutput.Create(sound =>
        {
            if (!expectedSounds.Contains(sound.Sound))
            {
                return;
            }
            sounds.Add(sound);
            TestContext.Current.TestOutputHelper!.WriteLine($"sound={sound.Sound} pan={sound.Pan} rawPan={sound.RawPan}");
            output.PlayBattleModuleSoundStrict(sound);
        });
        audio.Update(battle);
        for (int callback = 0; callback < 1000; callback++)
        {
            battle.Tick();
            restored.Tick();
            restoredAudio.Update(restored);
            audio.Update(battle);
            int played = sounds.Count;
            audio.Update(battle);
            Assert.Equal(played, sounds.Count);
            if (sounds.Count > 0 && battle.ActiveAction is null && battle.Presentation!.Graphics.OriginalEffect is { ReturnedDescriptor: 0 })
            {
                break;
            }
        }
        Assert.NotEmpty(sounds);
        if (expectedSounds.Count == 1)
        {
            Assert.Single(sounds);
        }
        if (requireAll)
        {
            Assert.All(expectedSounds, sound => Assert.Contains(sounds, published => published.Sound == sound));
        }
        Assert.Equal(sounds, restoredSounds);
        Assert.Null(battle.ActiveAction);
        Assert.Equal(0u, battle.Presentation!.Graphics.OriginalEffect!.ReturnedDescriptor);
        short[] samples = new short[44100];
        mixer.Render(samples);
        Assert.True(samples.Count(sample => sample != 0) > 100);
        Assert.True(samples.Sum(sample => (double)sample * sample) > 1_000_000);
        if (expectedSounds.Count != 1)
        {
            Assert.All(sounds, sound => Assert.NotEmpty(PcmAudioDecoder.ReadSample(directory, EventEngine.MapGlobalSoundSample(sound.Sound)).Bytes));
            return;
        }
        NativeBattleModuleSound heard = sounds[0];
        PcmAudio pcm = PcmAudioDecoder.ReadSample(directory, EventEngine.MapGlobalSoundSample(heard.Sound));
        NativeMusicCatalog catalog = new(directory);
        PcmMixer reference = new();
        using PcmMixer.Voice expected = reference.Create(pcm.Bytes, pcm.SampleRate, pcm.Channels);
        expected.Volume(FieldAudioPresentation.OutputGain(catalog.SoundVolume(127), 100));
        expected.Pan(catalog.SoundPan((int)FieldAudioPresentation.ResolveNativeModuleSoundPan(heard)));
        expected.Play(false);
        short[] expectedSamples = new short[samples.Length];
        reference.Render(expectedSamples);
        Assert.Equal(expectedSamples, samples);
    }

    private static void AssertStatusSound(BattleSession battle, uint expectedSound, string directory) => AssertStatusSound(battle, [expectedSound], directory, true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OriginalGratSleepingGasAndDrawCastSleepReachTheirOwnSamples(bool drawCast)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory, resources: fixture.Host.Resources);
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: fixture.Host.Resources, sharedAssets: game, modelOverrides: fixture.Host);
        BattleSession battle = world.StartEffectPreview(new(15, 0, drawCast ? (ushort)145 : (ushort)168));
        BattleCombatant caster = battle.Combatants.Single(actor => actor.IsPlayer);
        BattleCombatant grat = battle.Combatants.Single(actor => !actor.IsPlayer);
        uint expected;
        if (drawCast)
        {
            BattleDefinition original = battle.ReadDefinition();
            BattleDefinition definition = original with { Combatants = original.Combatants.Select(actor => actor.Id == caster.Id ? actor with { InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Attack, BattleAbility.Draw] } : actor).ToArray() };
            battle = GameWorld.CreateLiveBattleSession(definition, new GameplayPreferences { AtbMode = BattleAtbMode.TurnBased }, game, world.BattleResources, new EffectPreviewRequest(15, 0, 145).CreateArena());
            caster = battle.Combatants.Single(actor => actor.IsPlayer);
            grat = battle.Combatants.Single(actor => !actor.IsPlayer);
            for (int callback = 0; callback < 400 && !battle.CanChoosePlayerCommand(caster.Id); callback++)
            {
                battle.Tick();
            }
            Assert.True(battle.CanChoosePlayerCommand(caster.Id));
            Assert.Contains(BattleAbility.Draw, caster.Abilities);
            BattleActionDefinition sleep = world.BattleResources.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.NativeAction?.MagicId == 145);
            Assert.Contains(grat.NativeDrawSlots, slot => slot.Id == sleep.Id);
            battle.QueueAction(caster.Id, grat.Id, BattleAbility.Draw, sleep.Id, drawCast: true, drawCastTargetId: grat.Id);
            expected = game.ReadNativeSleep145Resources().Sound;
        }
        else
        {
            NativeBattleAiDefinition original = world.BattleResources.ReadEnemyAi(15, grat.Level);
            NativeBattleAiAbility gas = original.Abilities.First(ability => ability.Command == 8 && ability.Id == 113);
            BattleNativeAction action = world.BattleResources.NativeActions.Single(action => action.Command == gas.Command && action.ActionId == gas.Id);
            Assert.Equal((ushort)168, action.MagicId);
            Assert.DoesNotContain(original.Abilities, ability => world.BattleResources.NativeActions.Any(action => action.Command == ability.Command && action.ActionId == ability.Id && action.MagicId == 145));
            BattlePresentationProcess process = battle.Presentation!;
            BattleModelOwner source = process.FindOriginalActor(NativeBattleModelSlot.Decode(3))!;
            BattleModelOwner recipient = process.FindOriginalActor(NativeBattleModelSlot.Decode(0))!;
            NativeBattleActionHeaderPreparation header = new(source, gas.Command, gas.Sequence, -1, gas.Id, action.MagicId, null);
            process.BeginDiagnosticAction(header, [new(new(recipient, 0, 1, 0, 0, 0, 0), null)]);
            expected = game.ReadNativeSleepingGas168Resources().Sound;
        }
        AssertStatusSound(battle, expected, directory);
    }
}
