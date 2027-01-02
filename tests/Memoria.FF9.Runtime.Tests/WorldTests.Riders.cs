using System.Numerics;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    private static void TestRider(Ff9Resources resources)
    {
        Ff9Session session = Vehicle(resources, 6);
        WorldRider rider = session.World!.Rider;
        Require(rider.FrameCount(5, 5, 8132, 1) == 30 && rider.FrameCount(5, 5, 8134, 1) == 10 && rider.FrameCount(5, 5, 4991, 1) == 20, "flying mount frame counts");
        Require(rider.FrameCount(12, 12, 8151, 1) == 30 && rider.FrameCount(12, 12, 8148, 1) == 11 && rider.FrameCount(12, 12, 4724, 14) == 20 && rider.FrameCount(12, 12, 4724, 13) == 13, "rider animation lengths");
        Require(rider.Offset(12, 6, 7, 4724, 0) == new Vector3(0, 0.60619f, 0) && rider.Offset(12, 6, 7, 4724, 10) == new Vector3(0, 0.41125f, 0) && !rider.Offset(12, 6, 7, 4724, 11).HasValue, "animated seat height and held translation");
        Require(rider.Offset(12, 6, 7, 8148, 0) == new Vector3(0, -0.35f, 0) && rider.Offset(12, 5, 7, 8148, 0) == Vector3.Zero, "mount and animation selection");

        UnityAnimationClip clip = resources.ReadAnimation(rider.Animation);
        FieldAnimationState animation = new() { Clip = rider.Animation, Frame = 10, FrameCount = 20 };
        Require(clip.FrameCount == 20 && animation.SampleTime(clip, 4) == clip.DurationSeconds / 2, "event frame counts include the last key");
        animation.FrameCount = 30;
        Require(animation.SampleTime(clip, 4) == 10f / 30 * clip.DurationSeconds, "event frame count overrides clip length");
        animation.Clip = -1;
        Require(animation.SampleTime(clip, 30) == clip.DurationSeconds / 2, "idle pose without active playback");

        FieldActor passenger = session.State.Actors[5];
        FieldActor mount = session.State.Actors[session.Machine.ControlId];
        passenger.ParentId = session.Machine.ControlId;
        passenger.ParentBone = 255;
        passenger.ParentOffset = new Vector3(512);
        mount.Position = new Vector3(1200 * 256, -8500, -759 * 256);
        session.Tick(new FieldInput(Ff9Session.ConfirmButton, 1));
        Require(passenger.Position == mount.Position && passenger.Animation.FrameCount == 20, "world attachment follows the actor root without a field bone");
        Ff9Session resumed = Ff9Session.Restore(resources, session.Capture());
        Advance(resumed, game => game.State.Frame >= 12, 3);
        Require(resumed.State.Actors[5].Position == resumed.State.Actors[resumed.Machine.ControlId].Position && resumed.State.Actors[5].Position != mount.Position, "attached actor follows the first resumed step");
    }
}
