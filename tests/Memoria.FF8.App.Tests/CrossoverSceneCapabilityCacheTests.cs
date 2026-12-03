using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverSceneCapabilityCacheTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Original_menu_checks_follow_equivalent_formations_without_authorizing_dispatch()
    {
        using CrossoverGuestStatusHostTests.Fixture first = new(guestCount: 1, additionalSpells: ["Fire"], additionalItems: ["Potion"], guardianName: "Ifrit");
        using CrossoverGuestStatusHostTests.Fixture equivalent = new(guestCount: 1, additionalSpells: ["Fire"], additionalItems: ["Potion"], guardianName: "Ifrit", equivalentFormationId: 304);
        using CrossoverGuestCapabilityPreparation firstWork = new(TestResources.GameDirectory);
        using CrossoverGuestCapabilityPreparation equivalentWork = new(TestResources.GameDirectory);
        CrossoverGuestMenuCapabilityCache cache = new();
        CrossoverGuestHostActions preparation = first.Providers[0];
        CrossoverGuestHostActions reused = equivalent.Providers[0];
        preparation.EnableCapabilityPreparation(firstWork, cache);
        reused.EnableCapabilityPreparation(equivalentWork, cache);
        first.Ready(0);
        equivalent.Ready(0);
        Assert.NotEqual(first.Host.Formation.FormationId, equivalent.Host.Formation.FormationId);
        Assert.Equal(first.Host.Formation.LocationId, equivalent.Host.Formation.LocationId);
        ushort fire = first.Spell("Fire");
        foreach ((Ff7BattleCommand command, ushort ability, int target) in new (Ff7BattleCommand, ushort, int)[]
        {
            (Ff7BattleCommand.Magic, fire, 4),
            (Ff7BattleCommand.Magic, first.Guardian("Ifrit"), 4),
            (Ff7BattleCommand.Item, first.Item("Potion"), 0)
        })
        {
            Assert.True(first.Host.IsGuestTargetCapabilityPending(0, command, ability, target));
            Assert.True(equivalent.Host.IsGuestTargetCapabilityPending(0, command, ability, target));
            firstWork.SetInterest(new(0, null, new(command, ability), checked((ushort)(1 << target))));
            first.Host.PrioritizeGuestTargetCapability(0, command, ability, target);
            Stopwatch timer = Stopwatch.StartNew();
            while (first.Host.IsGuestTargetCapabilityPending(0, command, ability, target) && timer.Elapsed < TimeSpan.FromSeconds(30))
            {
                preparation.PrepareCommandCapabilities();
                await Task.Delay(1, TestContext.Current.CancellationToken);
            }
            Assert.Null(first.Host.GuestAbilityTargetUnsupportedReason(0, command, ability, target));
            Assert.Null(equivalent.Host.GuestAbilityTargetUnsupportedReason(0, command, ability, target));
        }

        using CrossoverGuestStatusHostTests.Fixture changed = new(guestCount: 1, additionalSpells: ["Fire"], additionalItems: ["Potion"], guardianName: "Ifrit");
        using CrossoverGuestCapabilityPreparation changedWork = new(TestResources.GameDirectory);
        changed.Ready(0);
        Ff7BattleSnapshot before = changed.Host.Capture();
        Ff7BattleSnapshot withChangedParticipant = before with { Actors = before.Actors.Select(actor => actor.Actor.Slot == 1 ? actor with { Actor = actor.Actor with { Statuses = actor.Actor.Statuses | 0x800 } } : actor).ToArray() };
        typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(changed.Host, withChangedParticipant);
        changed.Providers[0].EnableCapabilityPreparation(changedWork, cache);
        Assert.True(changed.Host.IsGuestTargetCapabilityPending(0, Ff7BattleCommand.Magic, fire, 4));

        Assert.True(equivalent.Host.TrySubmitConfirmedGuestMagic(0, fire, 1 << 4, false, out string? refusal), refusal);
        for (int tick = 0; tick < 16 && equivalent.Host.GuestDispatchPreparationSlot is null; tick++)
        {
            equivalent.Host.Advance(waitForCommand: true);
        }
        Assert.Equal(0, equivalent.Host.GuestDispatchPreparationSlot);
        Assert.Null(equivalent.Host.Action);
        Assert.Null(equivalent.Host.LastHit);
        reused.StopDispatchPreparation();
    }

    [Fact]
    public async Task All_sixteen_guardians_open_immediately_in_the_next_equivalent_battle()
    {
        using CrossoverGuestStatusHostTests.Fixture first = new(guestCount: 1, allGuardians: true);
        using CrossoverGuestStatusHostTests.Fixture next = new(guestCount: 1, equivalentFormationId: 304, allGuardians: true);
        first.Ready(0);
        next.Ready(0);
        Assert.NotEqual(first.Host.Formation.FormationId, next.Host.Formation.FormationId);

        CrossoverGuestMenuCapabilityCache cache = new();
        using CrossoverGuestCapabilityPreparation work = new(TestResources.GameDirectory);
        CrossoverGuestHostActions coldGuest = first.Providers[0];
        CrossoverGuestHostActions warmGuest = next.Providers[0];
        coldGuest.EnableCapabilityPreparation(work, cache);
        warmGuest.EnableCapabilityPreparation(work, cache);

        Stopwatch timer = Stopwatch.StartNew();
        Ff7BattleCommandOption[] cold = ReadGuardianMenu(first.Host, coldGuest);
        Assert.Equal(16, cold.Length);
        Assert.All(cold, option => Assert.True(option.CapabilityPending, option.DisplayName));
        work.SetInterest(new(0, cold.Select(option => new CrossoverMenuChoice(option.Command, option.Argument)).ToImmutableHashSet(), null, 0));
        while (cold.Any(option => option.CapabilityPending) && timer.Elapsed < TimeSpan.FromMinutes(6))
        {
            coldGuest.PrepareCommandCapabilities();
            await Task.Delay(1, TestContext.Current.CancellationToken);
            cold = ReadGuardianMenu(first.Host, coldGuest);
        }
        TimeSpan coldDuration = timer.Elapsed;
        coldGuest.StopCapabilityPreparation();

        timer.Restart();
        Ff7BattleCommandOption[] warm = ReadGuardianMenu(next.Host, warmGuest);
        TimeSpan warmDuration = timer.Elapsed;
        Assert.Equal(16, warm.Length);
        Assert.Equal(cold.Select(option => option.Argument), warm.Select(option => option.Argument));
        foreach (Ff7BattleCommandOption option in cold.Concat(warm))
        {
            Assert.False(option.CapabilityPending, option.DisplayName);
            Assert.Null(option.UnsupportedReason);
            Assert.NotEqual((ushort)0, option.ValidTargets);
        }
        Assert.Null(first.Host.Action);
        Assert.Null(next.Host.Action);
        Assert.Null(first.Host.GuestDispatchPreparationSlot);
        Assert.Null(next.Host.GuestDispatchPreparationSlot);
        output.WriteLine($"All 16 GF menu rows ready in cold encounter after {coldDuration.TotalSeconds:F2} s and on the first read in equivalent encounter in {warmDuration.TotalMilliseconds:F2} ms.");

        static Ff7BattleCommandOption[] ReadGuardianMenu(Ff7BattleSession host, CrossoverGuestHostActions guest)
        {
            return Assert.Single(Ff7Scene.ReadGuestBattleMenuGroups(host.PlayerMenuCommands(0), guest.ReadEquippedBattleCommands(), guest.HasOriginItems),
                group => group.Category == (Ff7BattleCommand.Magic, "GF") && group.OpensSubmenu).Options;
        }

    }

    [Fact]
    public async Task Reactor_enemy_change_reuses_installed_effect_and_arena_inputs_but_rechecks_menu_geometry()
    {
        using CrossoverGuestStatusHostTests.Fixture first = new(guestCount: 1, guardianName: "Ifrit", formationId: 308);
        using CrossoverGuestStatusHostTests.Fixture changed = new(guestCount: 1, guardianName: "Ifrit", formationId: 312);
        using GameAssets originalSource = new(TestResources.GameDirectory);
        using GameAssets independentSource = new(TestResources.GameDirectory);
        CrossoverGuestMenuCapabilityCache cache = new();
        long started = Stopwatch.GetTimestamp();
        var materialized = cache.ReadEffectCatalog(originalSource, 201);
        TimeSpan coldLoad = Stopwatch.GetElapsedTime(started);
        started = Stopwatch.GetTimestamp();
        var reused = cache.ReadEffectCatalog(independentSource, 201);
        TimeSpan reusedLoad = Stopwatch.GetElapsedTime(started);
        Assert.True(materialized == reused);
        Assert.NotEmpty(materialized);
        Assert.Equal(first.Host.Formation.LocationId, changed.Host.Formation.LocationId);
        Assert.False(first.Host.Actors.Where(actor => actor.Actor.Slot >= 4).Select(actor => actor.Identity)
            .SequenceEqual(changed.Host.Actors.Where(actor => actor.Actor.Slot >= 4).Select(actor => actor.Identity)));

        Ff7Installation installation = Ff7Installation.Discover(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        Ff7BattleRenderer.ArenaResourceCache stages = new(archive);
        Ff7BattleRenderer firstArena = Ff7BattleRenderer.ForArena(stages, first.Host.Formation.LocationId);
        Ff7BattleRenderer secondArena = Ff7BattleRenderer.ForArena(stages, changed.Host.Formation.LocationId);
        Assert.Same(firstArena.CaptureArenaGeometry(), secondArena.CaptureArenaGeometry());

        string commonActor = Assert.Single(first.Host.Actors.Where(actor => actor.Actor.Slot >= 4).Select(actor => first.Host.ActorModelPrefix(actor.Actor.Slot))
            .Intersect(changed.Host.Actors.Where(actor => actor.Actor.Slot >= 4).Select(actor => changed.Host.ActorModelPrefix(actor.Actor.Slot))));
        started = Stopwatch.GetTimestamp();
        Ff7BattleRenderer.ActorModelResources firstModel = stages.GetActor(commonActor);
        TimeSpan coldActor = Stopwatch.GetElapsedTime(started);
        started = Stopwatch.GetTimestamp();
        Ff7BattleRenderer.ActorModelResources secondModel = stages.GetActor(commonActor);
        TimeSpan reusedActor = Stopwatch.GetElapsedTime(started);
        Assert.Same(firstModel, secondModel);
        Assert.Equal(firstArena.GetClipFrameCount(commonActor, 0), secondArena.GetClipFrameCount(commonActor, 0));

        using CrossoverGuestCapabilityPreparation work = new(TestResources.GameDirectory);
        CrossoverGuestHostActions preparation = first.Providers[0];
        CrossoverGuestHostActions replacement = changed.Providers[0];
        preparation.EnableCapabilityPreparation(work, cache);
        replacement.EnableCapabilityPreparation(work, cache);
        first.Ready(0);
        changed.Ready(0);
        ushort ifrit = first.Guardian("Ifrit");
        CrossoverMenuChoice choice = new(Ff7BattleCommand.Magic, ifrit);
        TimeSpan firstProbe = await PrepareMenuChoice(first.Host, preparation, work, choice, 4);
        preparation.StopCapabilityPreparation();
        Assert.True(changed.Host.IsGuestTargetCapabilityPending(0, choice.Command, choice.Argument, 4));
        TimeSpan changedProbe = await PrepareMenuChoice(changed.Host, replacement, work, choice, 4);
        replacement.StopCapabilityPreparation();
        output.WriteLine($"Ifrit catalog cold {coldLoad.TotalMilliseconds:F2} ms and shared lookup {reusedLoad.TotalMilliseconds:F2} ms. Shared actor {commonActor} ({firstModel.EncodedBytes} archive bytes) cold {coldActor.TotalMilliseconds:F2} ms and shared lookup {reusedActor.TotalMilliseconds:F2} ms. Encounter 308 preview {firstProbe.TotalMilliseconds:F2} ms and encounter 312 geometry recheck {changedProbe.TotalMilliseconds:F2} ms.");
    }

    private static async Task<TimeSpan> PrepareMenuChoice(Ff7BattleSession host, CrossoverGuestHostActions provider, CrossoverGuestCapabilityPreparation work, CrossoverMenuChoice choice, int target)
    {
        work.SetInterest(new(0, null, choice, checked((ushort)(1 << target))));
        host.PrioritizeGuestTargetCapability(0, choice.Command, choice.Argument, target);
        Stopwatch timer = Stopwatch.StartNew();
        while (host.IsGuestTargetCapabilityPending(0, choice.Command, choice.Argument, target) && timer.Elapsed < TimeSpan.FromSeconds(30))
        {
            provider.PrepareCommandCapabilities();
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
        Assert.Null(host.GuestAbilityTargetUnsupportedReason(0, choice.Command, choice.Argument, target));
        return timer.Elapsed;
    }

    [Fact]
    public void A_nontarget_scene_participant_change_invalidates_cached_refusal_and_menu_identity_without_advancing_combat()
    {
        using CrossoverGuestStatusHostTests.Fixture fixture = new(guardianName: "Carbuncle");
        CrossoverGuestHostActions provider = fixture.Providers[0];
        ushort guardian = fixture.Guardian("Carbuncle");
        const string previousRefusal = "Controlled prior scene capacity refusal.";
        const string currentRefusal = "Controlled changed scene capability result.";
        MethodInfo actionMethod = typeof(CrossoverGuestHostActions).GetMethod("NativeAbility", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo targetMaskMethod = typeof(CrossoverGuestHostActions).GetMethod("AbilityTargetMask", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo participantsMethod = typeof(CrossoverGuestHostActions).GetMethod("ReadSceneParticipants", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object originalAction = actionMethod.Invoke(provider, [guardian])!;
        ushort allyTargets = (ushort)targetMaskMethod.Invoke(provider, [originalAction, 0])!;
        Assert.Equal((ushort)3, allyTargets);
        int[] previousParticipants = ((IEnumerable<int>)participantsMethod.Invoke(provider, null)!).ToArray();
        IDictionary cache = (IDictionary)typeof(CrossoverGuestHostActions).GetField("abilityCapabilities", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(provider)!;
        MethodInfo keyMethod = typeof(CrossoverGuestHostActions).GetMethod("AbilityCapabilityKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object oldKey = keyMethod.Invoke(provider, [guardian, 0, allyTargets])!;
        cache.Add(oldKey, previousRefusal);
        Assert.Equal(previousRefusal, provider.AbilityTargetUnsupportedReason(guardian, 0));
        object previousMenu = provider.CommandMenuState;
        Assert.Same(previousMenu, provider.CommandMenuState);
        Ff7BattleSnapshot before = fixture.Host.Capture();
        string sourceBefore = JsonSerializer.Serialize(provider.Capture());
        Ff7BattleActorState opponent = before.Actors.First(actor => actor.Actor.Slot >= 4 && (actor.Actor.Conditions & 8) != 0);
        Assert.Equal(0, allyTargets & 1 << opponent.Actor.Slot);
        Ff7BattleSnapshot changed = before with { Actors = before.Actors.Select(actor => actor.Actor.Slot == opponent.Actor.Slot ? actor with { Actor = actor.Actor with { Conditions = actor.Actor.Conditions & ~8u } } : actor).ToArray() };
        typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fixture.Host, changed);

        object newKey = keyMethod.Invoke(provider, [guardian, 0, allyTargets])!;

        Assert.Equal(originalAction, actionMethod.Invoke(provider, [guardian]));
        Assert.Equal(allyTargets, (ushort)targetMaskMethod.Invoke(provider, [originalAction, 0])!);
        Assert.Equal(previousParticipants.Where(slot => slot != opponent.Actor.Slot), (IEnumerable<int>)participantsMethod.Invoke(provider, null)!);
        Assert.Equal(before.Actors.Single(actor => actor.Actor.Slot == 0).Actor, fixture.Host.Actors.Single(actor => actor.Actor.Slot == 0).Actor);
        Assert.NotEqual(oldKey, newKey);
        Assert.False(cache.Contains(newKey));
        Assert.Equal(previousRefusal, cache[oldKey]);
        object currentMenu = provider.CommandMenuState;
        Assert.NotSame(previousMenu, currentMenu);
        Assert.Same(currentMenu, provider.CommandMenuState);
        //Controlled cache entries exercise normal lookup without replaying an entire original effect.
        cache.Add(newKey, currentRefusal);
        Assert.Equal(currentRefusal, provider.AbilityTargetUnsupportedReason(guardian, 0));
        Assert.Equal(JsonSerializer.Serialize(changed), JsonSerializer.Serialize(fixture.Host.Capture()));
        Assert.Equal(sourceBefore, JsonSerializer.Serialize(provider.Capture()));
        Assert.Null(fixture.Host.Action);
        Assert.Null(provider.Invocation);
    }
}
