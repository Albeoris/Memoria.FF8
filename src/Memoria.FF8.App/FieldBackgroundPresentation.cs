using System.Collections.ObjectModel;
using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Retains the accepted placement for an unchanged field resource and live camera inputs.</summary>
internal sealed class FieldBackgroundPresentation
{
    private Inputs inputs;
    private BackgroundScrollSettings?[] settings = [];
    private BackgroundScrollPosition?[] positions = [];
    private BackgroundScrollFrame? accepted;
    private int? acceptedCameraActor;

    public void Reset()
    {
        accepted = null;
        inputs = default;
        Array.Clear(settings);
        Array.Clear(positions);
        acceptedCameraActor = null;
    }

    public BackgroundScrollFrame Read(FieldAssets field, long resourceRevision, SceneEventState scene, IReadOnlyList<ActorState> actors, out int? cameraActorId)
    {
        ActorState? leader = NativeFieldPartyBinding.ResolveActor(scene, actors, 0);
        var position = leader is null ? default(Vector3?) : new Vector3(leader.X, leader.Y, leader.Z);
        var scriptPosition = leader?.NativeScriptMovement is { } motion ? (motion.FixedX, motion.FixedY, motion.FixedZ) : ((int, int, int)?)null;
        Inputs current = new(field, resourceRevision, scene, scene.CameraIndex, scene.PresentationCameraRevision, scene.NativeFieldInitialization, scene.NativeFieldLoadVersion, scene.NativeActorLayoutVersion, scene.ActorBackgroundScroll, scene.NativePlayerPosition, leader, position, scriptPosition);
        if (accepted is not null && ReferenceEquals(inputs.Field, field) && inputs == current && SameRows(settings, scene.BackgroundScrollLayers) && SameRows(positions, scene.BackgroundScrollPositions))
        {
            cameraActorId = acceptedCameraActor;
            return accepted;
        }

        BackgroundScrollFrame? scroll = ActorBackgroundScrollCertificate.Prepare(field, scene);
        cameraActorId = scroll is not null ? scene.ActorBackgroundScroll!.ObjectId : null;
        if (scroll is null)
        {
            scroll = DirectBackgroundScrollCertificate.Prepare(field, scene);
            if (scroll is null)
            {
                scroll = NativeWrappedBackgroundScrollCertificate.Prepare(field, scene, actors) ?? NormalCameraCertificate.Prepare(field, scene, actors);
                cameraActorId = leader?.ObjectId;
            }
        }
        if (scroll is null)
        {
            throw new NotSupportedException("Field rendering requires a supported current native camera contract.");
        }
        Dictionary<int, short> scales = field.Background.Select(tile => tile.Layer).Distinct().ToDictionary(layer => layer, layer => layer <= scene.CameraIndex ? (short)256 : scene.BackgroundScrollLayers.GetValueOrDefault(layer)?.ScaleX ?? (short)256);
        scroll = scroll with { LayerScales = new ReadOnlyDictionary<int, short>(scales) };

        if (CaptureRows(scene.BackgroundScrollLayers, ref settings) && CaptureRows(scene.BackgroundScrollPositions, ref positions))
        {
            inputs = current;
            accepted = scroll;
            acceptedCameraActor = cameraActorId;
        }
        else
        {
            // The certificates own unsupported row reporting. A frame outside
            // the native row stores cannot qualify for reuse.
            accepted = null;
        }
        return scroll;
    }

    private static bool SameRows<T>(T?[] saved, Dictionary<int, T> current) where T : class
    {
        if (saved.Length != 8)
        {
            return false;
        }
        int count = 0;
        for (int layer = 0; layer < saved.Length; layer++)
        {
            if (current.TryGetValue(layer, out T? value))
            {
                count++;
            }
            if (!ReferenceEquals(saved[layer], value))
            {
                return false;
            }
        }
        return count == current.Count;
    }

    private static bool CaptureRows<T>(Dictionary<int, T> source, ref T?[] destination) where T : class
    {
        if (destination.Length != 8)
        {
            destination = new T?[8];
        }
        else
        {
            Array.Clear(destination);
        }
        foreach ((int layer, T value) in source)
        {
            if ((uint)layer >= (uint)destination.Length || value is null)
            {
                return false;
            }
            destination[layer] = value;
        }
        return true;
    }

    private readonly record struct Inputs(object Field, long ResourceRevision, SceneEventState Scene, int CameraIndex, long CameraRevision, NativeFieldInitializationProof? Initialization, int LoadVersion, int ActorLayout, NativeActorBackgroundScroll? ActorScroll, FieldFixedPosition? PlayerPosition, ActorState? Leader, Vector3? LeaderPosition, (int X, int Y, int Z)? ScriptPosition);
}
