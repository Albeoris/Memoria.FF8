using Memoria.FF8.Runtime;
using Memoria.FF8.Assets;

namespace Memoria.FF8;

internal readonly record struct WorldVehicleSoundFrame(int EntityType, int GraphicsSpeed, int Height, byte? GroundType)
{
    public short CameraPitch { get; init; }
    public int? RailVolume { get; init; }

    public static WorldVehicleSoundFrame FromWorld(WorldState world, int graphicsSpeed)
    {
        int entity = world.NativeFootRuntime?.EntityType ?? world.NativeCarRuntime?.EntityType ?? (world.NativeRagnarokRuntime is not null ? 50 : world.NativeGardenRuntime is not null ? 48 : -1);
        entity = world.NativeScriptedRuntime?.Path.EntityType ?? world.NativeTrainRuntime?.EntityType ?? entity;
        WorldRailSoundSelection selection = new();
        NativeWorldPathProjectionCertificate? cachedContext = null;
        NativeStationTrainProcess? station = world.NativeFootRuntime?.StationTrainProcess;
        NativeWorldPathPosition playerPosition = station is { ProjectionCamera: null } && world.NativeFootRuntime?.StationTrains is { } sourceTrain ? sourceTrain.BodyPosition : new(world.X, world.NativeHeight, -world.Z);
        NativeNormalFootObjectProcess? ordinary = world.NativeFootRuntime?.NormalObjects ?? world.NativeCarRuntime?.ObjectProcess ?? world.NativeFootRuntime?.ParkedCar?.Car.ObjectProcess;
        NativeWorldBackgroundRailState? background = world.NativeChocoboRuntime?.Objects.BackgroundRails ?? world.NativeGardenRuntime?.BackgroundRails ?? world.NativeRagnarokRuntime?.BackgroundRails ?? world.NativeCarRuntime?.GardenObjects?.BackgroundRails ?? world.NativeCarRuntime?.RagnarokObjects?.BackgroundRails ?? world.NativeFootRuntime?.ParkedCar?.Car.GardenObjects?.BackgroundRails ?? world.NativeFootRuntime?.ParkedCar?.Car.RagnarokObjects?.BackgroundRails;
        if (world.NativeScriptedRuntime is { Path: var path })
        {
            Add(path.Presentation, path.Speed, path.MaximumSpeed);
        }
        else if (world.NativeTrainRuntime is { } train)
        {
            AddBank(train.Primary);
            AddBank(train.Alternate);
        }
        else if (station is not null)
        {
            AddBank(station.Primary);
            AddBank(station.Alternate);
        }
        else if (ordinary is not null)
        {
            AddBank(ordinary.Primary, ordinary.PrimaryDistanceSquared);
            AddBank(ordinary.Alternate, ordinary.AlternateDistanceSquared);
        }
        else if (background is not null)
        {
            AddBank(background.Primary, background.PrimaryDistanceSquared);
            AddBank(background.Alternate, background.AlternateDistanceSquared);
        }
        short pitch = world.NativeScriptedRuntime is { Path.Camera.Eye: not null } scripted ? NativeTrainCameraGeometry.Evaluate(scripted.Path.Camera).Pitch : (short)0;
        return new(entity, graphicsSpeed, world.NativeHeight, world.GroundType) { CameraPitch = pitch, RailVolume = selection.Volume };

        void AddBank(NativeTrainRailBank? bank, uint? distance = null)
        {
            if (bank is not null)
            {
                Add(bank.Presentation, bank.Speed, 100, distance);
            }
        }

        void Add(System.Collections.Immutable.ImmutableArray<NativeWorldPathNodePresentation> presentation, int speed, int maximumSpeed, uint? distance = null)
        {
            if (presentation.IsDefaultOrEmpty || presentation[0].Projection is not { } first)
            {
                return;
            }
            NativeWorldPathProjectionCertificate context = cachedContext ??= first.Camera.FootState is { } foot ? NativeWorldPathProjectionCertificate.CreateFoot(foot) : NativeWorldPathProjectionCertificate.Create(first.Camera, first.Origin, world.NativeFootRuntime?.StationTrains?.EntityType ?? checked((byte)entity));
            bool firstNodeNear = context.IsNear(first.Source);
            if (firstNodeNear)
            {
                selection.Consider(firstNodeNear, distance ?? WorldRailGeometry.DistanceSquared(presentation, context.RelativeWords(playerPosition), context), maximumSpeed, speed);
            }
        }
    }
}

