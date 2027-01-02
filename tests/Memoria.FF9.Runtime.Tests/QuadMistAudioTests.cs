using System.Text.Json;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class QuadMistTests
{
    private static void CheckAudio(QuadMistRules rules)
    {
        GameProgress progress = new();
        progress.AddItem(512, 5);
        progress.CardCollection.Wins = 1;
        QuadMistMatch match = QuadMistMatch.Open(progress, rules, 0);
        List<FieldSound> sounds = [];

        void Check(int input, params int[] expected)
        {
            sounds.Clear();
            QuadMistPhase phase = match.Phase;
            match.Handle(input, progress, rules, sounds.Add);
            Require(sounds.Select(sound => sound.Id).SequenceEqual(expected) && sounds.All(sound => sound is { Command: 0xd000, Value: 128, Balance: 127 }), $"sound for {phase} input {input}");
        }

        Check(0);
        Check(0x20, 1853);
        Check(Confirm, 1854);
        Check(0x80, 1853);
        Check(0x800, 1047);
        Check(Confirm, 1047);
        Check(Cancel, 101);
        for (int i = 0; i < 5; i++)
        {
            Check(Confirm, 1047);
        }
        sounds.Clear();
        match.Handle(Confirm, progress, rules, sounds.Add);
        int blocks = match.Board.Count(cell => cell < QuadMistMatch.Empty);
        Require(match.Fade == 0, "board fades in before dealing");
        for (int step = 0; step < QuadMistMatch.FadeSteps; step++)
        {
            match.Handle(0, progress, rules, sounds.Add);
        }
        Require(match.DealTick == 0 && match.Fade == 1, "board is visible when dealing starts");
        for (int step = 0; step < blocks * QuadMistMatch.BlockSteps; step++)
        {
            Require(match.Phase == QuadMistPhase.Blocks && match.BlockTick(match.BlockOrder[step / QuadMistMatch.BlockSteps]) == step % QuadMistMatch.BlockSteps * QuadMistMatch.TicksPerStep, "blocks appear in deal order");
            match.Handle(0, progress, rules, sounds.Add);
            Require(sounds.Count(sound => sound.Id == 1859) == (step + 1) / QuadMistMatch.BlockSteps, "one sound when each block lands");
        }
        Require(sounds[^1] == new FieldSound(0xd000, 1858, 0, 128, 127), "coin starts on toss");
        int dealt = sounds.Count(sound => sound.Id == 1857);
        byte[] toss = JsonSerializer.SerializeToUtf8Bytes(match);
        FieldSound stop = new(0x5100, 1858, 0, 0, 0);
        sounds.Clear();
        for (int step = 1; step <= 30; step++)
        {
            match.Handle(0, progress, rules, sounds.Add);
            Require(sounds.Count(sound => sound == stop) == (step < 14 ? 0 : 1), "coin stops once on landing");
        }
        Require(dealt + sounds.Count(sound => sound.Id == 1857) == 5, "the five cards arrive once across board setup and the toss");
        match = JsonSerializer.Deserialize<QuadMistMatch>(toss)!;
        sounds.Clear();
        match.Handle(Confirm, progress, rules, sounds.Add);
        Require(sounds.Where(sound => sound.Id == 1858).SequenceEqual([stop]), "skip stops the coin without replaying it");

        match = Board();
        match.Board[5] = QuadMistMatch.BlockA;
        Check(Confirm, 1854);
        Check(Cancel, 1855);
        Check(0x40, 1853);
        Check(Confirm, 1853);
        Check(0x10, 1853);
        Check(0x80, 1853);
        match.Pieces[1] = new QuadMistPiece(0, 20, 0, 0, 0, 4);
        match.Board[1] = 5;
        Check(Confirm, 1857, 1861);
        Check(0);
        Check(Confirm);
        int delay = match.Delay;
        match.Handle(Confirm, progress, rules, sounds.Add);
        Require(match.Delay == delay - 1 && match.Phase == QuadMistPhase.Opponent && sounds[^1].Id == 1854, "confirmation warns without skipping the opponent");

        progress = new GameProgress();
        match = Board();
        match.Pieces[0] = new QuadMistPiece(0, 255, 0, 0, 0, 5);
        match.Pieces[5] = new QuadMistPiece(0, 20, 0, 1, 0, 65);
        match.Board[6] = 5;
        match.Board[2] = 6;
        match.Board[1] = 7;
        Check(Confirm, 1857);
        List<(int Tick, int Sound)> duel = [];
        for (int step = 1; match.Phase == QuadMistPhase.Battle && step < 100; step++)
        {
            match.Handle(0, progress, rules, cue => duel.Add((step * 3, cue.Id)));
            if (step == 12)
            {
                match = JsonSerializer.Deserialize<QuadMistMatch>(JsonSerializer.SerializeToUtf8Bytes(match))!;
            }
        }
        Require(duel.SequenceEqual([(36, 1863), (120, 1861), (150, 1862), (180, 1861)]), "impact, capture, combo and direct capture play once across restore");

        foreach (var (blue, cue) in new[] { (0, 2332), (4, 2332), (5, 2333), (6, 2331), (10, 1852) })
        {
            match = Board();
            match.Board = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, -1, -1, -1, -1, -1, -1];
            match.Red = Enumerable.Range(0, 10).Select(i => i >= blue).ToArray();
            match.Phase = QuadMistPhase.Battle;
            Check(0);
            while (match.Delay > 1)
            {
                Check(0);
            }
            Check(0, cue);
            Check(0);
        }
    }

    private static void CheckAudioResources(Ff9Resources resources)
    {
        Require(resources.FindAudio(Ff9SoundBank.Music, 66) != null, "installed Tetra Master music");
        foreach (int id in new[] { 101, 1047, 1852, 1853, 1854, 1855, 1856, 1857, 1858, 1859, 1861, 1862, 1863, 1864, 2331, 2332, 2333 })
        {
            Require(resources.FindAudio(Ff9SoundBank.Effect, id) != null, $"installed Tetra Master sound {id}");
        }
    }
}
