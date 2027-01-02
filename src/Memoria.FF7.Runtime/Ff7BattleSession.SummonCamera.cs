using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleSummonPresentation BeginModelCamera(Ff7BattleActionState action, Ff7BattleSummonPresentation summon, byte attack, int cinematicAge)
    {
        ushort targets = action.Command.TargetMask;
        Ff7BattleCameraPoint center = TargetRootCenter(targets);
        int x = 0;
        if (attack == 0x61)
        {
            int target = SummonTarget(targets, 0);
            center = CameraJoint(target, animations!.JointSelector(ActorModel(target), 0));
            x = center.X;
        }
        int actorZ = (int)VisualPlacement(action.Command.ActorSlot).Position.Z;
        bool reverse = attack switch
        {
            0x44 => center.Z >= actorZ,
            0x3D or 0x3E or 0x42 or 0x61 => center.Z <= actorZ,
            _ => center.Z < actorZ
        };
        int delay = attack switch
        {
            0x3D => 15 * BitOperations.PopCount(targets),
            0x45 when (targets & ~action.EffectHitMask) != 0 => 15,
            _ => 0
        };
        int distance = SummonController(attack, delay).Distance;
        int z = center.Z + (reverse ^ (attack == 0x44) ? distance : -distance);
        // Avoid drawing another camera variant when resuming an older in-flight presentation.
        bool resume = cinematicAge > 0;
        bool first = !resume && attack is not (0x44 or 0x45 or 0x47) && (random.NextCrt() & 0x100) != 0;
        return summon with
        {
            FirstCameraVariant = first,
            TargetZ = z,
            Yaw = reverse ? 0x800 : 0,
            Camera = new() { Retired = resume },
            NativeModel = summon.NativeModel! with { TargetX = x, VariableDelay = delay }
        };
    }

    private Ff7BattleSummonCameraState AdvanceSummonCamera(Ff7BattleSummonPresentation summon, byte attack, Ff7BattleSummonModelDraw? model, out Ff7BattleCameraView? view)
    {
        Ff7BattleSummonCameraState camera = summon.Camera!;
        view = null;
        if (camera.Retired)
        {
            return camera;
        }

        int sign = summon.Yaw == 0 ? 1 : -1;
        int x = summon.NativeModel?.TargetX ?? 0;
        Ff7BattleCameraPoint root = model is null ? default : Local(CameraPoint(model.Position.ToVector()));
        Ff7BattleCameraPoint joint = default;
        if (attack == 0x47 && camera.Position is { Actor: >= 0, Bone: >= 0 } previous)
        {
            joint = Local(SummonJoint(previous.Bone));
        }
        Ff7BattleSummonCameraContext context = new(attack, animations!.Placement.Angles, summon.NativeModel?.VariableDelay ?? 0, root, joint);
        IReadOnlyList<short> script = animations.ActorResources!.SummonCameras!.Script(attack, summon.FirstCameraVariant);
        camera = Ff7BattleSummonCamera.Advance(camera, script, context);
        if (!camera.Retired)
        {
            view = camera.Position.Motion == Ff7BattleSummonCameraMotion.Preserve
                ? summon.CameraView
                : new Ff7BattleCameraView(World(camera.Position), World(camera.Focus)) { FocalLength = camera.FocalLength };
            if (attack == 0x3D && summon.Age >= 274 && summon.Age < 274 + context.VariableDelay && OdinController() is { Eye: { } eye, Focus: { } target })
            {
                view = new Ff7BattleCameraView(new(eye.X, eye.Y, eye.Z), new(target.X, target.Y, target.Z)) { FocalLength = camera.FocalLength };
            }
            if (attack == 0x42 && summon.Age - 15 is >= 95 and < 110 && summon.CameraView is { } phoenixPrior)
            {
                view = PhoenixCamera(phoenixPrior, sign, camera.FocalLength);
            }
            if (attack == 0x61 && view is { } lance)
            {
                int age = summon.Age - 15;
                ushort? focal = age switch
                {
                    >= 261 and < 279 => 128,
                    >= 339 and < 354 => 256,
                    >= 279 => 512,
                    _ => camera.FocalLength
                };
                view = lance with { FocalLength = focal };
            }
        }
        return camera;

        Ff7BattleCameraPoint Local(Ff7BattleCameraPoint point) => new(unchecked((short)((point.X - x) * sign)), point.Y, unchecked((short)((point.Z - summon.TargetZ) * sign)));

        Ff7BattleCameraPoint World(Ff7BattleSummonCameraTrack track)
        {
            Ff7BattleCameraPoint point = track.Point;
            int age = summon.Age - 15;
            int shakeX = attack == 0x3B ? Ff7BattlePrimaryEffects.RamuhCameraShake(age) : 0;
            int shakeY = attack == 0x3C ? Ff7BattlePrimaryEffects.TitanShake(age) : 0;
            if (attack == 0x60 && age is >= 46 and < 76 && (age & 1) == 0)
            {
                shakeY = (age - 46) * 500 / 30 - 500;
            }
            int shakeZ = 0;
            if (attack == 0x41)
            {
                (shakeY, shakeZ) = Ff7BattlePrimaryEffects.AlexanderShake(age);
            }
            if (attack == 0x61 && age is >= 365 and < 375)
            {
                int index = age - 365;
                int offset = 200 * (4096 - index * 4096 / 10) >> 12;
                shakeY = (index & 1) == 0 ? -offset : offset;
            }
            Ff7BattleCameraPoint origin = track.Actor < 0 ? new((short)x, 0, (short)summon.TargetZ) : SummonJoint(track.Bone);
            return new(unchecked((short)(origin.X + point.X * sign + shakeX)), unchecked((short)(origin.Y + point.Y + shakeY)), unchecked((short)(origin.Z + point.Z * sign + shakeZ)));
        }

        Ff7BattleCameraPoint SummonJoint(int bone)
        {
            Ff7BattleSummonModelDraw? live = model ?? summon.Model;
            if (live is null)
            {
                return new((short)x, 0, (short)summon.TargetZ);
            }
            if (bone < 0)
            {
                return CameraPoint(live.Position.ToVector());
            }
            return CameraPoint(SummonPoint(live, bone, Vector3.Zero));
        }
    }

    private Ff7BattlePrimaryOdinController? OdinController()
    {
        if (state.PrimaryEffects is { } primary)
        {
            for (int i = 0; i < primary.Slots.Count; i++)
            {
                if (primary.Slots[i] is Ff7BattlePrimaryOdinController controller)
                {
                    return controller;
                }
            }
        }
        return null;
    }

    private Ff7BattleSummonModelDraw? jointModel;
    private int jointBone;
    private Matrix4x4 jointMatrix;

    private Vector3 ActiveSummonPoint(int bone, Vector3 local)
    {
        return Vector3.Transform(local, ActiveSummonJoint(bone));
    }

    private Matrix4x4 ActiveSummonJoint(int bone)
    {
        Ff7BattleSummonModelDraw model = state.Action?.Summon?.Model ?? throw new InvalidOperationException("FFVII summon joint requires a live model.");
        if (!ReferenceEquals(model, jointModel) || jointBone != bone)
        {
            var animation = animations!.GetSummonAnimation(model.ArchivePrefix);
            jointMatrix = BattleRigidPose.BoneTransform(animation.Model, animation.Frame(model.Clip, model.Frame), model.WorldTransform(), bone);
            jointBone = bone;
            jointModel = model;
        }
        return jointMatrix;
    }

    private Vector3 SummonPoint(Ff7BattleSummonModelDraw model, int bone, Vector3 local)
    {
        Ff7BattleSummonAnimation resource = animations!.GetSummonAnimation(model.ArchivePrefix);
        return BattleRigidPose.BonePoint(resource.Model, resource.Frame(model.Clip, model.Frame), model.WorldTransform(), bone, local);
    }

    private bool IsValidSummonCamera(byte attack, Ff7BattleSummonPresentation summon)
    {
        if (summon.Camera is not { } camera)
        {
            return summon.CameraView is null;
        }
        if (animations?.ActorResources?.SummonCameras is not { } cameras || summon.Yaw is not (0 or 0x800) || summon.NativeModel?.VariableDelay is < 0 or > 150)
        {
            return false;
        }
        IReadOnlyList<short> script = cameras.Script(attack, summon.FirstCameraVariant);
        return camera.ProgramCounter >= 0 && (camera.Retired ? camera.ProgramCounter <= script.Count && summon.CameraView is null : camera.ProgramCounter < script.Count)
            && camera.FocalLength != 0 && ValidTrack(camera.Position) && ValidTrack(camera.Focus);

        static bool ValidTrack(Ff7BattleSummonCameraTrack track) =>
            track.Remaining is >= 0 and <= short.MaxValue && track.Actor is >= -1 and <= 9 && track.Bone is >= -1 and <= byte.MaxValue
            && track.Motion is >= Ff7BattleSummonCameraMotion.Linear and <= Ff7BattleSummonCameraMotion.Preserve;
    }
}
