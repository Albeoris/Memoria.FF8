using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class CharacterVitalsCheckpointPublicationTests
{
    [Fact]
    public void EquivalentPublicationPreservesBothCheckpointOwnersAndDefensiveVitalsCopy()
    {
        GameSession session = Session();
        JsonElement current = session.State.EventState!.Value;
        JsonElement departing = session.State.DepartingFieldState!.Value;
        NativeCharacterVitals incoming = session.CharacterVitals!.DeepCopy();
        session.SetCharacterVitals(incoming, updateFieldCheckpoints: true);
        Assert.True(current.Equals(session.State.EventState!.Value));
        Assert.True(departing.Equals(session.State.DepartingFieldState!.Value));
        incoming.Records[0] = incoming.Records[0] with { Status = 1 };
        Assert.Equal(0, session.CharacterVitals!.Records[0].Status);
    }

    [Theory]
    [InlineData("hp")]
    [InlineData("status")]
    [InlineData("stock")]
    [InlineData("junction")]
    [InlineData("guardian")]
    public void ChangedValuesReachBothFieldCheckpointConsumers(string change)
    {
        GameSession session = Session();
        NativeCharacterVitals next = session.CharacterVitals!.DeepCopy();
        switch (change)
        {
            case "hp":
                next = next.WithSavedHitPoints(0, 7);
                break;
            case "status":
                next.Records[0] = next.Records[0] with { Status = 1 };
                break;
            case "stock":
                next = next.ChangeMagicStock(0, 1, 5, MagicOperationReason.ScriptReward, out _);
                break;
            case "junction":
                next.Records[0] = next.Records[0] with { Junction = next.Records[0].Junction with { Commands = 2 } };
                break;
            case "guardian":
                next.GuardianForces[0] = next.GuardianForces[0] with { HitPoints = 7 };
                break;
        }
        JsonElement current = session.State.EventState!.Value;
        JsonElement departing = session.State.DepartingFieldState!.Value;
        GameState before = session.State;
        session.SetCharacterVitals(next, updateFieldCheckpoints: true);
        Assert.False(current.Equals(session.State.EventState!.Value));
        Assert.False(departing.Equals(session.State.DepartingFieldState!.Value));
        AssertVitals(session.CharacterVitals!, session.State.EventState.Value);
        AssertVitals(session.CharacterVitals!, session.State.DepartingFieldState.Value);
        Assert.True(JsonElement.DeepEquals(current.GetProperty("Unrelated"), session.State.EventState.Value.GetProperty("Unrelated")));
        Assert.True(JsonElement.DeepEquals(departing.GetProperty("Unrelated"), session.State.DepartingFieldState.Value.GetProperty("Unrelated")));
        Assert.Equal(before.CrtRandom, session.State.CrtRandom);
        Assert.Equal(before.MenuRandom, session.State.MenuRandom);
        Assert.Equal(before.EventRandom, session.State.EventRandom);
    }

    [Fact]
    public void ReviewedGuardianApplyReusesOnlyTheAlreadyMatchingCheckpoint()
    {
        GameSession session = Session();
        var templates = session.CharacterVitals!.ResolveGuardianForceTemplates().SetItem(0, [new(100, true, 10)]);
        GuardianForceAbilityApplyPreview preview = session.PreviewGuardianForceAbilities(templates);
        session.SetEventState(Checkpoint(preview.Vitals, "current"));
        JsonElement current = session.State.EventState!.Value;
        JsonElement departing = session.State.DepartingFieldState!.Value;
        GuardianForceAbilityPreparedApply prepared = session.PrepareGuardianForceAbilities(preview);
        Assert.True(current.Equals(prepared.State.EventState!.Value));
        Assert.False(departing.Equals(prepared.State.DepartingFieldState!.Value));
        Assert.True(departing.Equals(session.State.DepartingFieldState!.Value));
        session.CommitPreparedGuardianForceAbilities(prepared);
        Assert.True(session.CharacterVitals!.GuardianForces[0].HasLearnedAbility(100));
        AssertVitals(session.CharacterVitals, session.State.EventState!.Value);
        AssertVitals(session.CharacterVitals, session.State.DepartingFieldState!.Value);
    }

    [Fact]
    public void CompatibilityNormalizationReusesOnlyTheAlreadyMatchingCheckpoint()
    {
        NativeCharacterVitals source = MagicSystemFixture.Create();
        source.Records[0] = source.Records[0] with { Junction = source.Records[0].Junction with { Abilities = 78 } };
        NativeCharacterVitals expected = source.DeepCopy();
        expected.Records[0] = expected.Records[0] with { Junction = expected.Records[0].Junction with { Abilities = 0 } };
        JsonElement current = Checkpoint(expected, "current");
        JsonElement departing = Checkpoint(source, "departing");
        GameSession session = new(new GameState { Scene = SceneKind.Field, CharacterVitals = source, EventState = current, DepartingFieldState = departing });
        Assert.Equal(0u, session.CharacterVitals!.Records[0].Junction.Abilities);
        Assert.True(current.Equals(session.State.EventState!.Value));
        Assert.False(departing.Equals(session.State.DepartingFieldState!.Value));
        AssertVitals(session.CharacterVitals, session.State.EventState.Value);
        AssertVitals(session.CharacterVitals, session.State.DepartingFieldState.Value);
    }

    [Fact]
    public void PublicationDoesNotCreateAbsentCheckpointOrChildOwners()
    {
        GameSession session = new(new GameState { Scene = SceneKind.Field, CharacterVitals = MagicSystemFixture.Create(), CrtRandom = NativeCrtRandomState.FromColdProcess(), MenuRandom = NativeMenuRandomState.FromColdProcess(), EventRandom = NativeEventRandomState.FromColdProcess() });
        JsonElement current = JsonSerializer.SerializeToElement(new { Unrelated = new[] { 3, 1, 2 } });
        session.SetEventState(current);
        current = session.State.EventState!.Value;
        session.SetCharacterVitals(session.CharacterVitals!.DeepCopy(), updateFieldCheckpoints: true);
        Assert.True(current.Equals(session.State.EventState!.Value));
        Assert.False(session.State.EventState.Value.TryGetProperty("CharacterVitals", out _));
        Assert.Null(session.State.DepartingFieldState);
    }

    private static GameSession Session()
    {
        GameSession session = new(new GameState { Scene = SceneKind.Field, CharacterVitals = MagicSystemFixture.Create(), CrtRandom = NativeCrtRandomState.FromColdProcess(), MenuRandom = NativeMenuRandomState.FromColdProcess(), EventRandom = NativeEventRandomState.FromColdProcess() });
        session.SetEventState(Checkpoint(session.CharacterVitals!, "current"));
        session.SetDepartingFieldState(Checkpoint(session.CharacterVitals!, "departing"));
        return session;
    }

    private static JsonElement Checkpoint(NativeCharacterVitals vitals, string marker)
    {
        return JsonSerializer.SerializeToElement(new { CharacterVitals = vitals, Unrelated = new { Marker = marker, Ordered = new[] { 3, 1, 2 }, Payload = new string('x', 8192) } });
    }

    private static void AssertVitals(NativeCharacterVitals expected, JsonElement checkpoint)
    {
        NativeCharacterVitals restored = checkpoint.GetProperty("CharacterVitals").Deserialize<NativeCharacterVitals>()!;
        restored.Validate();
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(expected), JsonSerializer.SerializeToElement(restored)));
    }
}
