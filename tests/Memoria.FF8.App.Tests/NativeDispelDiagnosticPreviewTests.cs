using System.Text.Json;
using System.Runtime.ExceptionServices;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class NativeDispelDiagnosticPreviewTests(InstalledBattleResourceFixture fixture) : IClassFixture<InstalledBattleResourceFixture>
{
    [Fact]
    public void Ordinary_dispel_keeps_its_selected_action_audio_and_completion_contract()
    {
        new StatusEffectAudioTests(fixture).InstalledPositionalEffectAudioReachesOutput(109, true);
    }

    [Fact]
    public void Graphical_raw_dispel_cli_request_continues_past_initialization_without_blocking()
    {
        string root = Path.Combine(Path.GetTempPath(), "Memoria-dispel-preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string request = Path.Combine(root, "preview.json");
            File.WriteAllText(request, "{\"enemy_id\":0,\"ally_id\":0,\"effect_id\":109,\"duration_seconds\":8}");
            LaunchOptions options = LaunchOptions.Parse(["--game-dir", TestResources.GameDirectory, "--effect-preview", request, "--resolution", "640x480", "--settings-dir", Path.Combine(root, "settings"), "--control-dir", Path.Combine(root, "control"), "--save-state", Path.Combine(root, "saves", "checkpoint.json"), "--mute-audio"]) with { ModLocations = fixture.ModLocations };
            ExceptionDispatchInfo? failure = null;
            RecreateGame? active = null;
            Thread render = new(() =>
            {
                try
                {
                    GameSession session = GameWorld.CreateColdProcess(options.GameDirectory);
                    using IDisposable? background = DiagnosticBackgroundWindow.FromEnvironment(options);
                    using RecreateGame host = new(options, session);
                    active = host;
                    host.RunWithErrorCapture();
                }
                catch (Exception exception)
                {
                    failure = ExceptionDispatchInfo.Capture(exception);
                }
            }) { IsBackground = true };
            if (OperatingSystem.IsWindows())
            {
                render.SetApartmentState(ApartmentState.STA);
            }
            render.Start();
            if (!render.Join(TimeSpan.FromSeconds(90)))
            {
                active?.Exit();
                Assert.True(render.Join(TimeSpan.FromSeconds(10)), "The preview host did not leave its bounded graphical run.");
                Assert.Fail("The graphical preview exceeded its bounded duration.");
            }
            failure?.Throw();
            string control = Path.Combine(root, "control");
            Assert.False(File.Exists(Path.Combine(control, "blocked.json")), File.Exists(Path.Combine(control, "blocked.json")) ? File.ReadAllText(Path.Combine(control, "blocked.json")) : "");
            Assert.True(File.Exists(Path.Combine(control, "completed.json")));
            Assert.Contains("graphical-preview-initialized", File.ReadAllText(Path.Combine(control, "completed.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Installed_raw_and_explicit_dispel_preview_reaches_native_drawing_and_completion(int entry)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory, resources: fixture.Host.Resources);
        using BattleAssets assets = new(directory, game.Resources, fixture.Host);
        BattleActionDefinition selected = Assert.Single(assets.ActionDefinitions, action => action.Ability == BattleAbility.Magic && action.NativeAction?.MagicId == 109);
        EffectPreviewRequest request = JsonSerializer.Deserialize<EffectPreviewRequest>("{\"enemy_id\":0,\"ally_id\":0,\"effect_id\":109,\"duration_seconds\":300}", new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;
        if (entry == 2)
        {
            request = request with { EffectId = null, AbilityId = selected.Id, CommandId = 2 };
        }
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: fixture.Host.Resources, sharedAssets: game, modelOverrides: fixture.Host);
        BattleSession battle = entry == 1 ? NativeBattleComponentSourceTests.PrepareComponentSource(world, request) : world.StartEffectPreview(request);
        if (entry == 0)
        {
            battle.PublishDiagnosticEffectPreview(109);
        }
        else if (entry == 2)
        {
            battle.PublishDiagnosticAbilityPreview(2, selected.Id);
        }
        BattlePresentationProcess process = battle.Presentation!;
        NativeBattleActionHeaderSlot header = process.NativeActionPackets.ReadHeader(new(0));
        TestContext.Current.TestOutputHelper!.WriteLine($"entry={entry} command={header.Command} action={header.Action} effect={header.Effect}; selected={selected.NativeAction!.Command}/{selected.NativeAction.ActionId}");
        int visualAdmissions = 0;
        battle.ArmDiagnosticVisualEntry("party-0", 2, header.Action, 109, _ => visualAdmissions++);
        bool forkChecked = false;
        bool entered = false;
        bool drew = false;
        List<NativeBattleModuleSound> sounds = [];
        uint expectedSound = game.ReadNativeDispel109Resources().Sound;
        BattleAudioPresentation audio = BattleAudioTestOutput.Create(sound =>
        {
            if (sound.Sound == expectedSound)
            {
                sounds.Add(sound);
            }
        });
        audio.Update(battle);
        for (int callback = 0; callback < 1000; callback++)
        {
            Advance();
            if (entered && !forkChecked)
            {
                BattleSession restored = battle.ForkForContinuation();
                restored.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep);
                Advance();
                Assert.Equal(process.Graphics.OriginalEffect!.ReturnedDescriptor, restored.Presentation!.Graphics.OriginalEffect!.ReturnedDescriptor);
                Assert.Equal(process.LastStep.Sounds, restored.Presentation.LastStep.Sounds);
                forkChecked = true;
            }
            if (entered && process.Graphics.OriginalEffect is { ReturnedDescriptor: 0 } && battle.ObserveDiagnosticDrainBlockers().Count == 0)
            {
                break;
            }
        }
        Assert.True(forkChecked);
        Assert.Equal(1, visualAdmissions);
        Assert.True(entered);
        Assert.True(drew);
        Assert.Single(sounds);
        Assert.Single(battle.Events, entry => entry.NativeModuleSound?.Sound == expectedSound);
        Assert.Equal(0u, process.Graphics.OriginalEffect!.ReturnedDescriptor);
        Assert.Empty(battle.ObserveDiagnosticDrainBlockers());
        Assert.Equal((byte)2, header.Command);
        Assert.Equal(entry == 2 ? selected.NativeAction!.ActionId : (ushort)1, header.Action);
        Assert.Empty(battle.QueuedActions);

        void Advance()
        {
            battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep);
            entered |= process.Graphics.OriginalEffect is { RequestedEffect: 109, ReturnedDescriptor: > 0 };
            drew |= entered && process.Graphics.PrimitiveFrame?.LastCommands.Length > 0;
            audio.Update(battle);
            int delivered = sounds.Count;
            audio.Update(battle);
            Assert.Equal(delivered, sounds.Count);
        }
    }
}
