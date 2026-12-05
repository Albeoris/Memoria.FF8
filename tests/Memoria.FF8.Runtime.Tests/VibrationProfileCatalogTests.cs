using System.Security.Cryptography;
using System.Text;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class VibrationProfileCatalogTests
{
    [Fact]
    public void RecoveredProfilesMatchTheNativePortSamples()
    {
        VibrationProfileCatalog catalog = VibrationProfileCatalog.BuiltIn;
        SortedDictionary<string, (int Samples, string Digest)> profiles = new(StringComparer.Ordinal);
        AddBank("field", catalog.Field);
        AddBank("system", catalog.System);
        AddBank("trigger", catalog.BattleTrigger);
        AddBank("world", catalog.World);
        for (int effect = 1; effect <= 345; effect++)
        {
            for (int variant = 0; catalog.GetBattleEffect(effect, variant) is { } bank; variant++)
            {
                AddBank($"mag/{effect}/{variant}", bank);
            }
        }
        Assert.Equal(145, profiles.Count);
        Assert.Equal(27833, profiles.Values.Sum(profile => profile.Samples));
        string encoded = string.Concat(profiles.Select(row => $"{row.Key} {row.Value.Samples} {row.Value.Digest}\n"));
        Assert.Equal("E89AB94E169C95510DFC5E106882456FB813B4780547723C93F7D1C954672C43", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(encoded))));

        void AddBank(string key, NativeVibrationBank bank)
        {
            for (int pattern = 0; pattern < bank.Offsets.Length; pattern++)
            {
                NativeVibrationEnqueue issue = NativeVibrationProcessState.FromColdProcess().Enqueue(bank, pattern, 1);
                if (bank.Offsets[pattern] == 0)
                {
                    Assert.Equal(-1, issue.Handle);
                    continue;
                }
                Assert.Equal(32, issue.Handle);
                NativeVibrationProcessState process = issue.State;
                List<byte> trace = [];
                do
                {
                    process = process.Advance(4);
                    trace.Add(process.Ports[0].RequestedA);
                    trace.Add(process.Ports[0].RequestedB);
                    Assert.True(trace.Count < 4096, $"{key}/{pattern} did not terminate.");
                }
                while (process.IsPlaying(issue.Handle));
                profiles.Add($"{key}/{pattern}", (trace.Count / 2, Convert.ToHexStringLower(SHA256.HashData(trace.ToArray()))));
            }
            Assert.Throws<NotSupportedException>(() => NativeVibrationProcessState.FromColdProcess().Enqueue(bank, bank.Offsets.Length, 1));
        }
    }

    [Fact]
    public void ManualResumeUsesTheSystemEnvelopeOnlyWhileTheQueueIsIdle()
    {
        VibrationProfileCatalog catalog = VibrationProfileCatalog.BuiltIn;
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        session.ResumeVibrationAfterPause(catalog.System);
        NativeVibrationProcessState first = session.VibrationProcess!;
        Assert.True(first.IsPlaying(32));
        Assert.Equal((byte)224, first.Advance(4).Ports[0].RequestedA);
        session.ResumeVibrationAfterPause(catalog.System);
        Assert.Same(first, session.VibrationProcess);
        Assert.Equal(-1, first.StopAll().Enqueue(catalog.Field, 63, 1).Handle);
        Assert.Throws<NotSupportedException>(() => first.StopAll().Enqueue(catalog.Field, 64, 1));
        Assert.NotSame(catalog.GetBattleEffect(327), catalog.GetBattleEffect(330));
        Assert.Same(catalog.GetBattleEffect(330), catalog.GetBattleEffect(327, 3));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void FieldResumeCueStaysSilentWhileVibrationIsDisabledOrPictureMovieIsPlaying(bool vibrationEnabled, bool moviePlaying)
    {
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        if (moviePlaying)
        {
            session.RequestMovie(30);
        }
        NativeVibrationProcessState before = session.VibrationProcess!;
        session.ResumeVibrationAfterPause(VibrationProfileCatalog.BuiltIn.System, vibrationEnabled);
        Assert.Same(before, session.VibrationProcess);
        Assert.All(before.Slots, slot => Assert.Equal(0, slot.Priority));
    }

    [Fact]
    public void AuthoredBanksAreIndependentOfTheClassicPhysicalPointerAlias()
    {
        NativeVibrationProcessState process = NativeVibrationProcessState.FromColdProcess().AndResourcePointer(0xFFFFFF7Fu);
        NativeVibrationEnqueue issued = process.Enqueue(VibrationProfileCatalog.BuiltIn.Field, 32, 1);
        Assert.Equal(32, issued.Handle);
        Assert.True(issued.State.IsPlaying(32));
        Assert.Equal(0xFFFFFF7Fu, issued.State.ResourcePointerAndMask);
    }
}
