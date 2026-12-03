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
