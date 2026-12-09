using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Tests;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class InstalledQuezacotlAtlasTests : IDisposable
{
    private readonly string output = Path.Combine(Path.GetTempPath(), "Memoria.FF8-guardian-atlas-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void OrdinarySummonBindsInstalledBodyRowsAndRendersGroundFlashesWithTheOriginalSoundSequence()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_DIR");
        Assert.SkipUnless(directory is not null && Directory.Exists(directory), "Select an installed Remastered game with the three loose Quezacotl body sheets.");
        string[] paths = Enumerable.Range(0, 3).Select(row => $"textures/battle.fs/hd_new/mag115_{row}.png").ToArray();
        string[] files = paths.Select(path => Path.Combine(directory!, "DEMASTER_EXP", path)).ToArray();
        Assert.SkipUnless(files.All(File.Exists), "The selected installation must provide all three loose Quezacotl rows.");
        string mods = Path.Combine(output, "Mods");
        Directory.CreateDirectory(mods);
        using GameResourceHost host = new(directory!, applicationBaseDirectory: output, watch: false, modLocations: new ModDirectories(mods, [mods], mods, mods));
        Assert.Contains(host.Mods.Catalog.Packages, package => package.Id == ModRuntime.InstalledDemasterPackageId && package.Status == ModEffectiveStatus.Active);
        BattleEffectTexturePreparationSource preparation = Assert.IsType<BattleEffectTexturePreparationSource>(host.CaptureBattleEffectTexturePreparation());
        PreparedBattleEffectImages prepared = Assert.IsType<PreparedBattleEffectImages>(preparation.Prepare(new HashSet<int> { 115 }));
        Assert.Equal(2, prepared.Images.Length);
        ResourceService resources = host.Resources;
        using GameAssets game = new(directory!);
        using BattleAssets assets = new(directory!, resources);
        BattleDefinition definition = NativeBattleTestDefinitions.CreateTargetGuardianDefinition(game, assets, 0, 116, out NativeBattleGraphicsDefinition graphics);
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
        BattleScenePresentation scene = new(assets, definition);
        BattleScenePresentation withoutImpacts = new(assets, definition);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        List<NativeBattleModuleSound> sounds = [];
        BattleAudioPresentation audio = BattleAudioTestOutput.Create(playModule: sounds.Add);
        for (int callback = 0; callback < 400 && (!battle.NativeEntryReady || !battle.Combatants.Single(actor => actor.Id == "party").IsReady); callback++)
        {
            battle.Tick();
            audio.Update(battle);
        }
        Assert.True(battle.NativeEntryReady);
        battle.QueueAction("party", "enemy", BattleAbility.GuardianForce, 0);

        Dictionary<int, PixelImage> bound = [];
        HashSet<ushort> visibleImpacts = [];
        for (int callback = 0; callback < 1200; callback++)
        {
            battle.Tick();
            audio.Update(battle);
            if (battle.StrategicAutoPlayQuezacotlPhase is ushort phase && phase is 240 or 248 or 256 && visibleImpacts.Add(phase))
            {
                BattleScenePresentation.FrameSource source = scene.CaptureRecordingFrame(battle, battle, default);
                NativeBattlePreparedPresentation presentation = Assert.IsType<NativeBattlePreparedPresentation>(source.Prepared);
                Assert.Contains(presentation.Primitives.LastCommands, entry => entry.Command.Opcode == 0x3E && entry.Command.WordSpan[2] == 0x3E94C008 && entry.Command.WordSpan[5] == 0x00B6C038);
                Assert.Contains(presentation.Primitives.LastCommands, IsImpact);
                BattleScenePresentation.FrameSource control = source with
                {
                    Prepared = presentation with
                    {
                        Primitives = presentation.Primitives with
                        {
                            LastCommands = NativeBattleResolvedCommandList.From(presentation.Primitives.LastCommands.Where(entry => !IsImpact(entry)))
                        }
                    }
                };
                const int width = 1280;
                const int height = 536;
                scene.RenderRecordingFallback(source, source, width, height, gpu, 0, null);
                var withFlash = GpuTestDevice.Read(gpu.Target);
                withoutImpacts.RenderRecordingFallback(control, control, width, height, gpu, 0, null);
                var withoutFlash = GpuTestDevice.Read(gpu.Target);
                int changed = withFlash.Where((pixel, index) => pixel.R - withoutFlash[index].R >= 16 || pixel.G - withoutFlash[index].G >= 16 || pixel.B - withoutFlash[index].B >= 16).Count();
                Assert.True(changed >= 32, $"Quezacotl phase {phase} shows only {changed} pixels lit by the ground strike sprites.");
            }
            if (bound.Count < 2 && battle.Presentation!.Graphics.OriginalEffect is { Binding.Effect: 116 })
            {
                scene.Render(battle, 320, 224);
                foreach (TextureBuildContext context in resources.CaptureTextureContextsForPreparation())
                {
                    if (context.NativeAtlas is { Name: "mag115" } atlas && !bound.ContainsKey(atlas.FirstImage) && resources.GetTextureReplacement(context) is { } handle)
                    {
                        TextureValue texture = handle.Value;
                        Assert.True(texture.IsModReplacement);
                        Assert.StartsWith(ModRuntime.InstalledDemasterPackageId + "/", texture.Provenance, StringComparison.Ordinal);
                        PixelImage image = Assert.IsType<TextureNativeBattleSampling>(texture.NativeBattleSampling).Image.Value;
                        Assert.Contains(prepared.Images, candidate => ReferenceEquals(candidate.Image, image));
                        bound.Add(atlas.FirstImage, image);
                    }
                }
            }
            if (sounds.Any(sound => sound.Sound == 690120) && battle.ActiveAction is null && battle.GuardianForceCasts.Count == 0)
            {
                break;
            }
        }
        Assert.Equal(new (uint, int?)[] { (240066, 400), (240069, 403), (690118, null), (240072, 406), (690119, null), (240039, null), (690120, null) },
            sounds.Where(sound => sound.Sound is 240066 or 240069 or 240072 or 240039 or (>= 690118 and <= 690122)).Select(sound => (sound.Sound, sound.PlaybackSampleIndex)));
        Assert.Equal(3, visibleImpacts.Count);
        PixelImage[] expected = files.Select((file, row) => TextureImageDecoder.Decode(File.ReadAllBytes(file), paths[row]).Image).ToArray();
        Assert.Equal(expected[0].Width * 2, bound[0].Width);
        Assert.Equal(expected[0].Height * 2, bound[0].Height);
        Assert.Equal(expected[2].Width * 2, bound[2].Width);
        Assert.Equal(expected[2].Height * 2, bound[2].Height);
        VerifyRow(bound[0], expected[0], 0);
        VerifyRow(bound[0], expected[1], expected[0].Height);
        VerifyRow(bound[2], expected[2], 0);

        static bool IsImpact(NativeBattleLogicalResolvedCommand entry) => entry.Command.Opcode == 0x2E && entry.Command.PilotGeometry?.Identity.ResourceGeneration == 0x12AE400;

        static void VerifyRow(PixelImage atlas, PixelImage row, int y)
        {
            for (int line = 0; line < row.Height; line++)
            {
                Assert.True(row.Pixels.AsSpan(line * row.Width, row.Width).SequenceEqual(atlas.Pixels.AsSpan((y + line) * atlas.Width, row.Width)));
            }
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(output))
        {
            Directory.Delete(output, recursive: true);
        }
    }
}
