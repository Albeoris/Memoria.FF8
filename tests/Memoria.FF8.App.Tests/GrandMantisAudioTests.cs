using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class GrandMantisAudioTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Formation_143_plays_each_installed_attack(bool demaster)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(!demaster || Directory.Exists(Path.Combine(directory, "DEMASTER_EXP")), "Installed Demaster assets are required.");
        string settings = Directory.CreateTempSubdirectory("memoria-battle-audio-").FullName;
        try
        {
            string mods = Directory.CreateDirectory(Path.Combine(settings, "mods")).FullName;
            File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), demaster ? "enabled = 1\n" : "enabled = 0\n");
            using GameResourceHost host = new(directory, applicationBaseDirectory: settings, watch: false, modLocations: new(mods, [mods], mods, mods));
            if (demaster)
            {
                var installed = Assert.Single(host.Mods.InstalledPackages, package => package.Id == ModRuntime.InstalledDemasterPackageId);
                Assert.Equal(ModEffectiveStatus.Active, installed.Status);
            }
            using GameAssets game = new(directory, resources: host.Resources);
            GameSession session = GameWorld.CreateColdProcess(directory);
            session.StartNewGame();
            NativeCharacterVitals party = game.ReadNewGameCharacterVitals().AcquireGuardianForce(0) with { CombatParty = [0, 3, 255] };
            session.SetCharacterVitals(party.RebuildParty().Rest());
            using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: game, modelOverrides: host);
            BattleSession battle = world.StartDiagnosticBattle(new(143, 0, 0, 0, 0) { BattleMusic = 5, PrimaryMusicChannel = -1 });
            BattleCombatant enemy = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.IsActive);
            Assert.Equal(37, enemy.ModelId);
            battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: enemy.Id);
            for (int step = 0; step < 1024 && !battle.NativeEntryReady; step++)
            {
                battle.Tick();
            }
            Assert.True(battle.NativeEntryReady);
            NativeBattleAiDefinition ai = enemy.NativeAi!;
            List<NativeBattleModuleSound> sounds = [];
            BattleAudioPresentation audio = BattleAudioTestOutput.Create(sounds.Add);
            audio.Update(battle);
            Play(2, 13, 17, 17);
            Play(158, 14, 17, 17);
            Play(157, 12, 410068, 1578);

            void Play(ushort actionId, byte sequence, uint expectedSound, int expectedSample)
            {
                int first = 16 * ai.LevelBand;
                int index = Array.FindIndex(ai.Abilities, first, 16, row => row.Command == 8 && row.Id == actionId && row.Sequence == sequence);
                Assert.InRange(index, first, first + 15);
                int slot = index - first;
                NativeBattleAiAbility ability = ai.Abilities[index];
                BattleNativeAction action = battle.ReadDefinition().NativeActions.Single(candidate => candidate.Command == ability.Command && candidate.ActionId == actionId);
                BattleDiagnosticEnemyAbility selection = new(enemy.ModelId, enemy.SceneSlot!.Value, ai.LevelBand, slot, ability.Command, actionId, ability.Sequence, 201);
                enemy.Atb = BattleSession.AtbMaximum;
                for (int step = 0; step < 1024 && !battle.CanSubmitDiagnosticEnemyAbility(enemy.Id, selection); step++)
                {
                    battle.Tick();
                }
                Assert.True(battle.CanSubmitDiagnosticEnemyAbility(enemy.Id, selection));
                audio.Update(battle);
                sounds.Clear();
                battle.SubmitDiagnosticEnemyAbility(enemy.Id, selection, action.MagicId);
                for (int step = 0; step < 1600; step++)
                {
                    battle.Tick();
                    audio.Update(battle);
                    if (battle.ActiveAction is null && battle.QueuedActions.Count == 0 && !enemy.IsBusy && sounds.Count > 0)
                    {
                        break;
                    }
                }
                Assert.Null(battle.ActiveAction);
                Assert.Empty(battle.QueuedActions);
                Assert.False(enemy.IsBusy);
                NativeBattleModuleSound sound = Assert.Single(sounds, cue => cue.Sound == expectedSound);
                Assert.InRange(sound.ReadCommittedVoice(), (byte)0, (byte)31);
                Assert.InRange(FieldAudioPresentation.ResolveNativeModuleSoundPan(sound), 0u, 127u);
                Assert.InRange(sound.Volume, 1u, 127u);
                int sample = sound.PlaybackSampleIndex ?? NativeGlobalSoundProcess.MapSample(sound.Sound);
                Assert.Equal(expectedSample, sample);
                PcmAudio pcm = PcmAudioDecoder.ReadSample(host.Resources, sample);
                Assert.Contains(pcm.Bytes, value => value != 0);
            }
        }
        finally
        {
            Directory.Delete(settings, recursive: true);
        }
    }
}
