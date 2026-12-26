using System.Numerics;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    private static void TestLandmarks(Ff9Resources resources)
    {
        Ff9Session session = Vehicle(resources, 3);
        WorldResources world = session.World!;
        Require(world.TwisterActive && !resources.LoadWorld(9002, 1, 4990).TwisterActive, "scenario deactivates the tornado");
        foreach (WorldEffect effect in Enum.GetValues<WorldEffect>())
        {
            WorldEffectModel model = world.EffectModel(effect);
            Require(model.Mesh.Texture != null && model.Mesh.Indices.Length >= 6 && model.Pass.QueueIndex is 2000 or 3000, $"world model and pass {effect}");
        }
        Require(world.EffectModel(WorldEffect.Twister).Pass.Blend == "One SrcAlpha", "twister blending");
        Require(world.Landmarks.Track(0, 9600, 1) == 95 && world.Landmarks.Track(0, 9890, 1) == 96 && world.Landmarks.Track(0, 11090, 4) == 45, "regional world music");

        FieldActor actor = session.State.Actors[session.Machine.ControlId];
        WorldSoundSource current = world.Landmarks.Sources[1];
        actor.Position = new Vector3(current.X - 5 * 256, -1200, current.Z + 15 * 256);
        Require(session.WorldPosition?.Terrain.Topography == 23, "current surface");
        float z = actor.Position.Z;
        Advance(session, game => game.State.Frame >= 11, 2);
        Require(actor.Position.Z == z + 152, "local current displacement");

        Ff9Session aircraft = Vehicle(resources, 8);
        WorldSoundSource quake = world.Landmarks.Sources[2];
        aircraft.State.Actors[aircraft.Machine.ControlId].Position = new Vector3(quake.X, -3000, quake.Z);
        Ff9Session restored = Ff9Session.Restore(resources, aircraft.Capture());
        List<FieldSound> sounds = [];
        restored.Sound += sounds.Add;
        Advance(restored, game => game.State.Frame >= 12, 4);
        Require(sounds.Contains(new FieldSound(0, 112, 0, 0, 0)) && sounds.Contains(new FieldSound(0xd000, 1364, 0, 127, 0)) && sounds.Contains(new FieldSound(0xd301, 1365, 0, 60, 63)), "restored aircraft sound and music");
        Require(sounds.Contains(new FieldSound(0xd000, 893, 2048, 127, 0)) && sounds.Contains(new FieldSound(0x9201, 894, 1024, 127, 0)), "local sound channels and volume");
        Require(restored.Progress.World!.CameraShake.LengthSquared() is > 0 and < 0.17f && restored.TryWorldCamera(out WorldCamera first) && restored.TryWorldCamera(out WorldCamera second) && first == second, "local camera shake remains stable on redraw");
        restored.State.Actors[restored.Machine.ControlId].Position += new Vector3(63 * 256, 0, 0);
        Advance(restored, game => game.State.Frame >= 13, 2);
        Require(restored.Progress.World.CameraShake == Vector3.Zero && sounds.Contains(new FieldSound(0x5100, 893, 2048, 0, 0)), "leaving the local sound region");

        Ff9Session late = Vehicle(resources, 9, 11100);
        Require(!late.World!.TwisterActive && late.Progress.World!.Storm?.Bolts.Length == 10, "final world effects");
        late.State.Actors[late.Machine.ControlId].Position = new Vector3(196745, -2500, -81969);
        Advance(late, game => game.State.Frame >= 30, 35);
        Require(late.TryWorldCamera(out WorldCamera camera) && camera.Eye.Y > 40, "raised camera in the final zone");
        Ff9Session saved = Ff9Session.Restore(resources, late.Capture());
        for (int i = 0; i < 9; i++)
        {
            late.Tick();
            saved.Tick();
        }
        Require(saved.Capture().AsSpan().SequenceEqual(late.Capture()), "restored arcs and lightning");
        late.Progress.World!.Storm!.Bolts[0].Age = 33;
        RejectInvalid(() => Ff9Session.Restore(resources, late.Capture()));
    }
}
