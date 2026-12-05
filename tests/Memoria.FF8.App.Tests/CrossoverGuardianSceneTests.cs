using System.Reflection;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Tests;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverGuardianSceneTests(ITestOutputHelper output)
{
    [Fact]
    public void Pandemona_completes_in_the_mixed_battle_scene()
    {
        Run("Pandemona", "App.Tests.CrossoverPandemona.Scene", scriptedEncounter: false);
    }

    [Fact]
    public void Eden_completes_in_the_mixed_battle_scene()
    {
        Run("Eden", "App.Tests.CrossoverEden.Scene", scriptedEncounter: true);
    }

    [Fact]
    public void Eden_completes_in_the_wide_classic_host_scene()
    {
        Run("Eden", "App.Tests.CrossoverEden.Scene", scriptedEncounter: true, wideHostPresentation: true);
    }

    private void Run(string name, string fixtureId, bool scriptedEncounter, bool wideHostPresentation = false)
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        string path = TestResources.FixturePath(fixtureId);
        using FileStream stream = File.OpenRead(path);
        CombinedSessionSave source = CombinedSessionCodec.Read(stream);
        if (wideHostPresentation)
        {
            source = source with { TurnBasedBattle = false };
        }
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(wideHostPresentation ? 768 : 320, wideHostPresentation ? 432 : 240);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException("The battle fixture does not play field movies."), source, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8Root!);
        scene.ConfigureCharacterIdentity(ff8Root!);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root!, TestResources.ArtifactDirectory);
        scene.Continue(source);
        TimeSpan elapsed = TimeSpan.FromSeconds(1d / 60);
        TimeSpan time = TimeSpan.Zero;
        Ff7Session session = scene.Session!;
        if (scriptedEncounter)
        {
            for (int tick = 0; tick < 30 && session.Battle is null; tick++)
            {
                Step();
            }
        }
        else
        {
            IReadOnlyList<PcFieldEncounterTable> tables = PcFieldEncounterTable.Read(session.Field.Container.GetSection(PcFieldSectionKind.Encounters).Span);
            ushort formation = tables[session.Host.Process.BattleTable == 0 ? 0 : 1].Standard.First(entry => entry.Frequency != 0).Formation;
            session.Host.StartEncounter(new(session.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(formation)), 0);
        }
        Ff7BattleSession battle = CrossoverGuestLifecycleMotionTests.EnterBattleScene(scene, Draw);
        output.WriteLine($"Field {source.Ff7!.FieldName}, saved tick {source.Ff7.Process!.Tick}, encounter tick {session.Host.Process.Tick}, formation {battle.Formation.FormationId}.");
        CrossoverMixedBattle? mixed = wideHostPresentation
            ? Assert.IsType<CrossoverMixedBattle>(typeof(Ff7Scene).GetField("mixedCombat", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene))
            : null;
        int originalVisualFrames = 0;
        bool sampledCompletedHostDraw = false;
        bool submitted = false;
        bool started = false;
        uint initialEnemyHp = battle.Actors.Where(actor => actor.Actor.Slot >= 4).Aggregate(0u, (sum, actor) => sum + actor.Actor.HitPoints);
        for (int tick = 0; tick < 8000; tick++)
        {
            if (!submitted && battle.ReadyPlayer is int slot)
            {
                Ff7BattleCommandOption? option = battle.Commands(slot).FirstOrDefault(candidate => candidate.DisplayName == name);
                if (option is { ValidTargets: > 0, UnsupportedReason: null, CapabilityPending: false })
                {
                    Assert.True(battle.Submit(slot, option.Command, option.Argument, option.ValidTargets));
                    submitted = true;
                }
                else if (option is null)
                {
                    battle.Submit(slot, Ff7BattleCommand.Defend, 0, (ushort)(1 << slot));
                }
            }

            Step();
            Draw();
            if (mixed is not null)
            {
                foreach (CrossoverGuestHostActions guest in mixed.Guests)
                {
                    Assert.True(guest.LastPresentationOmission is null, guest.LastPresentationOmission?.Reason);
                    if (guest.ActiveAbility?.Presentation.Effect is { Invoked: true, Graphics.OriginalEffect.RequestedEffect: 206 } effect && guest.EffectVisual is not null)
                    {
                        originalVisualFrames++;
                        if (!sampledCompletedHostDraw && effect.Overlay is { SceneReplaySources: { } sources, LastTextureSnapshots: { } snapshots } overlay)
                        {
                            foreach (var resolved in overlay.LastCommands)
                            {
                                if (resolved.Pass > 0 && resolved.DrawMode.TexturePixelSnapshot is int index && snapshots[index].SceneCopies is { } regions &&
                                    regions.Any(region => region.Capture.ReplaySourceId is long id && sources.TryGetValue(id, out var draw) &&
                                        draw.VisibleArea.Left < 0 && draw.CapturedWords is { } pixels && pixels.Any(word => word != 0)))
                                {
                                    sampledCompletedHostDraw = true;
                                    break;
                                }
                            }
                        }
                    }
                }
            }
            Assert.True(battle.GuestAbilityFailure is null, battle.GuestAbilityFailure?.Reason);
            started |= submitted && battle.Action?.GuestComposite is not null;
            if (started && battle.Action is null)
            {
                uint remainingHp = battle.Actors.Where(actor => actor.Actor.Slot >= 4).Aggregate(0u, (sum, actor) => sum + actor.Actor.HitPoints);
                Assert.True(remainingHp < initialEnemyHp);
                if (mixed is not null)
                {
                    Assert.True(originalVisualFrames > 0, "Eden's original effect must reach the host renderer.");
                    Assert.True(sampledCompletedHostDraw, "The native consumer must sample a nonblack captured host draw.");
                    Assert.All(mixed.Guests, guest =>
                    {
                        Assert.Null(guest.ActiveAbility);
                        Assert.Null(guest.EffectVisual);
                        Assert.Null(guest.LeasedCamera);
                    });
                }
                output.WriteLine($"{name} completed in formation {battle.Formation.FormationId} at battle tick {battle.Tick}. Enemy HP changed from {initialEnemyHp} to {remainingHp}.");
                return;
            }
        }
        Assert.Fail($"{name} did not complete. Submitted: {submitted}, started: {started}, battle tick: {battle.Tick}.");

        void Step()
        {
            if (!wideHostPresentation)
            {
                session.AdvanceTick(advanceClock: false);
                return;
            }
            device.Device.SetRenderTarget(target);
            time += elapsed;
            scene.Update(new GameTime(time, elapsed), default);
            Assert.Null(scene.Error);
        }

        void Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(batch, new Rectangle(0, 0, target.Width, target.Height));
            Assert.True(scene.Error is null, scene.Error);
        }
    }
}
