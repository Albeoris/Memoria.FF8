using System.Diagnostics;
using System.Reflection;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ButtonState = Microsoft.Xna.Framework.Input.ButtonState;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverGuestMenuPerformanceTests
{
    private const int Quezacotl = 65088;
    private const int Shiva = 65089;
    private const int Ifrit = 65090;

    private enum Stage
    {
        Field,
        Entry,
        Swirl,
        Intro,
        TeammateTurn,
        Menu,
        Ability,
        Targets,
        Dispatch,
        Preparation,
        Contact,
        Release,
        Done
    }

    [Theory]
    [InlineData(120, "Magic", 1)]
    [InlineData(120, "GF", Ifrit)]
    [InlineData(60, "Magic", 1)]
    [InlineData(60, "GF", Ifrit)]
    public void Cold_guest_menu_accepts_one_target_click_and_keeps_presenting(int fps, string category, int ability)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF7_GUEST_MENU_PERFORMANCE") == "1", "Requires the optional mixed-battle GPU performance fixture.");
        Run(fps, category, ability, TestResources.FixturePath("App.Tests.CrossoverGuestMenuPerformanceTests.1"), formation: 33);
    }

    [Fact]
    public void Equipped_guest_from_a_live_save_presents_Ifrit_at_120_fps_through_release()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF7_GUEST_MENU_PERFORMANCE") == "1", "Requires the optional mixed-battle GPU performance fixture.");
        Run(120, "GF", Ifrit, TestResources.FixturePath("App.Tests.CrossoverGuestMenuPerformanceTests.2"), formation: 308, expectedGuest: 1);
    }

    [Fact]
    public void Equipped_guest_from_a_live_save_presents_Shiva_at_120_fps_through_release()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF7_GUEST_MENU_PERFORMANCE") == "1", "Requires the optional mixed-battle GPU performance fixture.");
        Run(120, "GF", Shiva, TestResources.FixturePath("App.Tests.CrossoverGuestMenuPerformanceTests.2"), formation: 308, expectedGuest: 0);
    }

    [Fact]
    public void Equipped_guest_from_a_live_save_presents_Quezacotl_at_120_fps_through_release()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF7_GUEST_MENU_PERFORMANCE") == "1", "Requires the optional mixed-battle GPU performance fixture.");
        Run(120, "GF", Quezacotl, TestResources.FixturePath("App.Tests.CrossoverGuestMenuPerformanceTests.2"), formation: 308, expectedGuest: 0);
    }

    [Fact]
    public void Same_tick_guest_summon_presents_the_retained_exact_scene()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7), "Requires the original FFVII installation.");
        CombinedSessionSave saved = Assert.IsType<CombinedSessionSave>(CrossoverSaveAdapter.ReadEnvelope(TestResources.FixturePath("App.Tests.CrossoverGuestMenuPerformanceTests.2")));
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(640, 360);
        using Ff7Scene scene = new(device.Device, Ff7Installation.Discover(ff7!), "", new(50, 32000), null, saved, audioEnabled: false, isolatedSettingsDirectory: TestResources.ArtifactDirectory);
        string ff8 = TestResources.GameDirectory;
        Ff7ProfileTestResources.Configure(scene, ff8);
        scene.ConfigureCharacterIdentity(ff8);
        scene.ConfigureSharedDialogueDefaults(batch, ff8, TestResources.ArtifactDirectory);
        scene.Continue(saved);
        Ff7Session session = scene.Session!;
        session.Host.StartEncounter(new(session.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(308)), 0);
        Ff7BattleSession battle = CrossoverGuestLifecycleMotionTests.EnterBattleScene(scene, Draw);
        CrossoverMixedBattle mixed = Assert.IsType<CrossoverMixedBattle>(typeof(Ff7Scene).GetField("mixedCombat", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene));
        GpuTriangleRenderer triangles = Assert.IsType<GpuTriangleRenderer>(typeof(Ff7Scene).GetField("triangles", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene));
        bool submitted = false;
        for (int tick = 0; tick < 2400; tick++)
        {
            if (!submitted && battle.ReadyPlayer == 0 && battle.Commands(0).FirstOrDefault(option => option.Argument == Shiva) is { ValidTargets: > 0 } shiva)
            {
                submitted = battle.Submit(0, shiva.Command, shiva.Argument, shiva.ValidTargets);
            }
            session.AdvanceTick(advanceClock: false);
            if (mixed.ActiveGuest?.ActiveAbility?.Presentation is { InitialHostCamera: not null, Effect.Invoked: true })
            {
                long exactTick = battle.Tick;
                Draw();
                Color[] exactImage = GpuTestDevice.Read(triangles.Target);
                TimeSpan displayStep = TimeSpan.FromSeconds(1d / 120);
                scene.Update(new GameTime(displayStep, displayStep), default);
                Draw();
                Assert.Equal(exactTick, battle.Tick);
                Assert.True(scene.ReusedExactGuardianScene);
                Assert.Equal(exactImage, GpuTestDevice.Read(triangles.Target));
                Assert.Contains(GpuTestDevice.Read(target), pixel => pixel.R != 0 || pixel.G != 0 || pixel.B != 0);
                scene.InvalidateGraphicsPresentation();
                Draw();
                Assert.False(scene.ReusedExactGuardianScene);
                Draw();
                Assert.True(scene.ReusedExactGuardianScene);
                return;
            }
        }
        Assert.Fail("Shiva did not reach its live scene at a deterministic native tick.");

        void Draw()
        {
            device.Device.SetRenderTarget(target);
            device.Device.Clear(Color.Black);
            scene.Draw(batch, target.Bounds);
            Assert.Null(scene.Error);
        }
    }

    private static void Run(int fps, string category, int ability, string source, ushort formation, int? expectedGuest = null)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7), "Requires the original FFVII installation.");
        CombinedSessionSave saved = Assert.IsType<CombinedSessionSave>(CrossoverSaveAdapter.ReadEnvelope(source));
        string directory = TestResources.ArtifactFile($"guest-menu-{fps}-{ability}");
        Directory.CreateDirectory(directory);
        string? modsDirectory = expectedGuest is not null ? Directory.CreateDirectory(Path.Combine(directory, "mods")).FullName : null;
        const int width = 3440, height = 1440;
        bool synchronize = Environment.GetEnvironmentVariable("MEMORIA_FF7_GUEST_MENU_PRESENT_SYNC") == "1";
        bool borderless = Environment.GetEnvironmentVariable("MEMORIA_FF7_GUEST_MENU_BORDERLESS") == "1";
        new UiPreferences { WindowWidth = width, WindowHeight = height, FieldFps = fps, BattleFps = fps, VSync = synchronize, BorderlessWindow = borderless }.Save(new GlobalSettingsPaths(isolatedDirectory: directory).UiPreferencesPath);
        LaunchOptions options = new() { GameDirectory = TestResources.GameDirectory, Ff7GameDirectory = ff7, MediaToolsDirectory = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS"), ModsDirectory = modsDirectory, SettingsDirectory = directory, SavePath = Path.Combine(directory, "unused"), ControlDirectory = Path.Combine(directory, "control"), ControlExclusive = true, Width = width, Height = height, ResolutionSpecified = true, MuteAudio = true, ExitAfterSeconds = 90 };
        MouseState mouse = default;
        HostPhysicalInput input = new(true, () => true, () => default, () => default, () => mouse);
        using RecreateGame game = new(options, GameSession.CreateColdProcess(), initialCrossover: saved, inputSource: input);
        Stage stage = Stage.Field;
        List<(Stage Stage, double Interval, long End, long? Tick, long? ActionAge, long Update, long Draw, long SceneUpdate, long SceneRender, long Present, int Gen2Collections)> presents = new(4096);
        long previous = 0;
        long stageStart = 0;
        long allocated = 0;
        int frame = 0;
        int clickFrame = -10;
        int owner = -1;
        int enemy = -1;
        uint previousHitPoints = 0;
        long acknowledged = 0;
        long targetClickAt = 0;
        long targetClickAllocated = 0;
        long readyAt = 0;
        int previousGen2 = GC.CollectionCount(2);
        long lastNativeTick = -1;
        long lastNativeAdvance = 0;
        double longestNativeHold = 0;
        (Stage Stage, long Tick) longestNativeHoldAt = default;
        double guestMenuDelay = 0;
        double acknowledgementDelay = 0;
        long introAllocations = 0;
        long dispatchAllocations = 0;
        int interpolatedGuardianFrames = 0;
        int reusedGuardianFrames = 0;
        bool distinctGuardianSamples = false;
        (long Callback, float Alpha)? previousGuardianSample = null;
        bool previousReusedScene = false;
        List<(long FullDraw, long ReusedDraw)> guardianDrawPairs = [];
        int? previousReadyPlayer = null;
        int softwareCap = 0;

        game.PresentedFrameObserver = (begin, end, pacer, phases) =>
        {
            if (stage == Stage.Done || game.ActiveFf7Scene is not { Session: { } session } scene)
            {
                return;
            }
            frame++;
            if (frame == clickFrame + 2)
            {
                mouse = default;
            }
            if (stage == Stage.Field)
            {
                if (frame < fps)
                {
                    return;
                }
                Assert.Equal(width, game.GraphicsDevice.PresentationParameters.BackBufferWidth);
                Assert.Equal(height, game.GraphicsDevice.PresentationParameters.BackBufferHeight);
                Assert.Equal(synchronize ? PresentInterval.One : PresentInterval.Immediate, game.GraphicsDevice.PresentationParameters.PresentationInterval);
                if (!synchronize)
                {
                    Assert.Equal(fps, pacer.FrameLimit);
                }
                softwareCap = pacer.FrameLimit;
                TestContext.Current.TestOutputHelper!.WriteLine($"Presentation mode {game.GraphicsDevice.PresentationParameters.PresentationInterval}, configured cap {fps}, software cap {softwareCap}, borderless {borderless}, server GC {System.Runtime.GCSettings.IsServerGC}.");
                previousGen2 = GC.CollectionCount(2);
                previous = stageStart = end;
                allocated = GC.GetTotalAllocatedBytes();
                stage = Stage.Entry;
                session.SetFullCombatEnabled(true);
                session.Host.StartEncounter(new(0x70001, 0, 7, 0, new FieldBattleCommand(formation)), 0);
                return;
            }
            Assert.Equal(softwareCap, pacer.FrameLimit);
            int gen2 = GC.CollectionCount(2);
            Ff7BattleSession? displayedBattle = session.Battle;
            long? actionAge = displayedBattle?.Action is { } activeAction ? displayedBattle.Tick - activeAction.StartedAt : null;
            presents.Add((stage, Stopwatch.GetElapsedTime(previous, end).TotalMilliseconds, end, displayedBattle?.Tick, actionAge, phases?.Update ?? 0, phases?.Draw ?? 0, phases?.SceneUpdate ?? 0, phases?.SceneRender ?? 0, end - begin, gen2 - previousGen2));
            previousGen2 = gen2;
            previous = end;
            if (Stopwatch.GetElapsedTime(stageStart, end) >= TimeSpan.FromSeconds(45))
            {
                throw new TimeoutException($"Timed out waiting for {stage} at battle tick {session.Battle?.Tick}, ready slot {session.Battle?.ReadyPlayer}. Pointer rows: {string.Join(", ", scene.BattlePointerRows.Select(row => $"{row.Owner}/{row.Category?.Name}/{row.Argument}/{row.Target?.Slot}"))}.");
            }
            if (displayedBattle is not { } battle)
            {
                return;
            }
            if (scene.PresentedInterpolatedGuardian is { } sample)
            {
                interpolatedGuardianFrames++;
                distinctGuardianSamples |= previousGuardianSample is { } previousSample && previousSample.Callback == sample.Callback && previousSample.Alpha < sample.Alpha;
            }
            previousGuardianSample = scene.PresentedInterpolatedGuardian;
            if (scene.ReusedExactGuardianScene)
            {
                reusedGuardianFrames++;
                if (!previousReusedScene && stage == Stage.Contact && presents.Count > 1 && presents[^2] is { Stage: Stage.Contact, Draw: > 0 } earlier && earlier.Tick == battle.Tick && phases is { Draw: > 0 } current)
                {
                    guardianDrawPairs.Add((earlier.Draw, current.Draw));
                }
            }
            previousReusedScene = scene.ReusedExactGuardianScene;
            if (stage is not (Stage.Entry or Stage.Swirl))
            {
                Assert.Null(scene.BattleCommandRejectionReason);
                if (battle.Tick != lastNativeTick)
                {
                    lastNativeTick = battle.Tick;
                    lastNativeAdvance = end;
                }
                else
                {
                    double hold = Stopwatch.GetElapsedTime(lastNativeAdvance, end).TotalMilliseconds;
                    if (hold > longestNativeHold)
                    {
                        longestNativeHold = hold;
                        longestNativeHoldAt = (stage, battle.Tick);
                    }
                }
            }
            var rows = scene.BattlePointerRows;
            Stage next = stage;
            switch (stage)
            {
                case Stage.Entry:
                    next = Stage.Swirl;
                    break;
                case Stage.Swirl when !scene.IsBattleEntryTransitionActive:
                    next = expectedGuest is null ? Stage.Menu : Stage.Intro;
                    break;
                case Stage.Intro when battle.ReadyPlayer is int:
                    next = Stage.TeammateTurn;
                    break;
                case Stage.TeammateTurn when battle.ReadyPlayer == expectedGuest:
                    readyAt = end;
                    next = Stage.Menu;
                    break;
                case Stage.TeammateTurn:
                    if (previousReadyPlayer != battle.ReadyPlayer)
                    {
                        previousReadyPlayer = battle.ReadyPlayer;
                        TestContext.Current.TestOutputHelper!.WriteLine($"Ready slot {previousReadyPlayer} at host tick {battle.Tick}; guest slots {string.Join(",", battle.GuestVitalsBindings.Select(binding => binding.HostSlot))}.");
                    }
                    if (battle.ReadyPlayer is int other)
                    {
                        IReadOnlyList<Ff7BattleCommandOption> optionsForTeammate = battle.Commands(other);
                        Ff7BattleCommandOption? teammateCommand = optionsForTeammate.FirstOrDefault(option => option.Command == Ff7BattleCommand.Defend && option.ValidTargets != 0 && option.UnsupportedReason is null)
                            ?? optionsForTeammate.FirstOrDefault(option => option.Command == Ff7BattleCommand.Attack && (option.ValidTargets & 0x3F0) != 0 && option.UnsupportedReason is null);
                        if (teammateCommand is not null)
                        {
                            int candidates = teammateCommand.Command == Ff7BattleCommand.Attack ? teammateCommand.ValidTargets & 0x3F0 : teammateCommand.ValidTargets;
                            ushort targetMask = (ushort)(candidates & -candidates);
                            Assert.True(battle.Submit(other, teammateCommand.Command, teammateCommand.Argument, targetMask));
                        }
                    }
                    break;
                case Stage.Menu:
                    if (readyAt == 0 && battle.ReadyPlayer is int ready && battle.GuestVitalsBindings.Any(binding => binding.HostSlot == ready))
                    {
                        readyAt = end;
                    }
                    var command = rows.FirstOrDefault(row => row.Category is { Command: Ff7BattleCommand.Magic } page && page.Name == category && row.Argument is null);
                    if (command.Category is not null)
                    {
                        Assert.NotEqual(0, readyAt);
                        guestMenuDelay = Stopwatch.GetElapsedTime(readyAt, end).TotalMilliseconds;
                        TestContext.Current.TestOutputHelper!.WriteLine($"Guest readiness to first visible command rows: {guestMenuDelay:F2} ms.");
                        owner = command.Owner;
                        if (expectedGuest is int expectedOwner)
                        {
                            Assert.Equal(expectedOwner, owner);
                        }
                        Assert.Contains(battle.GuestVitalsBindings, binding => binding.HostSlot == owner);
                        Click(command.Bounds);
                        next = Stage.Ability;
                    }
                    break;
                case Stage.Ability when frame > clickFrame + 3:
                    var option = rows.FirstOrDefault(row => row.Argument == ability && row.Target is null);
                    if (option.Argument == ability)
                    {
                        Click(option.Bounds);
                        next = Stage.Targets;
                    }
                    break;
                case Stage.Targets when frame > clickFrame + 3:
                    var target = rows.FirstOrDefault(row => row.Argument == ability && row.Target is { Slot: >= 4 });
                    if (target.Target is { } selected)
                    {
                        enemy = selected.Slot;
                        previousHitPoints = battle.Actors.Single(actor => actor.Actor.Slot == enemy).Actor.HitPoints;
                        Click(target.Bounds);
                        targetClickAt = end;
                        targetClickAllocated = GC.GetTotalAllocatedBytes();
                        next = Stage.Dispatch;
                    }
                    break;
                case Stage.Dispatch:
                    bool dispatched = !rows.Any(row => row.Argument == ability && row.Target.HasValue);
                    if (acknowledged == 0 && (scene.BattleTargetConfirmationPending || dispatched))
                    {
                        acknowledged = end;
                        acknowledgementDelay = Stopwatch.GetElapsedTime(stageStart, end).TotalMilliseconds;
                        TestContext.Current.TestOutputHelper!.WriteLine($"Target click acknowledged in {acknowledgementDelay:F2} ms.");
                    }
                    if (dispatched)
                    {
                        next = Stage.Preparation;
                    }
                    break;
                case Stage.Preparation when battle.Action is { } action && action.Command.ActorSlot == owner && action.Command.Argument == ability:
                    var firstLive = presents[^1];
                    if (phases is not null)
                    {
                        TestContext.Current.TestOutputHelper!.WriteLine($"First observed live action frame: {firstLive.Interval:F2} ms interval, {Stopwatch.GetElapsedTime(0, firstLive.Update).TotalMilliseconds:F2} ms Update, {Stopwatch.GetElapsedTime(0, firstLive.Draw).TotalMilliseconds:F2} ms Draw, {firstLive.Gen2Collections} process generation-2 collections.");
                    }
                    TestContext.Current.TestOutputHelper!.WriteLine($"Target click to live action: {Stopwatch.GetElapsedTime(targetClickAt, end).TotalMilliseconds:F2} ms.");
                    if (ability == Ifrit)
                    {
                        dispatchAllocations = GC.GetTotalAllocatedBytes() - targetClickAllocated;
                    }
                    next = Stage.Contact;
                    break;
                case Stage.Contact when battle.LastHit is { } hit && hit.Source == owner && hit.AttackId == ability && (hit.Target == enemy || battle.Actors.Single(actor => actor.Actor.Slot == enemy).Actor.HitPoints != previousHitPoints):
                    TestContext.Current.TestOutputHelper!.WriteLine($"Target click to first hit: {Stopwatch.GetElapsedTime(targetClickAt, end).TotalMilliseconds:F2} ms.");
                    if (expectedGuest is not null)
                    {
                        var contacts = Assert.IsType<Ff7BattleGuestCompositeState>(battle.Action?.GuestComposite).Contacts;
                        Assert.True(contacts.Length > 1, "The installed summon must hit several enemies.");
                        foreach (Ff7BattleGuestCompositeContact contact in contacts)
                        {
                            Ff7BattleGuestPreparedContact receipt = contact.HitDescription.PreparedContact!;
                            Ff7BattleDamagePopup popup = Assert.Single(battle.DamagePopups(), candidate => candidate.Hit.Source == owner && candidate.Hit.AttackId == ability && candidate.Hit.Target == receipt.Invocation.TargetSlot);
                            Assert.Equal(hit.Tick, popup.Hit.Tick);
                            Assert.Equal(receipt.Receipt.Damage, popup.Hit.Damage);
                        }
                        next = Stage.Release;
                        break;
                    }
                    next = Stage.Done;
                    game.ExitGame();
                    break;
                case Stage.Release when battle.Action is not { } active || active.Command.ActorSlot != owner || active.Command.Argument != ability:
                    TestContext.Current.TestOutputHelper!.WriteLine($"Target click to action release: {Stopwatch.GetElapsedTime(targetClickAt, end).TotalMilliseconds:F2} ms; {interpolatedGuardianFrames} intermediate GF presents, {reusedGuardianFrames} presentations of an unchanged native frame.");
                    next = Stage.Done;
                    game.ExitGame();
                    break;
            }
            if (next != stage)
            {
                long currentAllocated = GC.GetTotalAllocatedBytes();
                TestContext.Current.TestOutputHelper!.WriteLine($"{stage} → {next}: {Stopwatch.GetElapsedTime(stageStart, end).TotalMilliseconds:F2} ms, native tick {battle.Tick}, process allocations {(currentAllocated - allocated) / 1048576d:F2} MiB.");
                if (stage is Stage.Swirl or Stage.Intro || stage == Stage.Menu && expectedGuest is null)
                {
                    introAllocations += currentAllocated - allocated;
                }
                allocated = currentAllocated;
                stageStart = end;
                stage = next;
            }
        };
        game.Run();
        if (guardianDrawPairs.Count > 0)
        {
            TestContext.Current.TestOutputHelper!.WriteLine($"Same-tick summon draw pairs: {guardianDrawPairs.Count}, mean host Draw {Milliseconds(guardianDrawPairs.Average(pair => pair.FullDraw)):F2} ms for a full scene and {Milliseconds(guardianDrawPairs.Average(pair => pair.ReusedDraw)):F2} ms when reusing it.");
        }
        TestContext.Current.TestOutputHelper!.WriteLine($"Longest stationary active battle tick: {longestNativeHold:F2} ms during {longestNativeHoldAt.Stage} at tick {longestNativeHoldAt.Tick}.");
        List<(Stage Stage, int Count, double MedianFps, double MaxMilliseconds)> timing = new();
        foreach (var group in presents.GroupBy(sample => sample.Stage))
        {
            double[] times = group.Select(sample => sample.Interval).Order().ToArray();
            double Percentile(double fraction) => times[(int)Math.Ceiling(times.Length * fraction) - 1];
            double medianFps = 1000 / Percentile(0.5);
            timing.Add((group.Key, times.Length, medianFps, times[^1]));
            TestContext.Current.TestOutputHelper!.WriteLine($"{group.Key}: {times.Length} presents, median {medianFps:F2} FPS, p95/p99/max {Percentile(0.95):F2}/{Percentile(0.99):F2}/{times[^1]:F2} ms, {group.Sum(sample => sample.Gen2Collections)} process generation-2 collections.");
            long[] presentTimes = group.Select(sample => sample.Present).Order().ToArray();
            TestContext.Current.TestOutputHelper!.WriteLine($"{group.Key}: mean interval {times.Average():F2} ms, mean/p95 Present {Milliseconds(presentTimes.Average()):F2}/{Milliseconds(presentTimes[(int)Math.Ceiling(presentTimes.Length * 0.95) - 1]):F2} ms.");
            var worst = group.MaxBy(sample => sample.Interval);
            if (worst.Update != 0 || worst.Draw != 0)
            {
                TestContext.Current.TestOutputHelper!.WriteLine($"Longest {group.Key} interval at battle tick {worst.Tick}, action age {worst.ActionAge}, ended at QPC {worst.End}. Update {Milliseconds(worst.Update):F2} ms (scene {Milliseconds(worst.SceneUpdate):F2} ms), Draw {Milliseconds(worst.Draw):F2} ms (scene {Milliseconds(worst.SceneRender):F2} ms), Present {Milliseconds(worst.Present):F2} ms, {worst.Gen2Collections} process generation-2 collections.");
            }
        }

        Assert.Equal(Stage.Done, stage);
        Assert.True(acknowledged > 0);
        Assert.True(guestMenuDelay < 500, $"Ready guest waited {guestMenuDelay:F2} ms to show the command rows.");
        Assert.True(acknowledgementDelay < 500, $"Target confirmation had no visible response for {acknowledgementDelay:F2} ms.");
        Assert.True(introAllocations < 256L * 1024 * 1024, $"The cold battle intro allocated {introAllocations / 1048576d:F2} MiB before the first ready turn.");
        Assert.True(dispatchAllocations < 1400L * 1024 * 1024, $"Cold Ifrit confirmation allocated {dispatchAllocations / 1048576d:F2} MiB before the action started.");
        Assert.True(longestNativeHold < 1000, $"Battle stopped advancing for {longestNativeHold:F2} ms during {longestNativeHoldAt.Stage} at tick {longestNativeHoldAt.Tick}.");
        if (expectedGuest is not null && !synchronize)
        {
            Assert.True(distinctGuardianSamples, "The 120 FPS host must present two different fractions from the same native summon interval.");
            Assert.True(reusedGuardianFrames > 0, "The host must reuse an unchanged summon scene between native updates.");
        }
        foreach (var phase in timing)
        {
            if (!synchronize && phase.Stage is Stage.Menu or Stage.Dispatch or Stage.Preparation or Stage.Contact or Stage.Release && phase.Count >= fps / 2)
            {
                Assert.True(phase.MedianFps >= fps * 11d / 12d, $"{phase.Stage} median fell to {phase.MedianFps:F2} FPS at a {fps} FPS cap.");
            }
            Assert.True(phase.MaxMilliseconds < (phase.Stage == Stage.Entry ? 1250 : 500), $"Cold {phase.Stage} blocked presentation for {phase.MaxMilliseconds:F2} ms.");
        }

        static double Milliseconds(double ticks)
        {
            return ticks * 1000 / Stopwatch.Frequency;
        }

        void Click(UiRect bounds)
        {
            clickFrame = frame;
            mouse = new((int)(bounds.X + bounds.Width / 2), (int)(bounds.Y + bounds.Height / 2), 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        }
    }
}
