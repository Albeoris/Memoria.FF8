using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class DemasterRemasteredEyePlaneInstalledTests
{
    [Fact]
    public void OriginalRegisteredProducerSelectsWholePlanesAndRestoresAcrossCpuGpuAndPackagePublication()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR");
        string? catalog = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_MODEL_TEXTURE_PACKAGES");
        Assert.SkipUnless(Directory.Exists(game) && File.Exists(Path.Combine(game!, "main.zzz")) && File.Exists(catalog), "Select optional corresponding Remastered resources and a field-model package catalog.");
        string[] paths = JsonSerializer.Deserialize<string[]>(File.ReadAllText(catalog!)) ?? throw new InvalidDataException("Expected a JSON package directory array.");
        Assert.NotEmpty(paths);
        paths = paths.Select(path => Path.GetFullPath(path, Path.GetDirectoryName(Path.GetFullPath(catalog!))!)).ToArray();
        DirectoryInfo demaster = Directory.GetParent(paths[0])!;
        Assert.Equal("Demaster", demaster.Name, ignoreCase: true);
        Assert.All(paths, path => Assert.Equal(demaster.FullName, Directory.GetParent(path)!.FullName, ignoreCase: true));
        Dictionary<string, byte[]?> configurations = paths.ToDictionary(path => Path.Combine(path, "mod.ini"), path => File.Exists(Path.Combine(path, "mod.ini")) ? File.ReadAllBytes(Path.Combine(path, "mod.ini")) : null);
        try
        {
            for (int index = 0; index < paths.Length; index++)
            {
                File.WriteAllText(Path.Combine(paths[index], "mod.ini"), $"enabled = 1{Environment.NewLine}priority = {index}{Environment.NewLine}");
            }
            using GameResourceHost host = new(game!, watch: false, modsDirectory: demaster.Parent!.FullName);
            Assert.Equal(GameDataEdition.Remastered, host.Resources.Source.Edition);
            string[] packages = paths.Select(path => Assert.Single(host.Mods.Catalog.Packages, package => package.RootDirectory.Equals(path, StringComparison.OrdinalIgnoreCase)).Id).ToArray();
            using GameAssets assets = new(game!, resources: host.Resources);
            FieldAssets field = assets.LoadField(689);
            Assert.Equal(NativeFieldRuntimeProfile.RemasteredEnImageHash, field.NativeRegistration!.ExecutableHash);
            int count = field.Jsm[0] + field.Jsm[1] + field.Jsm[2] + field.Jsm[3];
            ushort group = Enumerable.Range(0, count).Select(index => BinaryPrimitives.ReadUInt16LittleEndian(field.Jsm.AsSpan(8 + index * 2))).OrderBy(value => value >> 7).ElementAt(3);
            // Explicit component initialization uses the original model and its original JSM group.
            NativeFieldRetainedActor[] actors = [new(3, 3, group >> 7, (group >> 7) + (group & 127) + 1)];
            NativeFieldRegistrationStep registration = NativeFieldRegistrationMachine.Register(NativeFieldRegistrationEntry.BattleReturn, field.NativeRegistration, actors, NativeBattleRetainedMemory.FromColdProcess(field.NativeRegistration.ExecutableHash));
            NativeBattleRetainedMemory original = registration.Memory;
            Assert.All(original.FieldTextureAnimations!.Planes!.Slots, slot => Assert.False(slot.Closed));
            NativeFieldRegisteredResource resource = Assert.Single(registration.State.Resources);
            short destinationX;
            short destinationY;
            using (NativeFieldRegistrationMemory memory = new(original.FileStaging!, registration.State.MemoryLayout.MemoryStart, registration.State.MemoryLayout.MemoryEnd))
            {
                NativeFieldResourceCursor descriptor = resource.Resolve(memory.ReadResourcePointer(checked(0x1DCB0F0u + (uint)resource.Index * 4)));
                NativeFieldResourceCursor bank = memory.ReadPointer(descriptor + 20);
                destinationX = memory.ReadSigned16(bank + 6);
                destinationY = memory.ReadSigned16(bank + 8);
            }
            using GpuTestDevice device = new();
            using GpuTriangleRenderer gpu = new(device.Device);
            BattleRenderTraceTiming backgroundTrace = new();
            using GpuTriangleRenderer backgroundGpu = new(device.Device) { BattleTrace = backgroundTrace };
            FieldRenderer backdrop = new(field, 960, 720) { TriangleRenderer = backgroundGpu };
            Dictionary<int, int> backgroundStates = field.Background.Where(tile => tile.AnimationId != 255).GroupBy(tile => tile.AnimationId).ToDictionary(group => group.Key, group => group.First().AnimationState);
            List<object> captures = [];
            var open = Capture(ref original, "open");
            backdrop.Render(backgroundStates, [], TimeSpan.Zero);
            Assert.True(backgroundTrace.CompleteFrame().TextureUploadBytes > 0);
            var expectedBackground = GpuTestDevice.Read(backgroundGpu.Target);
            var backgroundPages = backgroundGpu.PresentedTextureImages.ToArray();
            Assert.NotEmpty(backgroundPages);
            backdrop.Render(backgroundStates, [], TimeSpan.Zero);
            Assert.Equal(0, backgroundTrace.CompleteFrame().TextureUploadBytes);
            long backgroundGeneration = host.Resources.Generation;
            NativeBattleRetainedMemory closed = NativeFieldRegistrationMachine.SetEyes532340(registration.State, original, 3, 0x200000, null, null).Memory;
            Assert.Equal((byte)2, closed.FieldTextureAnimations!.Planes!.Get(destinationX, destinationY).Pending);
            Assert.False(closed.FieldTextureAnimations.Planes.IsClosed(destinationX, destinationY));
            FieldModel closedModel = Bind(ref closed);
            Assert.True(host.Resources.Generation > backgroundGeneration);
            AssertStableBackground();
            Assert.True(closed.FieldTextureAnimations!.Planes!.IsClosed(destinationX, destinationY));
            ResourceTextureList closedMaterials = Assert.IsType<ResourceTextureList>(closedModel.Textures);
            Assert.Contains(Enumerable.Range(0, closedMaterials.Count), index => closedMaterials.GetTexture(index).Variants?.ContainsKey("eyes-closed") == true && packages.Any(package => closedMaterials.GetTexture(index).Provenance.StartsWith(package + "/", StringComparison.Ordinal)));
            var shut = Capture(ref closed, "closed");
            Assert.NotEqual(open.Cpu, shut.Cpu);
            Assert.NotEqual(open.Gpu, shut.Gpu);
            NativeBattleRetainedMemory restored = Restore(closed);
            Assert.Equal(shut, Capture(ref restored, "closed-json-restored"));
            Enable(false);
            var disabled = Capture(ref restored, "closed-packages-disabled");
            Assert.NotEqual(shut.Cpu, disabled.Cpu);
            Assert.NotEqual(shut.Gpu, disabled.Gpu);
            Enable(true);
            Assert.Equal(shut, Capture(ref restored, "closed-packages-restored"));
            NativeBattleRetainedMemory opened = NativeFieldRegistrationMachine.SetEyes532340(registration.State, restored, 3, 0x100000, null, null).Memory;
            Assert.Equal((byte)1, opened.FieldTextureAnimations!.Planes!.Get(destinationX, destinationY).Pending);
            Assert.Equal(open, Capture(ref opened, "reopened"));
            Assert.False(opened.FieldTextureAnimations!.Planes!.IsClosed(destinationX, destinationY));
            NativeBattleFieldResourceReloadResult started = NativeFieldRegistrationMachine.SetEyes532340(registration.State, opened, 3, 0x80000, 4, NativeCrtRandomState.FromColdProcess());
            NativeBattleRetainedMemory live = started.Memory;
            NativeCrtRandomState? random = started.CrtRandomAfter;
            uint instance = Assert.Single(registration.State.Instances).Address;
            bool sawClosed = false;
            bool sawOpen = false;
            List<object> callbacks = [];
            for (int callback = 0; callback < 40; callback++)
            {
                byte countdown = live.FileStaging!.Read(instance + 102, 1)[0];
                NativeBattleRetainedMemory independent = Restore(live);
                NativeBattleFieldResourceReloadResult next = NativeFieldRegistrationMachine.AdvanceEyes530810(registration.State, live, random);
                NativeBattleFieldResourceReloadResult resumed = NativeFieldRegistrationMachine.AdvanceEyes530810(registration.State, independent, random);
                Assert.Equal(DetachedJson(next.Memory), DetachedJson(resumed.Memory));
                Assert.Equal((next.CrtRandomBefore, next.CrtRandomAfter), (resumed.CrtRandomBefore, resumed.CrtRandomAfter));
                live = next.Memory;
                random = next.CrtRandomAfter;
                if (countdown != 1)
                {
                    continue;
                }
                byte nativeFrame = live.FileStaging!.Read(instance + 103, 1)[0];
                Assert.Equal(nativeFrame == 1 ? (byte)2 : (byte)1, live.FieldTextureAnimations!.Planes!.Get(destinationX, destinationY).Pending);
                Bind(ref live);
                bool isClosed = live.FieldTextureAnimations!.Planes!.IsClosed(destinationX, destinationY);
                Assert.Equal(nativeFrame == 1, isClosed);
                callbacks.Add(new { callback, nativeFrame, isClosed });
                if (isClosed && !sawClosed || !isClosed && !sawOpen)
                {
                    Assert.Equal(isClosed ? shut : open, Capture(ref live, isClosed ? "callback-closed" : "callback-open"));
                    AssertStableBackground();
                }
                sawClosed |= isClosed;
                sawOpen |= !isClosed;
            }
            Assert.True(sawClosed);
            Assert.True(sawOpen);
            Assert.DoesNotContain(host.Mods.Diagnostics, diagnostic => diagnostic.Code is "replacement-failed" or "demaster-import-failed");
            if (EvidenceDirectory() is { } directory)
            {
                File.WriteAllText(Path.Combine(directory, "remastered-eye-plane-rendering.json"), JsonSerializer.Serialize(new { scope = "Actual Remastered ONE/MCH component initialization, native explicit and automatic eye producers, registered resource publication and CPU/GPU field model rendering. No gameplay continuation or checkpoint migration.", field.Id, model = field.Models[3].TextureResourceName, field.NativeRegistration.ExecutableHash, destinationX, destinationY, callbacks, captures }, new JsonSerializerOptions { WriteIndented = true }));
                File.WriteAllText(Path.Combine(directory, "remastered-eye-plane-component.json"), JsonSerializer.Serialize(new { registration.State, Memory = NativeBattleStorageSnapshots.Capture(live), CrtRandom = random }));
            }

            FieldModel Bind(ref NativeBattleRetainedMemory memory)
            {
                NativeFieldTextureBinding binding = assets.BindNativeRegisteredTextureState(field, registration.State, memory.EffectMemory!.Textures!, memory.FieldTextureAnimations, 3);
                memory = memory with { FieldTextureAnimations = binding.Animations };
                return binding.Field.Models[3];
            }

            void AssertStableBackground()
            {
                backdrop.Render(backgroundStates, [], TimeSpan.Zero);
                Assert.Equal(0, backgroundGpu.FrameTextureUploads);
                Assert.Equal(0, backgroundTrace.CompleteFrame().TextureUploadBytes);
                Assert.True(backgroundPages.ToHashSet(ReferenceEqualityComparer.Instance).SetEquals(backgroundGpu.PresentedTextureImages));
                Assert.Equal(expectedBackground, GpuTestDevice.Read(backgroundGpu.Target));
            }

            (string Cpu, string Gpu) Capture(ref NativeBattleRetainedMemory memory, string phase)
            {
                FieldModel model = Bind(ref memory);
                List<string> cpuHashes = [];
                List<string> gpuHashes = [];
                for (int direction = 0; direction < 256; direction += 64)
                {
                    Matrix4x4 rotation = Matrix4x4.CreateRotationZ((direction + 64) * MathF.Tau / 256);
                    Vector3[] points = model.Pose(0, 0).Select(point => Vector3.Transform(point, rotation)).ToArray();
                    Vector3 minimum = new(points.Min(point => point.X), points.Min(point => point.Y), points.Min(point => point.Z));
                    Vector3 maximum = new(points.Max(point => point.X), points.Max(point => point.Y), points.Max(point => point.Z));
                    Vector3 center = (minimum + maximum) * 0.5f;
                    float radius = Vector3.Distance(minimum, maximum) * 0.5f;
                    FieldCamera camera = new(Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY, new(-center.X, center.Z, radius * 4 - center.Y), Vector2.Zero, 450);
                    FieldAssets projection = new(field.Id, field.Name, [], [], [], camera, new FieldWalkmesh([]), [model]);
                    ActorVisual actor = new(3, 0, 0, 0, 0, direction, 0, 0, true, PolygonColor: new Vector3(128));
                    FieldRenderer renderer = new(projection, 768, 768);
                    byte[] pixels = renderer.Render(new Dictionary<int, int>(), [actor], TimeSpan.Zero, backgroundVisible: false).ToArray();
                    renderer.TriangleRenderer = gpu;
                    renderer.Render(new Dictionary<int, int>(), [actor], TimeSpan.Zero, backgroundVisible: false);
                    cpuHashes.Add(Hash(pixels));
                    gpuHashes.Add(Hash(GpuTestDevice.Read(gpu.Target).SelectMany(pixel => new[] { pixel.R, pixel.G, pixel.B, pixel.A }).ToArray()));
                    if (EvidenceDirectory() is { } directory)
                    {
                        using var bitmap = GameUi.BattlePreviewCanvas.BitmapFromRgba(pixels, 768, 768);
                        bitmap.Save(Path.Combine(directory, $"eye-plane-{phase}-{direction}-cpu.png"));
                        using FileStream output = File.Create(Path.Combine(directory, $"eye-plane-{phase}-{direction}-gpu.png"));
                        gpu.Target.SaveAsPng(output, 768, 768);
                    }
                }
                var result = (Cpu: string.Join('/', cpuHashes), Gpu: string.Join('/', gpuHashes));
                captures.Add(new { phase, cpu = cpuHashes, gpu = gpuHashes });
                return result;
            }

            void Enable(bool enabled)
            {
                foreach (string package in packages)
                {
                    Assert.True(host.Mods.SetEnabled(package, enabled).Success);
                }
                using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
                timeout.CancelAfter(TimeSpan.FromMinutes(1));
                while (host.Mods.IsReloadPending)
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    host.Pump(force: true);
                    Assert.True(host.Mods.View.Outcome is ModUpdateOutcome.Updating or ModUpdateOutcome.Idle, string.Join(Environment.NewLine, host.Mods.View.Diagnostics.Select(diagnostic => diagnostic.Message)));
                    if (host.Mods.IsReloadPending)
                    {
                        Thread.Sleep(5);
                    }
                }
            }
        }
        finally
        {
            foreach ((string path, byte[]? bytes) in configurations)
            {
                if (bytes is null)
                {
                    File.Delete(path);
                }
                else
                {
                    File.WriteAllBytes(path, bytes);
                }
            }
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static string DetachedJson(NativeBattleRetainedMemory memory) => JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(memory));

    private static NativeBattleRetainedMemory Restore(NativeBattleRetainedMemory memory) => NativeBattleStorageSnapshots.Restore(JsonSerializer.Deserialize<NativeBattleRetainedMemory>(DetachedJson(memory))!);

    private static string? EvidenceDirectory()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_MOD_EVIDENCE_DIRECTORY");
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }
        string directory = Path.Combine(root, "RemasteredEyePlanes");
        Directory.CreateDirectory(directory);
        return directory;
    }
}


