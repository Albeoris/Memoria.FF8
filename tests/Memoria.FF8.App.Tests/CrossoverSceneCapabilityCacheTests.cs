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
    public void All_sixteen_guardians_magic_and_items_open_without_preflight_in_both_reactor_formations()
    {
        int arenaReads = 0;
        using CrossoverGuestStatusHostTests.Fixture first = new(guestCount: 1, additionalSpells: ["Fire"], additionalItems: ["Potion"], formationId: 308, allGuardians: true, beforeArenaCapture: Capture);
        using CrossoverGuestStatusHostTests.Fixture next = new(guestCount: 1, additionalSpells: ["Fire"], additionalItems: ["Potion"], formationId: 312, allGuardians: true, beforeArenaCapture: Capture);
        Assert.Equal(first.Host.Formation.LocationId, next.Host.Formation.LocationId);
        Assert.False(first.Host.Actors.Where(actor => actor.Actor.Slot >= 4).Select(actor => actor.Identity)
            .SequenceEqual(next.Host.Actors.Where(actor => actor.Actor.Slot >= 4).Select(actor => actor.Identity)));
        first.Ready(0);
        next.Ready(0);

        CrossoverEffectResourceCache cache = new();
        int reads = 0;
        using CrossoverGuestCapabilityPreparation work = new(TestResources.GameDirectory, () =>
        {
            Interlocked.Increment(ref reads);
            throw new InvalidOperationException("The ordinary menu must not open a preview archive.");
        });
        (Ff7BattleCommandOption[] cold, TimeSpan coldDuration) = ReadMenu(first);
        (Ff7BattleCommandOption[] changed, TimeSpan changedDuration) = ReadMenu(next);
        Assert.Equal(cold.Select(option => (option.Command, option.Argument)), changed.Select(option => (option.Command, option.Argument)));
        Assert.Equal(0, Volatile.Read(ref reads));
        Assert.Equal(0, arenaReads);
        output.WriteLine($"Ready 16/16 GF rows, Fire, Cure and Potion in {coldDuration.TotalMilliseconds:F2} ms for formation 308 and {changedDuration.TotalMilliseconds:F2} ms for formation 312 with changed enemies. No preview archive reads or arena captures.");

        void Capture()
        {
            arenaReads++;
            throw new InvalidOperationException("The ordinary menu must not capture the posed battle arena.");
        }

        (Ff7BattleCommandOption[] Options, TimeSpan Duration) ReadMenu(CrossoverGuestStatusHostTests.Fixture fixture)
        {
            CrossoverGuestHostActions guest = fixture.Providers[0];
            guest.EnableCapabilityPreparation(work, cache);
            long start = Stopwatch.GetTimestamp();
            Ff7BattleSession host = fixture.Host;
            Ff7Scene.BattleMenuGroup[] groups = Ff7Scene.ReadGuestBattleMenuGroups(host.PlayerMenuCommands(0), guest.ReadEquippedBattleCommands(), guest.HasOriginItems);
            Ff7BattleCommandOption[] guardians = Assert.Single(groups, group => group.Category == (Ff7BattleCommand.Magic, "GF") && group.OpensSubmenu).Options;
            Ff7BattleCommandOption[] spells = Assert.Single(groups, group => group.Category == (Ff7BattleCommand.Magic, "Magic") && group.OpensSubmenu).Options;
            Ff7BattleCommandOption[] items = Assert.Single(groups, group => group.Category == (Ff7BattleCommand.Item, "Item") && group.OpensSubmenu).Options;
            Ff7BattleCommandOption fire = Assert.Single(spells, option => option.Argument == fixture.Spell("Fire"));
            Ff7BattleCommandOption cure = Assert.Single(spells, option => option.Argument == fixture.Spell("Cure"));
            Ff7BattleCommandOption potion = Assert.Single(items, option => option.Argument == fixture.Item("Potion"));
            Ff7BattleCommandOption[] options = [.. guardians, fire, cure, potion];
            TimeSpan duration = Stopwatch.GetElapsedTime(start);

            Assert.Equal(16, guardians.Length);
            Assert.All(options, option =>
            {
                Assert.False(option.CapabilityPending, option.DisplayName);
                Assert.Null(option.UnsupportedReason);
                Assert.NotEqual((ushort)0, option.ValidTargets);
            });
            int enemy = host.Actors.First(actor => actor.Actor.Slot >= 4 && actor.Actor.HitPoints > 0).Actor.Slot;
            Assert.NotEqual(0, fire.ValidTargets & (1 << enemy));
            Assert.NotEqual(0, cure.ValidTargets & 1);
            Assert.NotEqual(0, potion.ValidTargets & 1);
            Assert.Null(host.GuestAbilityTargetUnsupportedReason(0, fire.Command, fire.Argument, enemy));
            Assert.Null(host.GuestAbilityTargetUnsupportedReason(0, cure.Command, cure.Argument, 0));
            Assert.Null(host.GuestAbilityTargetUnsupportedReason(0, potion.Command, potion.Argument, 0));

            work.SetInterest(new(0, options.Select(option => new CrossoverMenuChoice(option.Command, option.Argument)).ToImmutableHashSet(), null, 0));
            for (int callback = 0; callback <= host.Actors.Count + 1; callback++)
            {
                guest.PrepareCommandCapabilities();
            }
            Assert.Null(host.Action);
            Assert.Null(host.LastHit);
            Assert.Null(host.GuestDispatchPreparationSlot);
            Assert.Null(guest.Invocation);
            guest.StopCapabilityPreparation();
            return (options, duration);
        }
    }

    [Fact]
    public void Reactor_enemy_change_reuses_installed_effect_and_arena_inputs()
    {
        using CrossoverGuestStatusHostTests.Fixture first = new(guestCount: 1, formationId: 308);
        using CrossoverGuestStatusHostTests.Fixture changed = new(guestCount: 1, formationId: 312);
        using GameAssets originalSource = new(TestResources.GameDirectory);
        using GameAssets independentSource = new(TestResources.GameDirectory);
        CrossoverEffectResourceCache cache = new();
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

        output.WriteLine($"Ifrit catalog cold {coldLoad.TotalMilliseconds:F2} ms and shared lookup {reusedLoad.TotalMilliseconds:F2} ms. Shared actor {commonActor} ({firstModel.EncodedBytes} archive bytes) cold {coldActor.TotalMilliseconds:F2} ms and shared lookup {reusedActor.TotalMilliseconds:F2} ms.");
    }

    [Fact]
    public void Ordinary_target_menu_removes_an_untargetable_enemy_without_advancing_the_battle()
    {
        using CrossoverGuestStatusHostTests.Fixture fixture = new(guestCount: 1, additionalSpells: ["Fire"], additionalItems: ["Potion"], formationId: 308);
        fixture.Ready(0);
        CrossoverGuestHostActions provider = fixture.Providers[0];
        Ff7BattleSession host = fixture.Host;
        Ff7BattleSnapshot before = host.Capture();
        string sourceBefore = JsonSerializer.Serialize(provider.Capture());
        Ff7BattleActorState opponent = before.Actors.First(actor => actor.Actor.Slot >= 4 && (actor.Actor.Conditions & 8) != 0);
        int target = opponent.Actor.Slot;
        ushort fire = fixture.Spell("Fire");
        ushort potion = fixture.Item("Potion");
        Assert.NotEqual(0, ReadOption(Ff7BattleCommand.Magic, fire).ValidTargets & 1 << target);
        ushort originalPotionTargets = ReadOption(Ff7BattleCommand.Item, potion).ValidTargets;
        Assert.NotEqual(0, originalPotionTargets & 1);

        Ff7BattleSnapshot changed = before with { Actors = before.Actors.Select(actor => actor.Actor.Slot == target ? actor with { Actor = actor.Actor with { Conditions = actor.Actor.Conditions & ~8u } } : actor).ToArray() };
        typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, changed);

        Ff7BattleCommandOption currentFire = ReadOption(Ff7BattleCommand.Magic, fire);
        Assert.Equal(0, currentFire.ValidTargets & 1 << target);
        Assert.NotEqual((ushort)0, currentFire.ValidTargets);
        Assert.False(currentFire.CapabilityPending);
        Assert.NotNull(host.GuestAbilityTargetUnsupportedReason(0, Ff7BattleCommand.Magic, fire, target));
        Assert.Equal((ushort)(originalPotionTargets & ~(1 << target)), ReadOption(Ff7BattleCommand.Item, potion).ValidTargets);
        Assert.Equal(JsonSerializer.Serialize(changed), JsonSerializer.Serialize(host.Capture()));
        Assert.Equal(sourceBefore, JsonSerializer.Serialize(provider.Capture()));
        Assert.Null(host.Action);
        Assert.Null(provider.Invocation);

        Ff7BattleCommandOption ReadOption(Ff7BattleCommand command, ushort ability) => Assert.Single(host.PlayerMenuCommands(0), option => option.Command == command && option.Argument == ability);
    }
}
