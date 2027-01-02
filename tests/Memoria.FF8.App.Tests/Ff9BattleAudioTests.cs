using System.Diagnostics;
using Memoria.FF8.Audio;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9BattleAudioTests
{
    [Fact]
    public async Task MovingTheBattleCursorPlaysTheInstalledMenuSound()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(path) && Directory.Exists(tools), "Select installed FFIX resources and FFmpeg tools.");
        using Ff9Resources resources = new(path);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        progress.Party.Members[0].MenuType = 8;
        Ff9Battle battle = new(resources.LoadBattle(336), progress, resources.Party, new byte[2048], seed: 0, retainEffectGraphics: false);
        Ff9GameInput controls = new();
        for (int tick = 0; tick < 1000 && battle.ReadySlot == null; tick++)
        {
            battle.Tick(controls.TakeBattle());
        }
        Assert.Equal(0, battle.ReadySlot);
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using Ff9BattleAudio playback = new(battle, output, tools, error => Assert.Fail(error.Message));
        controls.Sample(new() { MenuVertical = 1 }, 0);
        battle.Tick(controls.TakeBattle());
        Assert.Equal(2, battle.SelectedCommand);
        short[] samples = new short[1024];
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        do
        {
            await Task.Delay(1, deadline.Token);
            playback.Update(TimeSpan.FromMilliseconds(1), false);
            mixer.Render(samples);
        } while (!samples.AsSpan().ContainsAnyExcept((short)0));
    }

    [Theory]
    [InlineData(336, BattleActionKind.Attack, 176)]
    [InlineData(336, BattleActionKind.EnemyCommand, 0)]
    [InlineData(338, BattleActionKind.EnemyCommand, 1)]
    public async Task InstalledBattleCuesReachTheEffectsMixer(int id, BattleActionKind kind, int ability)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_BATTLE_AUDIO_{id}") == "1", "Select the corresponding installed FFIX battle sounds.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(path) && Directory.Exists(tools), "Select installed FFIX resources and FFmpeg tools.");
        using Ff9Resources resources = new(path);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 5, 6, 7];
        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, new byte[2048], 1);

        while (battle.Frame < 700 && !(battle.CurrentTiming is { } timing && timing.Kind == kind && timing.Ability == ability))
        {
            Advance();
        }
        BattleCommandTiming active = Assert.IsType<BattleCommandTiming>(battle.CurrentTiming);
        Assert.Equal(kind, active.Kind);
        Assert.Equal(ability, active.Ability);
        List<(int Tick, FieldSound Sound)> sounds = [];
        battle.Sound += sound => sounds.Add((battle.Frame - active.Start, sound));
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using (Ff9BattleAudio playback = new(battle, output, tools, error => Assert.Fail(error.Message)))
        {
            while (battle.Frame < active.End)
            {
                Advance();
            }

            Assert.NotEmpty(sounds);
            foreach ((int tick, FieldSound sound) in sounds)
            {
                Assert.InRange(tick, 0, active.End - active.Start - 1);
                Assert.Equal(0xd000, sound.Command);
                Assert.Equal(127, sound.Balance);
                Assert.NotNull(resources.FindAudio(Ff9SoundBank.Effect, sound.Id));
            }

            if (kind == BattleActionKind.Attack)
            {
                int serial = battle.Units[active.Slot].Member!.SerialId;
                Assert.Equal([resources.WeaponSound(serial, false), resources.WeaponSound(serial, true)], sounds.Select(item => item.Sound.Id));
                Assert.Equal(active.Impact - active.Start, sounds[1].Tick);
            }
            else if (id == 336)
            {
                Assert.Equal(24, Assert.Single(sounds).Tick);
                Assert.Equal(673, sounds[0].Sound.Id);
            }
            else
            {
                Assert.Equal([1, 1, 1, 40, 40, 40], sounds.Select(item => item.Tick));
                Assert.Equal(Enumerable.Range(0, 3).Select(i => resources.SpecialEffectSound(null, i)), sounds.Take(3).Select(item => item.Sound.Id));
                Assert.Equal(Enumerable.Range(0, 3).Select(i => resources.SpecialEffectSound(293, i)), sounds.Skip(3).Select(item => item.Sound.Id));
            }

            playback.Update(TimeSpan.Zero, true);
            Assert.False(Audible());
            Stopwatch timeout = Stopwatch.StartNew();
            bool heard = false;
            while (timeout.Elapsed < TimeSpan.FromSeconds(8))
            {
                playback.Update(TimeSpan.FromMilliseconds(1), false);
                if (Audible())
                {
                    heard = true;
                    break;
                }
                await Task.Delay(1, TestContext.Current.CancellationToken);
            }

            Assert.True(heard);
            playback.Update(TimeSpan.Zero, true);
            Assert.False(Audible());
            playback.Update(TimeSpan.Zero, false);
        }
        Assert.False(Audible());

        bool Audible()
        {
            Span<short> samples = stackalloc short[256];
            mixer.Render(samples);
            return samples.ContainsAnyExcept((short)0);
        }

        void Advance()
        {
            battle.Tick(id == 338 && battle.Frame < 225 ? default : battle.AutoPlayInput());
        }
    }
}
