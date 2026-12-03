using System.Reflection;
using System.Runtime.CompilerServices;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7EncounterSettingsTests
{
    [Fact]
    public void CombatPageExposesOnlyAtbAndSavedEncounterPolicies()
    {
        MenuController menu = new(() => new MenuData());
        menu.ConnectPreferences(() => new UiPreferences(), _ => { });
        Ff7Scene.RegisterPlayerCombatSettings(menu);
        menu.Open("config-combat");
        Assert.Equal(new[] { "Battle ATB mode", "Battle policy", "Random encounters" }, menu.Entries.Select(entry => entry.Id));
    }

    [Fact]
    public void PolicyDisplayReadsRestoredProgressWithoutWritingSharedDefaults()
    {
        UiPreferences defaults = new() { RandomEncounters = true, BattlePolicy = "NewGameFullCombat", WorldMovementSpeedPercent = 180 };
        Ff7Progress saved = new() { InitialKernelData = [], Characters = [], Party = [], Inventory = [], Materia = [], FullCombatEnabled = false, RandomEncountersEnabled = false };
        Ff7Scene scene = CreateScene(defaults, saved, out Ff7Session session, out Func<int> writes);
        Assert.False(scene.PresentationPreferences.RandomEncounters);
        Assert.Equal("ResearchInstantVictory", scene.PresentationPreferences.BattlePolicy);
        Assert.Equal(180, scene.PresentationPreferences.WorldMovementSpeedPercent);
        Assert.Same(saved, session.Progress);
        Assert.True(defaults.RandomEncounters);
        Assert.Equal("NewGameFullCombat", defaults.BattlePolicy);
        Assert.Equal(0, writes());
    }

    [Fact]
    public void MenuActionsChangeOnlyTheSelectedSavedPolicyAndAcceptBothDirections()
    {
        Ff7Progress saved = new() { InitialKernelData = [], Characters = [], Party = [], Inventory = [], Materia = [], FullCombatEnabled = true, RandomEncountersEnabled = true, Gil = 1234 };
        Ff7Scene scene = CreateScene(new UiPreferences(), saved, out Ff7Session session, out Func<int> writes);
        Apply(scene, new("config", "Random encounters", Value: "Off"));
        Assert.Equal(saved with { RandomEncountersEnabled = false }, session.Progress);
        Apply(scene, new("config", "Battle policy", Value: "Instant victory"));
        Assert.Equal(saved with { RandomEncountersEnabled = false, FullCombatEnabled = false }, session.Progress);
        Assert.False(scene.PresentationPreferences.RandomEncounters);
        Assert.Equal("Instant victory", scene.PresentationPreferences.BattlePolicyLabel);
        Apply(scene, new("config", "Random encounters", Value: "On"));
        Apply(scene, new("config", "Battle policy", Value: "Full combat"));
        Assert.Equal(saved, session.Progress);
        Assert.Equal(0, writes());
    }

    [Fact]
    public void RepeatedPresentationReadsReuseTheProjectionAndReflectCurrentSessionSettings()
    {
        UiPreferences source = new() { FieldFps = 120, WorldFps = 120, AtbMode = BattleAtbMode.Normal };
        Ff7Progress saved = new() { InitialKernelData = [], Characters = [], Party = [], Inventory = [], Materia = [], FullCombatEnabled = false, RandomEncountersEnabled = false };
        Ff7Scene scene = CreateScene(source, saved, out Ff7Session session, out Func<int> writes);
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        FieldInfo envelope = typeof(Ff7Scene).GetField("envelope", privateInstance)!;
        FieldInfo provider = typeof(Ff7Scene).GetField("dialoguePreferences", privateInstance)!;
        FieldInfo retainedMode = typeof(Ff7Scene).GetField("retainedBattleAtbMode", privateInstance)!;
        envelope.SetValue(scene, new CombinedSessionSave { TurnBasedBattle = true });
        UiPreferences initial = scene.PresentationPreferences;
        Assert.Equal(BattleAtbMode.TurnBased, initial.AtbMode);
        Assert.Equal("ResearchInstantVictory", initial.BattlePolicy);
        Assert.False(initial.RandomEncounters);
        bool stable = true;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int draw = 0; draw < 512; draw++)
        {
            stable &= ReferenceEquals(initial, scene.PresentationPreferences);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(stable);
        Assert.Equal(0L, bytes);

        Apply(scene, new("config", "Random encounters", Value: "On"));
        Assert.True(scene.PresentationPreferences.RandomEncounters);
        Assert.False(initial.RandomEncounters);
        retainedMode.SetValue(scene, BattleAtbMode.TurnBased);
        envelope.SetValue(scene, new CombinedSessionSave { TurnBasedBattle = false });
        Assert.Equal(BattleAtbMode.Normal, scene.PresentationPreferences.AtbMode);
        envelope.SetValue(scene, new CombinedSessionSave());
        Assert.Equal(BattleAtbMode.TurnBased, scene.PresentationPreferences.AtbMode);

        UiPreferences replacement = source with { FieldFps = 60, WorldFps = 90, BattlePolicy = "NewGameFullCombat", RandomEncounters = true };
        provider.SetValue(scene, (Func<UiPreferences>)(() => replacement));
        Assert.Equal(60, scene.PresentationPreferences.FieldFps);
        Assert.Equal(90, scene.PresentationPreferences.WorldFps);
        Assert.Equal("ResearchInstantVictory", scene.PresentationPreferences.BattlePolicy);
        PropertyInfo activeSession = typeof(Ff7Scene).GetProperty(nameof(Ff7Scene.Session))!;
        activeSession.SetValue(scene, null);
        Assert.Equal("NewGameFullCombat", scene.PresentationPreferences.BattlePolicy);
        retainedMode.SetValue(scene, null);
        Assert.Same(replacement, scene.PresentationPreferences);
        activeSession.SetValue(scene, session);
        Assert.Equal("ResearchInstantVictory", scene.PresentationPreferences.BattlePolicy);
        Assert.Equal(0, writes());
    }

    private static void Apply(Ff7Scene scene, MenuAction action)
    {
        typeof(Ff7Scene).GetMethod("ApplyPlayerMenuAction", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(scene, [action]);
    }

    private static Ff7Scene CreateScene(UiPreferences preferences, Ff7Progress progress, out Ff7Session session, out Func<int> writes)
    {
        Ff7Scene scene = (Ff7Scene)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Scene));
        session = (Ff7Session)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Session));
        typeof(Ff7Session).GetProperty(nameof(Ff7Session.Progress))!.SetValue(session, progress);
        typeof(Ff7Scene).GetProperty(nameof(Ff7Scene.Session))!.SetValue(scene, session);
        typeof(Ff7Scene).GetField("envelope", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(scene, new CombinedSessionSave());
        typeof(Ff7Scene).GetField("dialoguePreferences", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(scene, (Func<UiPreferences>)(() => preferences));
        int count = 0;
        typeof(Ff7Scene).GetField("setDialoguePreferences", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(scene, (Action<UiPreferences>)(_ => count++));
        writes = () => count;
        return scene;
    }
}