internal struct WorldRailSoundSelection
{
    private uint? distanceSquared;
    private int maximumSpeed;
    private int speed;

    public readonly int? Volume => distanceSquared is { } distance ? Math.Clamp(((int)Math.Sqrt(0x7FFFFFF - distance) >> 7) - ((maximumSpeed - speed) >> 2), 0, 127) : null;

    public void Consider(bool firstNodeNear, uint distance, int maximum, int current)
    {
        if (firstNodeNear && distance < (distanceSquared ?? 0x7FFFFFF))
        {
            distanceSquared = distance;
            maximumSpeed = maximum;
            speed = current;
        }
    }
}

internal sealed partial class FieldAudioPresentation
{
    internal void PresentWorldVehicleSounds(WorldVehicleSoundFrame? frame)
    {
        TryOutput(() =>
        {
            // Native542620 updates the dedicated world slots after movement and late transfers.
            UpdateWorldVehicleSound(4, 10059, frame is { EntityType: >= 64 and <= 66 } scripted ? Math.Clamp(127 - ((Math.Abs((int)scripted.CameraPitch) >> 6) >> 1), 90, 126) : null);
            if (frame is null)
            {
                StopVoice(-107);
            }
            else if (frame.Value.RailVolume is not null || voices.ContainsKey(-107))
            {
                if (!voices.ContainsKey(-107))
                {
                    PlayPresentationSound(500003, -107, volume: 0, isAmbient: true);
                }
                if (voices.TryGetValue(-107, out Voice? rail))
                {
                    float current = rail.VolumeRamp?.Value ?? rail.Volume;
                    if (rail.VolumeRamp is { } ramp)
                    {
                        ramp.Retarget(current, frame.Value.RailVolume ?? 0, 200);
                    }
                    else
                    {
                        rail.VolumeRamp = SoundRamp(current, frame.Value.RailVolume ?? 0, 200);
                    }
                }
            }
            UpdateWorldVehicleSound(5, 10058, frame is { EntityType: >= 32 and <= 38 or 132 } car ? Math.Clamp((car.GraphicsSpeed >> 1) + 60, 0, 127) : null);
            UpdateWorldVehicleSound(12, 500001, frame is { EntityType: 39 or 40 } alternateCar ? Math.Clamp((alternateCar.GraphicsSpeed >> 1) + 60, 0, 127) : null);
            UpdateWorldVehicleSound(6, 500002, frame is { EntityType: 50 } ragnarok ? Math.Clamp((ragnarok.GraphicsSpeed >> 2) + 80, 0, 127) : null);
            UpdateWorldVehicleSound(8, 500004, frame is { EntityType: 48 } garden ? Math.Clamp((garden.GraphicsSpeed >> 1) + 60, 0, 127) : null);
            UpdateWorldVehicleSound(9, 500005, frame is { EntityType: 48, GroundType: 33 or 34 } wake ? Math.Clamp((wake.Height >> 2) + 64, 0, 127) : null);
        });
    }

    private void UpdateWorldVehicleSound(int slot, uint effect, int? volume)
    {
        int voice = -100 - slot;
        if (volume is null)
        {
            StopVoice(voice);
            return;
        }
        if (!voices.TryGetValue(voice, out Voice? active))
        {
            PlayPresentationSound(effect, voice, volume: (uint)volume.Value, isAmbient: true);
            return;
        }
        active.Volume = volume.Value;
        active.VolumeRamp = null;
        int gain = OutputGain(Catalog.SoundVolume(volume.Value), soundPreference);
        active.Primary.Volume(gain);
        active.Loop?.Volume(gain);
    }
}
