using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class LegacyGuardianForceSnapshotTests
{
    [Theory]
    [InlineData("App.Tests.NativeModelDoorContinuationTests.1")]
    [InlineData("App.Tests.NativeModelDoorContinuationTests.2")]
    public void Timber_retains_the_original_high_learned_bank_until_selected_resources_hydrate_it(string fixture)
    {
        string path = TestResources.FixturePath(fixture);
        using JsonDocument original = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement oldRoot = original.RootElement.GetProperty("CharacterVitals");
        JsonElement oldEvent = original.RootElement.GetProperty("EventState");
        JsonElement oldMirror = oldEvent.GetProperty("CharacterVitals");
        Assert.Contains(oldRoot.GetProperty("GuardianForces").EnumerateArray(), guardian => guardian.GetProperty("LearnedAbilities").GetUInt64() != 0);

        GameState pending = GameSession.Load(path);
        AssertPending(pending);
        GameSession bare = new(pending);
        using MemoryStream standalone = new();
        bare.WriteSnapshotPayload(standalone);
        standalone.Position = 0;
        GameState roundTrip = GameSession.Load(standalone);
        AssertPending(roundTrip);

        string installation = TestResources.GameDirectory;
        using GameAssets assets = new(installation);
        NativeCharacterVitals installed = assets.ReadNewGameCharacterVitals();
        GameSession session = new(roundTrip);
        using GameWorld world = new(session, installation, sharedAssets: assets);
        NativeCharacterVitals restored = Assert.IsType<NativeCharacterVitals>(session.State.CharacterVitals);
        Assert.Null(restored.LegacyGuardianForceRows);
        Assert.Equal(JsonSerializer.Serialize(installed.MenuDefinitions), JsonSerializer.Serialize(restored.MenuDefinitions));
        AssertProgress(restored, oldRoot);
        NativeCharacterVitals mirror = ReadMirror(session.State);
        Assert.Null(mirror.LegacyGuardianForceRows);
        AssertProgress(mirror, oldMirror);
        for (int id = 0; id < 16; id++)
        {
            NativeGuardianForceVital baseline = installed.GuardianForces[id];
            NativeGuardianForceVital actual = restored.GuardianForces[id];
            Assert.Equal(baseline.LearnedBank.Low, actual.LearnedBank.Low);
            Assert.Equal(baseline.AbilityProgress.ToArray(), actual.AbilityProgress.ToArray());
            Assert.Equal(baseline.Learning, actual.Learning);
            Assert.Equal(baseline.ForgottenAbilities, actual.ForgottenAbilities);
            Assert.Equal(actual.LearnedBank, mirror.GuardianForces[id].LearnedBank);
        }
        GameplaySaveCharacters currentComponent = GameplaySaveCharacters.Capture(restored);
        AssertProgress(currentComponent.Restore(installed), oldRoot);
        Assert.True(JsonElement.DeepEquals(oldEvent.GetProperty("NameEntity"), session.State.EventState!.Value.GetProperty("NameEntity")));

        void AssertPending(GameState state)
        {
            NativeCharacterVitals root = Assert.IsType<NativeCharacterVitals>(state.CharacterVitals);
            Assert.Equal(ushort.MaxValue, root.LegacyGuardianForceRows);
            Assert.Null(root.MenuDefinitions);
            AssertProgress(root, oldRoot);
            NativeCharacterVitals currentMirror = ReadMirror(state);
            Assert.Equal(root.LegacyGuardianForceRows, currentMirror.LegacyGuardianForceRows);
            AssertProgress(currentMirror, oldMirror);
        }
    }

    [Fact]
    public void Historical_full_banks_survive_deferred_asset_completion()
    {
        string path = TestResources.FixturePath("App.Tests.LegacyGuardianForceSnapshotTests.1");
        byte[] source = File.ReadAllBytes(path);
        using JsonDocument original = JsonDocument.Parse(source);
        JsonElement[] previous = original.RootElement.GetProperty("CharacterVitals").GetProperty("GuardianForces").EnumerateArray().ToArray();
        JsonSerializerOptions options = new() { Converters = { new JsonStringEnumConverter(), new ImmutableBytesJsonConverter() } };
        using MemoryStream input = new(source);
        GameState pending = SnapshotStorage.Read(input, options);
        NativeCharacterVitals incomplete = Assert.IsType<NativeCharacterVitals>(pending.CharacterVitals);
        incomplete.Validate();
        Assert.Equal(ushort.MaxValue, incomplete.LegacyGuardianForceRows);
        Assert.Equal(ushort.MaxValue, incomplete.LegacyGuardianForceFullLearnedBanks);
        using MemoryStream payload = new();
        SnapshotStorage.WritePayload(payload, pending, options);
        payload.Position = 0;
        GameState roundTrip = SnapshotStorage.Read(payload, options);
        Assert.Equal(ushort.MaxValue, roundTrip.CharacterVitals!.LegacyGuardianForceFullLearnedBanks);

        using GameAssets assets = new(TestResources.GameDirectory);
        NativeCharacterVitals installed = assets.ReadNewGameCharacterVitals();
        GameState hydrated = NativeCharacterInitialization.RestoreLegacyGuardianForceDefinitions(roundTrip, installed);
        NativeCharacterVitals restored = Assert.IsType<NativeCharacterVitals>(hydrated.CharacterVitals);
        NativeCharacterVitals mirror = ReadMirror(hydrated);
        Assert.Null(restored.LegacyGuardianForceRows);
        Assert.Equal(0, restored.LegacyGuardianForceFullLearnedBanks);
        Assert.Null(mirror.LegacyGuardianForceRows);
        for (int id = 0; id < previous.Length; id++)
        {
            JsonElement row = previous[id];
            NativeGuardianForceVital actual = restored.GuardianForces[id];
            Assert.Equal(row.GetProperty("LearnedBank").Deserialize<NativeGuardianForceLearnedBank>(), actual.LearnedBank);
            Assert.Equal(row.GetProperty("Experience").GetUInt32(), actual.Experience);
            Assert.Equal(row.GetProperty("Flags").GetByte(), actual.Flags);
            Assert.Equal(row.GetProperty("HitPoints").GetUInt16(), actual.HitPoints);
            Assert.Equal(installed.GuardianForces[id].AbilityProgress.ToArray(), actual.AbilityProgress.ToArray());
            Assert.Equal(actual.LearnedBank, mirror.GuardianForces[id].LearnedBank);
        }

        NativeGuardianForceVital[] alternateRows = incomplete.GuardianForces.ToArray();
        ulong alternateLow = installed.GuardianForces[0].LearnedBank.Low ^ (1UL << 63);
        alternateRows[0] = alternateRows[0] with { LearnedBank = alternateRows[0].LearnedBank with { Low = alternateLow } };
        GameState alternate = pending with { CharacterVitals = incomplete with { GuardianForces = alternateRows } };
        GameState alternateRestored = NativeCharacterInitialization.RestoreLegacyGuardianForceDefinitions(alternate, installed);
        Assert.Equal(alternateLow, alternateRestored.CharacterVitals!.GuardianForces[0].LearnedBank.Low);
        Assert.Equal(source, File.ReadAllBytes(path));
    }

    [Fact]
    public void Historical_garden_playtime_uses_the_retained_exam_calls()
    {
        string path = TestResources.FixturePath("App.Tests.LegacyGuardianForceSnapshotTests.2");
        byte[] source = File.ReadAllBytes(path);
        using JsonDocument original = JsonDocument.Parse(source);
        Assert.False(original.RootElement.TryGetProperty("Playtime", out _));
        JsonElement clock = original.RootElement.GetProperty("ExamTimer");
        Assert.True(JsonElement.DeepEquals(clock, original.RootElement.GetProperty("EventState").GetProperty("ExamTimer")));
        long clockCalls = clock.GetProperty("ClockCalls").GetInt64();
        JsonSerializerOptions options = new() { Converters = { new JsonStringEnumConverter(), new ImmutableBytesJsonConverter() } };
        using MemoryStream input = new(source);
        GameState restored = SnapshotStorage.Read(input, options);
        Assert.Equal(clockCalls, restored.ExamTimer!.ClockCalls);
        Assert.Equal(clock.GetProperty("Alternatives")[0].GetProperty("Remaining").GetUInt16(), restored.ExamTimer.Alternatives[0].Remaining);
        Assert.Equal(NativePlaytimeState.FromColdProcess().AdvanceTo(clockCalls), restored.Playtime);
        Assert.Equal(source, File.ReadAllBytes(path));
    }

    private static NativeCharacterVitals ReadMirror(GameState state)
    {
        return state.EventState!.Value.GetProperty("CharacterVitals").Deserialize<NativeCharacterVitals>(new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } })!;
    }

    private static void AssertProgress(NativeCharacterVitals vitals, JsonElement historical)
    {
        Assert.Equal(historical.GetProperty("CombatParty").Deserialize<byte[]>(), vitals.CombatParty);
        JsonElement[] guardians = historical.GetProperty("GuardianForces").EnumerateArray().ToArray();
        for (int id = 0; id < guardians.Length; id++)
        {
            JsonElement old = guardians[id];
            NativeGuardianForceVital current = vitals.GuardianForces[id];
            Assert.Equal(old.GetProperty("LearnedAbilities").GetUInt64(), current.LearnedBank.High);
            Assert.Equal(old.GetProperty("Experience").GetUInt32(), current.Experience);
            Assert.Equal(old.GetProperty("Flags").GetByte(), current.Flags);
            Assert.Equal(old.GetProperty("HitPoints").GetUInt16(), current.HitPoints);
        }
    }
}
