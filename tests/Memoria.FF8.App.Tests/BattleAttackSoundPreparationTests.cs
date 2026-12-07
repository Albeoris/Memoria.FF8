using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleAttackSoundPreparationTests
{
    [Fact]
    public async Task EquippedAttackSoundPreparationRemainsSilentAndPreservesNativePlayback()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        using BattleAssets assets = new(directory);
        const byte player = 10;
        int weapon = assets.WeaponDefinitions.First(definition => definition.CharacterId == player).Id;
        NativeBattleGraphicsResource resource = assets.ReadNativeGraphicsResource(new() { Id = "player", IsPlayer = true, ModelId = player, WeaponId = weapon });
        byte sequence = NativeBattleActionGraphics.ResolvePlayerSequence(1, 0, 0, game.ReadNativeBattleCommandSequences());
        HashSet<uint> effects = [];
        NativeBattleSequenceDependencies.ReadSounds(resource, sequence, resource.SequenceSoundModelId ?? resource.CombatStyleModelId ?? player, game.ReadNativeBattleGraphicsRules().ActorSounds1120!.Value, effects);
        Assert.Contains(31, effects.Select(EventEngine.MapGlobalSoundSample));
        Assert.Contains(170, effects.Select(EventEngine.MapGlobalSoundSample));

        PcmMixer warmedMixer = new();
        PcmMixer controlMixer = new();
        int outputs = 0;
        using FieldAudioPresentation warmed = new(directory, "")
        {
            OutputFactory = () =>
            {
                outputs++;
                return new(warmedMixer);
            }
        };
        using FieldAudioPresentation control = new(directory, "") { OutputFactory = () => new(controlMixer) };
        Func<IReadOnlyCollection<uint>, Action> prepare = warmed.CaptureBattleSoundPreparation();
        Action publish = await Task.Run(() => prepare(effects));
        publish();
        Assert.Equal(0, outputs);
        Assert.Equal(0, warmed.SoundVoiceCount);

        NativeGlobalSoundProcess process = NativeGlobalSoundProcess.FromBufferlessColdProcess();
        foreach (uint effect in effects.Where(effect => EventEngine.MapGlobalSoundSample(effect) is 31 or 170).Order())
        {
            (process, NativeBattleModuleSound send) = new NativeBattleModuleSound(effect, 0, null) { RawPan = 128, Volume = 127 }.Commit46B2A0(process);
            warmed.PlayBattleModuleSoundStrict(send);
            control.PlayBattleModuleSoundStrict(send);
            short[] actual = new short[8192];
            short[] expected = new short[actual.Length];
            warmedMixer.Render(actual);
            controlMixer.Render(expected);
            Assert.Contains(actual, sample => sample != 0);
            Assert.Equal(expected, actual);
            warmed.StopSounds();
            control.StopSounds();
        }
        Assert.Equal(1, outputs);
    }
}
