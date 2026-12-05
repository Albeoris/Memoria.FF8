using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverAllGuardianRenderingTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Quezacotl", false, (ushort)116)]
    [InlineData("Shiva", false, (ushort)185)]
    [InlineData("Ifrit", false, (ushort)201)]
    [InlineData("Siren", false, (ushort)95)]
    [InlineData("Brothers", false, (ushort)205)]
    [InlineData("Diablos", false, (ushort)325)]
    [InlineData("Carbuncle", true, (ushort)278)]
    [InlineData("Leviathan", false, (ushort)6)]
    [InlineData("Pandemona", false, (ushort)291)]
    [InlineData("Cerberus", true, (ushort)203)]
    [InlineData("Alexander", false, (ushort)204)]
    [InlineData("Doomtrain", false, (ushort)191)]
    [InlineData("Bahamut", false, (ushort)202)]
    [InlineData("Cactuar", false, (ushort)199)]
    [InlineData("Tonberry", false, (ushort)90)]
    [InlineData("Eden", false, (ushort)206)]
    public void Every_assigned_original_guardian_renders_in_the_host_completes_and_releases_before_following_Fire(string name, bool friendly, ushort nativeEffect)
    {
        Run(name, friendly, guardianEffect: nativeEffect);
    }

    [Theory]
    [InlineData("Holy", 1)]
    [InlineData("Holy", 4)]
    [InlineData("Dispel", 1)]
    [InlineData("Dispel", 4)]
    [InlineData("Drain", 1)]
    [InlineData("Drain", 4)]
    [InlineData("Zombie", 1)]
    [InlineData("Zombie", 4)]
    public void Original_body_effect_renders_actual_host_party_and_enemy_targets_and_releases_before_following_Fire(string name, int targetSlot)
    {
        Run(name, false, targetSlot);
    }

    [Theory]
    [InlineData("Apocalypse", (byte)0)]
    [InlineData("Fire Breath", (byte)4)]
    [InlineData("Ice Strike", (byte)4)]
    [InlineData("Desperado", (byte)4)]
    [InlineData("Massive Anchor", (byte)4)]
    public void Original_cinematic_renders_the_actual_host_scene_completes_and_releases_before_following_Fire(string name, byte crisis)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the original game installation.");
        byte character = CrossoverRemainingCinematicTests.OriginalSourceCharacter(directory!, name, crisis);
        Run(name, false, character: character, crisis: crisis);
    }

    internal void Run(string name, bool friendly, int? targetSlot = null, byte character = 0, byte crisis = 0, bool requireArenaCapture = false, ushort? guardianEffect = null)
    {
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR")) && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")), "Select both original game installations.");
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using CrossoverArenaSurfaceCapture capture = new(() => new GpuTriangleRenderer(device.Device));
        using CrossoverCompositeActionTests.Fixture fixture = new(name, character, crisis, arenaCapture: capture);
        HashSet<(int Width, int Height)> visibleSizes = [];
        Dictionary<(int Width, int Height), int> maximumChanges = [];
        int eligibleCallbacks = 0;
        int renderedCallbacks = 0;
        int submittedTriangles = 0;
        bool zombieOverlayRendered = false;
        bool arenaImageRendered = false;
        SceneCameraPlacement? firstGuardianCamera = null;
        bool guardianCameraMoved = false;
        bool hostCameraRestored = false;
        bool guardianArenaHidden = false;
        bool guardianArenaRevealed = false;
        IfritMeteorObservation? ifritMeteor = guardianEffect == 201 ? new() : null;
        CrossoverGuardianMotionTimeline? motion = guardianEffect is 116 or 185 or 201 or 95 or 204 ? new() : null;
        int motionCallbacks = 0;
        int admittedMotionCallbacks = 0;
        bool distinctMotionImages = false;
        long lastMotionCallback = -1;
        CrossoverCompositeActionTests.Result result = fixture.Execute(queuedRoundTrip: true, observe: Observe, targetSlot: targetSlot);
        int[] targets = result.Contacts.Select(contact => contact.HitDescription.PreparedContact!.Invocation.TargetSlot).Distinct().Order().ToArray();
        if (targetSlot is int selected && (fixture.NativeTargetFlags & 0x30) == 0x10)
        {
            Assert.Equal(new[] { selected }, targets);
        }
        else if (friendly)
        {
            Assert.Equal(new[] { 0, 1 }, targets);
        }
        else
        {
            Assert.NotEmpty(targets);
            Assert.All(targets, target => Assert.InRange(target, 4, 9));
        }
        Assert.Equal(fixture.NativeHitCount * targets.Length, result.Contacts.Length);
        Assert.Equal(2, visibleSizes.Count);
        Assert.True(submittedTriangles > 0);
        if (name == "Zombie")
        {
            Assert.True(zombieOverlayRendered, "The original age45 host-body wave must change actual GPU pixels.");
        }
        Assert.True(!requireArenaCapture || arenaImageRendered, "The native capture consumer must sample an actual nonblack host-arena image.");
        if (guardianEffect is not null)
        {
            Assert.True(guardianCameraMoved, $"{name} must move the FF7 camera through its native cinematic.");
            Assert.True(hostCameraRestored, $"{name} must return camera control to FF7 when it finishes.");
        }
        if (guardianEffect == 116)
        {
            Assert.True(guardianArenaHidden && guardianArenaRevealed, "Quezacotl must hide the FF7 arena in its first stage window and reveal it in its second.");
        }
        ifritMeteor?.Verify(output);
        if (motion is not null)
        {
            output.WriteLine($"{name}: {admittedMotionCallbacks}/{motionCallbacks} native callback intervals admitted two fractions 1/120 s apart; different rendered RGB samples: {distinctMotionImages}.");
            if (admittedMotionCallbacks != 0)
            {
                Assert.True(distinctMotionImages, $"{name} admitted sampled motion without changing any rendered pixels.");
            }
        }
        fixture.FollowWithFire();
        capture.Reset();
        Assert.Equal(0, capture.RetainedImages);
        Assert.Equal(0, capture.RetainedImageBytes);
        output.WriteLine($"{name}: {renderedCallbacks}/{eligibleCallbacks} native visual callbacks rendered through the full host scene; {submittedTriangles} submitted triangles; maximum changed RGB pixels {string.Join(", ", maximumChanges.Select(pair => $"{pair.Key.Width}x{pair.Key.Height}={pair.Value}"))}; {result.Contacts.Length} settled contacts, queued JSON continuation, original process cleanup and following Fire completed.");

        void CheckArenaVisibility(Ff7BattleRenderer renderer, Ff7BattleSession host, CrossoverNativeEffectVisual visual)
        {
            CrossoverNativeEffectVisual stageOnly = visual with { Draws = [], Ordering = null, Memory = null, StageColor = null };
            Ff7BattleRenderFrame frame = new(host.RenderCameraOutput, []) { GuestEffectLayers = [stageOnly] };
            renderer.Render(gpu, 320, 240, frame);
            Assert.All(GpuTestDevice.Read(gpu.Target), pixel => Assert.True(pixel.R == 0 && pixel.G == 0 && pixel.B == 0));
            renderer.Render(gpu, 320, 240, frame with { GuestEffectLayers = [] });
            Assert.Contains(GpuTestDevice.Read(gpu.Target), pixel => pixel.R != 0 || pixel.G != 0 || pixel.B != 0);
        }

        void Observe(Ff7BattleRenderer renderer, Ff7BattleSession host, CrossoverGuestHostActions provider)
        {
            ifritMeteor?.Observe(host, provider);
            if (motion is not null && provider.ActiveAbility is { Presentation.Effect: { Invoked: true } owner } summon && provider.EffectVisual is { } motionVisual && owner.Graphics.Callback != lastMotionCallback)
            {
                lastMotionCallback = owner.Graphics.Callback;
                motionCallbacks++;
                Ff7BattleRenderFrame current = Frame(host, provider);
                if (motion.Sample(summon, motionVisual, current.SuppressArenaPrimitives, 0) is { } first && motion.Sample(summon, motionVisual, current.SuppressArenaPrimitives, 1d / 120) is { } second)
                {
                    Assert.Equal(first.Callback, second.Callback);
                    Assert.True(first.Alpha < second.Alpha);
                    admittedMotionCallbacks++;
                    if (!distinctMotionImages)
                    {
                        long tick = host.Tick;
                        NativeCrtRandomState originalRandom = provider.CurrentCrtRandom;
                        renderer.Render(gpu, 640, 360, current with { Camera = first.Camera, GuestEffectLayers = [first.Visual] });
                        Microsoft.Xna.Framework.Color[] earlierImage = GpuTestDevice.Read(gpu.Target);
                        renderer.Render(gpu, 640, 360, current with { Camera = second.Camera, GuestEffectLayers = [second.Visual] });
                        Microsoft.Xna.Framework.Color[] laterImage = GpuTestDevice.Read(gpu.Target);
                        distinctMotionImages = earlierImage.Where((pixel, index) => pixel.R != laterImage[index].R || pixel.G != laterImage[index].G || pixel.B != laterImage[index].B).Any();
                        Assert.Equal(tick, host.Tick);
                        Assert.Equal(originalRandom, provider.CurrentCrtRandom);
                        Assert.Same(summon, provider.ActiveAbility);
                    }
                }
            }
            if (guardianEffect is ushort expectedEffect)
            {
                Assert.True(provider.LastPresentationOmission is null, $"{name} omitted effect {provider.LastPresentationOmission?.Effect} during native presentation: {provider.LastPresentationOmission?.Reason}");
                if (provider.ActiveAbility?.Presentation.Effect is { Graphics.OriginalEffect: { } native } presentation)
                {
                    Assert.Equal(expectedEffect, native.RequestedEffect);
                    if (expectedEffect == 116 && presentation.Invoked && provider.EffectVisual is { } visual)
                    {
                        Assert.Equal((presentation.Stage.Groups[0].Flags & 2) == 0, visual.HideArena);
                        if (visual.HideArena && !guardianArenaHidden)
                        {
                            CheckArenaVisibility(renderer, host, visual);
                            guardianArenaHidden = true;
                        }
                        guardianArenaRevealed |= guardianArenaHidden && !visual.HideArena && !presentation.Complete;
                    }
                }
                if (provider.LeasedCamera is { } camera)
                {
                    firstGuardianCamera ??= camera;
                    guardianCameraMoved |= camera != firstGuardianCamera;
                    Assert.Equal(camera, host.GuestRenderCameraOutput);
                    Assert.NotNull(camera.Basis);
                    Assert.True(camera.FocalLength is > 0);
                }
                else if (firstGuardianCamera is not null && provider.Invocation is null && !hostCameraRestored)
                {
                    Assert.Equal(host.RenderCameraOutput, host.GuestRenderCameraOutput);
                    Ff7BattleRenderFrame returned = Frame(host, provider);
                    CrossoverFf8BattleActorVisual caster = Assert.Single(returned.Guests);
                    renderer.Render(gpu, 320, 240, returned with { Guests = [caster with { ShadowSuppressed = true }] });
                    Microsoft.Xna.Framework.Color[] withCaster = GpuTestDevice.Read(gpu.Target);
                    renderer.Render(gpu, 320, 240, returned with { Guests = [] });
                    Microsoft.Xna.Framework.Color[] withoutCaster = GpuTestDevice.Read(gpu.Target);
                    Assert.NotEmpty(withCaster.Where((pixel, index) => pixel.R != withoutCaster[index].R || pixel.G != withoutCaster[index].G || pixel.B != withoutCaster[index].B));
                    hostCameraRestored = true;
                }
            }
            if (provider.EffectVisual is not { } effect || effect.Draws.IsEmpty && effect.Ordering is not { Packets.Count: > 0 } && effect.StageColor is null)
            {
                return;
            }
            eligibleCallbacks++;
            bool zombieAge45 = name == "Zombie" && provider.ActiveAbility?.Presentation.Effect?.Graphics.OriginalEffect is { Pools.Length: > 1 } zombie && zombie.Pools[1].Slots.Any(task => (task.Flags & 1) != 0 && task.ReadWord(12) == 46);
            if ((eligibleCallbacks - 1) % 64 != 0 && !zombieAge45)
            {
                return;
            }
            renderedCallbacks++;
            string before = JsonSerializer.Serialize(host.Capture());
            string random = JsonSerializer.Serialize(provider.CurrentCrtRandom);
            CrossoverGuestFireHostState? invocation = provider.ActiveAbility;
            capture.Prepare(effect.Ordering?.Packets.Select(packet => packet.PilotGeometry?.ForeignSurface?.Material).OfType<INativeBattleForeignMaterial>() ?? []);
            foreach (NativeBattleArenaCaptureMaterial image in requireArenaCapture ? effect.Ordering?.Packets.Select(packet => packet.PilotGeometry?.ForeignSurface?.Material).OfType<NativeBattleArenaCaptureMaterial>() ?? [] : [])
            {
                NativeBattleForeignRenderMaterial material = capture.Resolve(image);
                Assert.Contains(material.Material.Texture!.Pixels, pixel => pixel.R != 0 || pixel.G != 0 || pixel.B != 0);
                arenaImageRendered = true;
            }
            Ff7BattleRenderFrame frame = Frame(host, provider);
            foreach ((int width, int height) in new[] { (320, 240), (640, 360) })
            {
                ValidatingRenderer validation = new(gpu);
                try
                {
                    renderer.Render(validation, width, height, frame);
                }
                catch (Exception error)
                {
                    output.WriteLine($"{name}: render failure at actual host tick {host.Tick}, eligible visual callback {eligibleCallbacks}, {width}x{height}.");
                    Exception cause = error.GetBaseException();
                    foreach (object key in cause.Data.Keys)
                    {
                        output.WriteLine($"{key}: {cause.Data[key]}");
                    }
                    throw;
                }
                Microsoft.Xna.Framework.Color[] full = GpuTestDevice.Read(gpu.Target);
                submittedTriangles += validation.Triangles;
                renderer.Render(gpu, width, height, frame with { GuestEffectLayers = [], SuppressArenaPrimitives = new HashSet<NativeBattleArenaPrimitiveId>() });
                Microsoft.Xna.Framework.Color[] control = GpuTestDevice.Read(gpu.Target);
                int changed = full.Where((pixel, index) => pixel.R != control[index].R || pixel.G != control[index].G || pixel.B != control[index].B).Count();
                maximumChanges[(width, height)] = Math.Max(maximumChanges.GetValueOrDefault((width, height)), changed);
                if (changed > 16)
                {
                    visibleSizes.Add((width, height));
                }
                if (zombieAge45 && effect.Ordering is { } ordering)
                {
                    NativeBattleLogicalPacket[] overlay = ordering.Packets.Where(packet => packet.PilotGeometry?.ForeignSurface is not null).ToArray();
                    Assert.NotEmpty(overlay);
                    HashSet<NativeBattlePrimitiveReference> omitted = overlay.Select(packet => NativeBattlePrimitiveProcess.NormalizeCommonReference(packet.Reference)).ToHashSet();
                    NativeBattleLogicalOrdering withoutOverlay = new(ordering.Table.ToImmutableArray(), ordering.Proxies.ToImmutableArray(), ordering.Packets.Select(packet => omitted.Contains(NativeBattlePrimitiveProcess.NormalizeCommonReference(packet.Reference)) ? packet with { Words = RemoveCommands(packet.Words) } : packet).ToImmutableArray(), ordering.ProxyCursor, ordering.TableBuffer, ordering.OtherTable?.ToImmutableArray());
                    NativeBattleEffectMemory memory = effect.Memory!;
                    gpu.Begin(width, height, new(0, 0, 0, 1), 0);
                    int withWaveTriangles = effect.Draw(gpu, host.GuestRenderCameraOutput, width, height);
                    gpu.End();
                    Microsoft.Xna.Framework.Color[] withWave = GpuTestDevice.Read(gpu.Target);
                    gpu.Begin(width, height, new(0, 0, 0, 1), 0);
                    int withoutWaveTriangles = effect.Renderer.DrawOrdering(gpu, withoutOverlay, memory.Textures!, width, height, effect.Scale, ReadControlPacket);
                    withoutWaveTriangles += effect.Renderer.Draw(gpu, effect.Draws, effect.Textures, CrossoverNativeSpriteRenderer.Camera(host.GuestRenderCameraOutput, effect.OriginToHost), width, height, effect.Scale);
                    gpu.End();
                    Microsoft.Xna.Framework.Color[] withoutWave = GpuTestDevice.Read(gpu.Target);
                    int overlayChanges = withWave.Where((pixel, index) => pixel.R != withoutWave[index].R || pixel.G != withoutWave[index].G || pixel.B != withoutWave[index].B).Count();
                    Assert.True(withWaveTriangles > withoutWaveTriangles);
                    Assert.True(overlayChanges > 0, $"The original Zombie age45 overlay must affect host pixels at {width}x{height}.");
                    zombieOverlayRendered = true;

                    byte[] ReadControlPacket(NativeBattlePrimitiveReference reference, int count)
                    {
                        byte[] bytes = reference.Bank == "20DFAB8" ? memory.Arena!.Read(reference.ByteOffset, count) : (memory.PrimitiveProcess! with { PacketBank = reference.Bank, PacketBuffer = reference.Buffer }).ReadCommonPacket(reference.ByteOffset, count);
                        if (count > 4 && omitted.Contains(NativeBattlePrimitiveProcess.NormalizeCommonReference(reference)))
                        {
                            uint header = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
                            Array.Clear(bytes, 4, bytes.Length - 4);
                            Assert.Equal(header, BinaryPrimitives.ReadUInt32LittleEndian(bytes));
                        }
                        return bytes;
                    }
                }
            }
            Assert.Equal(before, JsonSerializer.Serialize(host.Capture()));
            Assert.Equal(random, JsonSerializer.Serialize(provider.CurrentCrtRandom));
            Assert.Same(invocation, provider.ActiveAbility);
        }
    }

    private sealed class IfritMeteorObservation
    {
        private const ushort FallingMeteorId = 5000;
        private const uint ArenaAddress = 0x20DFAB8;
        private const uint ProgramAddress = 0x2798A68;
        private int? fallingSlot;
        private int? meshSlot;
        private uint? meshShape;
        private bool retired;
        private int approachCallbacks;
        private int descentCallbacks;
        private int cameraChanges;
        private long previousCallback = -1;
        private (int Y, int Z)? previousPosition;
        private (int Y, int Z) previousVelocity;
        private NativeBattleCameraProjection? previousProjection;

        public void Observe(Ff7BattleSession host, CrossoverGuestHostActions provider)
        {
            if (provider.ActiveAbility is not { Presentation: { Effect: { Invoked: true, Complete: false } effect } presentation } active ||
                effect.Graphics.OriginalEffect?.ReturnedDescriptor is not > 0 ||
                effect.Memory is not { Arena: { } arena, ScriptedEffects: { } core } ||
                previousCallback == effect.Graphics.Callback)
            {
                return;
            }
            previousCallback = effect.Graphics.Callback;
            uint program = ReadDword(ProgramAddress);
            uint bank = ReadDword(ReadDword(0x27973EC) + 0x90);
            int? meteorSlot = null;
            int? geometrySlot = null;
            Span<byte> id = stackalloc byte[2];
            Span<bool> known = stackalloc bool[2];
            foreach (byte entry in core.Read(0x2797454, 128).TakeWhile(entry => entry != 255))
            {
                int slot = entry & 127;
                uint pc = unchecked((uint)arena.ReadInt32(SlotOffset(slot))) - program;
                // The meteor mesh is the controller's granddaughter. It resolves the ancestor
                // matrix via selector FFFE and retains the same shape through the two shots.
                if (pc is 0x1058 or 0x105E or 0x1066)
                {
                    Assert.Equal(FallingMeteorId, arena.ReadUInt16(SlotOffset(slot) + 0x16));
                    Assert.Equal((ushort)0xFFFE, arena.ReadUInt16(SlotOffset(slot) + 0x9C));
                    Assert.Null(geometrySlot);
                    geometrySlot = slot;
                }
                if (pc is not (0xFF4 or 0xFFA or 0x1002))
                {
                    continue;
                }
                arena.ReadWithKnownness(SlotOffset(slot) + 0x12, id, known);
                Assert.True(known[0] && known[1]);
                Assert.Equal(FallingMeteorId, BinaryPrimitives.ReadUInt16LittleEndian(id));
                Assert.Null(meteorSlot);
                meteorSlot = slot;
            }
            if (meteorSlot is not int released)
            {
                retired |= fallingSlot is not null;
                return;
            }
            Assert.False(retired, "Ifrit's falling controller must not respawn after retirement.");
            Assert.True(NativeBattleIfritContinuation.HasReachedFinale(core));
            fallingSlot ??= released;
            Assert.Equal(fallingSlot.Value, released);
            // The authored 1C11 operands control translation lanes 3–5.
            int positionY = arena.ReadInt32(SlotOffset(released) + 0x60) >> 16;
            int positionZ = arena.ReadInt32(SlotOffset(released) + 0x64) >> 16;
            int velocityY = arena.ReadInt32(SlotOffset(released) + 0x78) >> 16;
            int velocityZ = arena.ReadInt32(SlotOffset(released) + 0x7C) >> 16;
            if (previousPosition is { } position)
            {
                Assert.Equal((position.Y + previousVelocity.Y, position.Z + previousVelocity.Z), (positionY, positionZ));
            }
            previousPosition = (positionY, positionZ);
            previousVelocity = (velocityY, velocityZ);
            if ((velocityY, velocityZ) == (1536, -768))
            {
                Assert.Equal(0, descentCallbacks);
                approachCallbacks++;
            }
            else
            {
                Assert.Equal((2048, -1024), (velocityY, velocityZ));
                descentCallbacks++;
            }

            int index = Assert.IsType<int>(geometrySlot);
            meshSlot ??= index;
            Assert.Equal(meshSlot.Value, index);
            uint shape = unchecked((uint)arena.ReadInt32(SlotOffset(index) + 0xD8));
            Assert.NotEqual(0u, shape);
            meshShape ??= shape;
            Assert.Equal(meshShape.Value, shape);
            NativeBattleLogicalOrdering ordering = Assert.IsType<NativeBattleLogicalOrdering>(provider.EffectVisual?.Ordering);
            NativeBattleLogicalPacket[] faces = ordering.Packets
                .Where(packet => packet.Pilot.Identity is { Effect: 201 } identity && identity.Bank == bank && identity.Slot == index).ToArray();
            Assert.NotEmpty(faces);
            Assert.Equal(faces.Length, faces.Select(face => face.Pilot.Identity).Distinct().Count());
            HashSet<NativeBattlePrimitiveReference> faceReferences = faces.Select(face => NativeBattlePrimitiveProcess.NormalizeCommonReference(face.Reference)).ToHashSet();
            Assert.Equal(faces.Length, ordering.Proxies.Count(proxy => faceReferences.Contains(NativeBattlePrimitiveProcess.NormalizeCommonReference(proxy.Packet))));
            NativeBattleCameraProjection projection = Assert.IsType<NativeBattleCameraProjection>(presentation.RenderProjection);
            SceneCameraPlacement camera = host.GuestRenderCameraOutput;
            Assert.Equal(projection.FocalLength, camera.FocalLength);
            NativeBattleActionMatrix view = Assert.IsType<NativeBattleActionMatrix>(projection.View);
            Assert.True(Matrix4x4.Invert(active.Placement.Matrix, out Matrix4x4 hostToOrigin));
            Vector3 eye = Vector3.Transform(camera.Position, hostToOrigin);
            Assert.InRange(MathF.Abs(ViewCoordinate(0, view.X)), 0, 0.1f);
            Assert.InRange(MathF.Abs(ViewCoordinate(3, view.Y)), 0, 0.1f);
            Assert.InRange(MathF.Abs(ViewCoordinate(6, view.Z)), 0, 0.1f);

            if (previousProjection is not null && projection != previousProjection)
            {
                cameraChanges++;
            }
            previousProjection = projection;

            float ViewCoordinate(int row, int translation) => Vector3.Dot(new Vector3(view.Rotation[row], view.Rotation[row + 1], view.Rotation[row + 2]), eye) / 4096f + translation;
            uint ReadDword(uint address) => BinaryPrimitives.ReadUInt32LittleEndian(core.Read(address, 4));
            int SlotOffset(int slot) => checked((int)(bank - ArenaAddress) + 0x100 * slot);
        }

        public void Verify(ITestOutputHelper output)
        {
            Assert.True(retired, "The falling controller must retire at impact.");
            Assert.Equal(9, approachCallbacks);
            Assert.Equal(16, descentCallbacks);
            Assert.True(cameraChanges > 0, "The host must advance the camera projection during Ifrit's meteor shot.");
            output.WriteLine($"Ifrit controller slot {fallingSlot}, mesh slot {meshSlot}; {approachCallbacks} approach and {descentCallbacks} descent geometry callbacks, {cameraChanges} camera changes.");
        }
    }

    private static ImmutableArray<uint> RemoveCommands(ImmutableArray<uint> words)
    {
        uint[] result = new uint[words.Length];
        result[0] = words[0];
        return result.ToImmutableArray();
    }

    internal static Ff7BattleRenderFrame Frame(Ff7BattleSession host, CrossoverGuestHostActions provider)
    {
        MethodInfo actorVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", BindingFlags.Static | BindingFlags.NonPublic)!;
        Ff7BattleActorVisual[] actors = host.Actors.Where(actor => actor.Actor.Slot != 0 && host.IsActorPresentationReady(actor.Actor.Slot) && !provider.SuppressForeignActor(actor.Actor.Slot)).Select(actor =>
        {
            int slot = actor.Actor.Slot;
            return ((Ff7BattleActorVisual)actorVisual.Invoke(null, [host, actor])!) with { Slot = slot, PresentationTransform = provider.ReadForeignPlacement(slot), ShadowSuppressed = provider.SuppressForeignShadow(slot), NativeColor = provider.ReadForeignColor(slot) };
        }).ToArray();
        CrossoverFf8BattleActorVisual? guest = host.IsActorPresentationReady(0) && !provider.SuppressForeignActor(0) ? provider.Visual : null;
        if (guest is not null && provider.ReadForeignPlacement(0) is { } placement)
        {
            guest = guest with { OriginToHost = guest.OriginToHost * placement, ShadowSuppressed = provider.SuppressForeignShadow(0), NativeColor = provider.ReadForeignColor(0) };
        }
        HashSet<NativeBattleArenaPrimitiveId> suppressed = provider.ArenaReplacements.SelectMany(replacement => replacement.Geometry.Faces).Select(face => face.Id).ToHashSet();
        suppressed.UnionWith(provider.SuppressedArenaPrimitives);
        return new(host.GuestRenderCameraOutput, actors)
        {
            Guests = guest is null ? [] : [guest with { HostSlot = 0 }],
            GuestEffectLayers = provider.EffectVisual is { } effect ? [effect] : [],
            SuppressArenaPrimitives = suppressed,
            Hitmarks = host.Hitmarks,
            SecondaryEffects = host.SecondaryEffects,
            PrimaryEffects = host.PrimaryEffects,
            StageFade = host.RenderStageFade
        };
    }

    internal sealed class ValidatingRenderer(GpuTriangleRenderer renderer) : ITriangleRenderer, ILineRenderer, IFramebufferCaptureRenderer
    {
        public int Triangles { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            renderer.Begin(width, height, clearColor, clearDepth);
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            AssertVertex(a);
            AssertVertex(b);
            AssertVertex(c);
            Triangles++;
            renderer.Draw(a, b, c, material);
        }

        public void End()
        {
            renderer.End();
        }

        public void DrawLine(in TriangleVertex a, in TriangleVertex b, in TriangleMaterial material)
        {
            AssertVertex(a);
            AssertVertex(b);
            renderer.DrawLine(a, b, material);
        }

        public bool TryCaptureArgb(out uint[] pixels)
        {
            return renderer.TryCaptureArgb(out pixels);
        }

        public bool TryCaptureArgb(int sourceWidth, int sourceHeight, PixelBounds sourceBounds, int destinationWidth, int destinationHeight, out uint[] pixels)
        {
            return renderer.TryCaptureArgb(sourceWidth, sourceHeight, sourceBounds, destinationWidth, destinationHeight, out pixels);
        }

        private static void AssertVertex(in TriangleVertex vertex)
        {
            Assert.True(float.IsFinite(vertex.Position.X) && float.IsFinite(vertex.Position.Y) && float.IsFinite(vertex.Depth), $"The original producer must submit finite host coordinates and depth: {vertex}.");
            Assert.True(float.IsFinite(vertex.Uv.X) && float.IsFinite(vertex.Uv.Y), "The original producer must submit finite texture coordinates.");
            Assert.True(float.IsFinite(vertex.ReciprocalW), "The original producer must submit a finite perspective divisor.");
        }
    }
}
