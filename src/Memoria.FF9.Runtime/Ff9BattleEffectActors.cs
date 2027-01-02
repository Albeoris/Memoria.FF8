using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

internal sealed partial class Ff9BattleEffectNative
{
    internal static byte[] MakeScene(Ff9Battle battle)
    {
        Ff9Resources resources = battle.Resources.Assets;
        // Two camera flags, first spawn coordinates, eight 32-byte actor records
        // and the optional initial camera matrices.
        byte[] scene = new byte[352];
        BattleSceneFlags flags = battle.Resources.Scene.Flags;
        scene[2] = (byte)(flags.HasFlag(BattleSceneFlags.FixedCamera1) ? 1 : 0);
        scene[3] = (byte)(flags.HasFlag(BattleSceneFlags.FixedCamera2) ? 1 : 0);
        BattleSpawn spawn = battle.Resources.Scene.Patterns[battle.PatternIndex].Spawns[0];
        Write(scene, 4, spawn.X);
        Write(scene, 6, spawn.Z);

        // The plugin receives the lead enemy's bounds for the whole formation.
        // The spell radius and the model radius are two different measurements.
        BattleMonster lead = battle.Resources.Scene.Monsters[spawn.MonsterIndex];
        int geometryRadius = resources.Catalog.Geometry.Dimensions(lead.ModelId).Radius;

        // Records are dense even when the party contains fewer than four characters.
        // The battle mask inside each record retains the sparse gameplay slot number.
        int index = 0;
        foreach (BattleUnit unit in battle.Units)
        {
            Span<byte> record = scene.AsSpan(8 + 32 * index, 32);
            index++;
            record[0] = (byte)(unit.IsPlayer ? 1 : 0);
            record[1] = (byte)(unit.Member?.Slot ?? unit.Slot - 4);
            record[2] = (byte)(unit.MasterSlot == unit.Slot ? 0 : 1);
            record[3] = (byte)unit.Position;
            record[4] = unit.TargetBone;
            record[5] = (byte)(unit.Member?.Equipment[0] ?? 0);
            record[6] = (byte)(unit.Member?.SerialId ?? 0);
            if (unit.Member is PartyMember member)
            {
                record[7] = checked((byte)resources.Catalog.BattleModels.WeaponBone(member.SerialId));
            }
            int radius = unit.IsPlayer ? 256 : lead.Radius;
            BinaryPrimitives.WriteInt32LittleEndian(record[8..], radius);
            BinaryPrimitives.WriteInt32LittleEndian(record[12..], unit.IsPlayer ? radius : geometryRadius);
            BinaryPrimitives.WriteInt32LittleEndian(record[16..], radius * 2);
            Write(record, 20, unit.Mask);
            if (unit.Monster is BattleMonster monster)
            {
                for (int i = 0; i < 3; i++)
                {
                    record[24 + i] = monster.CameraBones[i];
                }
            }

            if (unit.Weapon is ItemWeapon weapon)
            {
                record[27] = (byte)weapon.Category;
                Write(record, 28, weapon.Offset[0]);
                Write(record, 30, weapon.Offset[1]);
            }
        }

        return scene;
    }

    private byte[] MakeRequest(BattleAction action)
    {
        byte[] request = new byte[72];
        Write(request, 0, 1 << action.Slot);
        int targetCount = 0;
        int reflectorCount = 0;
        Vector3 total = default;
        foreach (Actor actor in actors.Values)
        {
            if (action.Kind == BattleActionKind.Spell && action.Program == 63 && actor.Unit.Member?.SerialId == 2)
            {
                Write(request, 4, actor.Unit.Mask);
            }
            if ((actor.Unit.Mask & reflectors) != 0)
            {
                if (reflectorCount == 4)
                {
                    throw new InvalidDataException("A spell cannot reflect from more than four targets.");
                }
                Write(request, 40 + 4 * reflectorCount, actor.Unit.Mask);
                reflectorCount++;
            }
            if ((actor.Unit.Mask & action.TargetMask) != 0)
            {
                Write(request, 8 + 4 * targetCount, actor.Unit.Mask);
                total += actor.Position;
                targetCount++;
            }
        }
        request[56] = (byte)targetCount;
        request[57] = (byte)reflectorCount;
        request[58] = cue.Bone;
        request[59] = cue.SecondBone;
        Write(request, 60, (int)total.X / targetCount);
        Write(request, 64, (int)total.Z / targetCount);
        Write(request, 68, cue.Flags);
        Write(request, 70, cue.Parameter);
        return request;
    }

    private static void Write(Span<byte> buffer, int offset, int number)
    {
        BinaryPrimitives.WriteInt16LittleEndian(buffer[offset..], unchecked((short)number));
    }

    // Only the visual copy moves. The logical actor belongs to the battle scheduler.
    internal sealed class Actor
    {
        private readonly Ff9BattleEffectRig rig;
        private Vector3 origin;
        private int frame;
        private int motion;
        private int motionFrame;
        private bool hidden;
        private int hiddenMeshes;
        private Vector3 color;
        private Vector3 weaponColor;
        private bool translucent;
        private bool weaponTranslucent;
        private bool motionOverride;
        private int? specialMotion;
        private bool positionOverride;
        private bool meshOverride;
        private bool weaponHidden;
        private bool stopped;
        private Vector3? rotation;
        private Vector3? axisScale;
        private bool scaled;
        private uint status;
        private uint permanent;
        private Actor? parent;
        private Actor? modelOwner;
        private int parentJoint;
        private int attachmentOffset;
        private const float DegreesPerUnit = 360f / 4096;

        public BattleUnit Unit { get; }
        public Vector3 Position { get; private set; }
        public bool Modified { get; private set; }
        public bool? TranceModel { get; set; }
        public Ff9BattleEffectPose? SequencePose { get; set; }

        public Actor(Ff9BattleEffectRig rig, BattleUnit unit, int players, BattlePattern pattern, int frame, int openingFrame = 0)
        {
            this.frame = frame;
            this.rig = rig;
            Unit = unit;
            status = unit.Status;
            permanent = unit.PermanentStatuses;
            motion = Ff9BattlePose.StandMotion(unit);
            motionFrame = Ff9BattlePose.AnimationTick(unit, openingFrame);
            hidden = unit.Hidden;
            hiddenMeshes = unit.HiddenMeshes;
            scaled = unit.Scale != 4096;
            origin = Ff9BattlePose.Origin(unit, players, pattern, frame);
            Position = origin;
        }

        public Ff9BattleEffectPose Pose()
        {
            Ff9BattleEffectPose? animation = motionOverride ? null : SequencePose;
            Vector3 angles = Angles;
            int meshes = meshOverride ? hiddenMeshes : SequencePose?.HiddenMeshes ?? hiddenMeshes;
            return new Ff9BattleEffectPose(CurrentPosition, angles.Y, animation?.Motion ?? motion, animation?.MotionFrame ?? motionFrame, hidden, meshes, specialMotion ?? animation?.AnimationId, SequencePose?.Scale)
            {
                Pitch = angles.X,
                Roll = angles.Z,
                AxisScale = axisScale,
                WeaponHidden = weaponHidden,
                ColorOffset = color,
                WeaponColorOffset = weaponColor,
                Translucent = translucent,
                WeaponTranslucent = weaponTranslucent
            };
        }

        public void Advance()
        {
            if (!stopped && !Unit.MotionPaused)
            {
                if (specialMotion is int clip && motionFrame >= rig.Clip(clip).FrameCount)
                {
                    motionFrame = 0;
                }
                motionFrame++;
            }
            if (Unit.Has(BattleCondition.Float))
            {
                origin.Y = Ff9BattlePose.FloatY(++frame);
                Position = Position with { Y = origin.Y };
            }
        }

        public void ShareModel(Actor owner)
        {
            if (owner.Unit.Slot != Unit.MasterSlot || owner.Unit.Slot != owner.Unit.MasterSlot || owner == this)
            {
                throw new InvalidDataException($"Invalid shared skeleton for slot {Unit.Slot}.");
            }
            modelOwner = owner;
            Position = origin = owner.Joint(Unit.TargetBone) with { Y = 0 };
        }

        public void Attach(Actor owner, BattleAttachment attachment)
        {
            for (Actor? cursor = owner; cursor != null; cursor = cursor.parent)
            {
                if (cursor == this)
                {
                    throw new InvalidDataException($"Cyclic effect attachment at slot {Unit.Slot}.");
                }
            }
            parent = owner;
            parentJoint = attachment.Bone;
            attachmentOffset = attachment.Offset;
        }

        private Matrix4x4 JointWorld(int bone)
        {
            if (modelOwner != null)
            {
                return modelOwner.JointWorld(bone);
            }
            return rig.JointMatrix(Unit, Pose(), bone, TranceModel, parent?.JointWorld(parentJoint));
        }

        public Vector3 Joint(int bone)
        {
            Vector3 world = JointWorld(bone).Translation;
            return new Vector3(world.X, -world.Y - attachmentOffset, world.Z);
        }

        private Vector3 BasePosition => modelOwner != null ? modelOwner.Joint(Unit.TargetBone) with { Y = 0 } : origin;
        private Vector3 CurrentPosition => modelOwner != null ? BasePosition : positionOverride ? Position : SequencePose?.Position ?? Position;
        private Vector3 Angles => rotation ?? new Vector3(0, SequencePose?.Heading ?? Unit.Heading, 0);

        private int MotionLength()
        {
            if ((motionOverride ? specialMotion : SequencePose?.AnimationId) is int clip)
            {
                return rig.Clip(clip).FrameCount;
            }
            int current = motionOverride ? motion : SequencePose?.Motion ?? motion;
            return Math.Max(1, rig.Clip(Unit, current).FrameCount);
        }

        // The plugin asks about earlier callbacks while generating the timeline.
        // Only the timeline consumer may alter the live unit.
        public void SetMeshes(int mask)
        {
            Modified = true;
            meshOverride = true;
            hiddenMeshes = mask;
        }

        public void ResetStatuses(BattleStatusReset reset)
        {
            if (reset.Initialize)
            {
                status = permanent = 0;
            }
            else
            {
                status &= ~BattleStatusReset.Removable | permanent;
            }
        }

        public int Handle(int operation, int a, int b, int c, int d, nint address)
        {
            Modified |= operation is 2 or 4 or 6 or 11 or 12 or 13 or 16 or 18 or 19 or 33;
            switch (operation)
            {
                case 1:
                    Vector3 position = (a & 1) == 0 ? CurrentPosition : BasePosition;
                    Store(address, position - Vector3.UnitY * attachmentOffset, a >= 2);
                    break;
                case 2:
                    Ff9BattleEffectBuffer.Require(address, 3 * sizeof(short));
                    positionOverride = true;
                    Position = new Vector3(Marshal.ReadInt16(address), Marshal.ReadInt16(address, 2) + attachmentOffset, Marshal.ReadInt16(address, 4));
                    break;
                case 3:
                    Vector3 basis = Vector3.UnitY * Unit.Heading;
                    Vector3 current = Angles;
                    current.Y -= MathF.Floor(current.Y / 360) * 360;
                    Vector3 result = a switch
                    {
                        0 => basis - current,
                        1 => current,
                        _ => basis
                    };
                    Store(address, result / DegreesPerUnit, a == 3);
                    break;
                case 4:
                    if (a == 2)
                    {
                        Ff9BattleEffectBuffer.Require(address, 3 * sizeof(short));
                    }
                    rotation = a switch
                    {
                        0 => Vector3.UnitY * Unit.Heading,
                        1 => Angles with { Y = Unit.Heading + 180 },
                        2 => new Vector3(Marshal.ReadInt16(address), Marshal.ReadInt16(address, 2) - 2048, Marshal.ReadInt16(address, 4)) * DegreesPerUnit,
                        _ => throw new NotSupportedException($"Unsupported battle rotation mode {a}.")
                    };
                    break;
                case 5:
                    Ff9BattleEffectBuffer.Require(address, 3 * sizeof(int), write: true);
                    Vector3 scale = axisScale ?? new Vector3(SequencePose?.Scale ?? Unit.Scale);
                    Marshal.WriteInt32(address, (int)scale.X);
                    Marshal.WriteInt32(address, 4, (int)scale.Y);
                    Marshal.WriteInt32(address, 8, (int)scale.Z);
                    break;
                case 6:
                    scaled = (a & 128) != 0;
                    if (!scaled)
                    {
                        axisScale = null;
                    }
                    if ((a & 1) != 0)
                    {
                        axisScale = new Vector3(b, c, d);
                    }
                    break;
                case 7:
                    int count = MeshCount();
                    int visible = count >= 16 ? ushort.MaxValue : (1 << count) - 1;
                    return (scaled ? 2 : 0) | (!hidden && (visible & ~hiddenMeshes) != 0 ? 32 : 0);
                case 9:
                    return MotionLength();
                case 10:
                    return motionOverride ? motionFrame : SequencePose?.MotionFrame ?? motionFrame;
                case 11:
                    motionFrame = Math.Clamp(a, 0, MotionLength() - 1);
                    motionOverride = true;
                    break;
                case 12:
                case 16:
                    motionOverride = true;
                    specialMotion = null;
                    motion = a == -1 || operation == 16 ? Ff9BattlePose.DefaultIdle(Unit) : (byte)a;
                    motionFrame = 0;
                    break;
                case 13:
                    bool prior = stopped;
                    stopped = a != 0;
                    return prior ? 1 : 0;
                case 33:
                    specialMotion = rig.Motions.Resolve(b, a);
                    motionOverride = true;
                    motionFrame = 0;
                    break;
                case 14 when a == 0:
                    Store(address, Joint(b));
                    break;
                case 14 when a == 1:
                    return (int)Joint(b).Y;
                case 14 when a == 2:
                    StoreJoint(address, JointWorld(b));
                    break;
                case 15:
                    return Unit.Targetable ? 1 : 0;
                case 17:
                    return hidden ? 1 : 0;
                case 18:
                    hidden = a != 0;
                    break;
                case 19:
                    weaponHidden = a == 0;
                    break;
                case 20 when a is 0 or 1:
                    uint statuses = status | (a == 1 ? permanent : 0);
                    return (statuses & (uint)((c << 16) | b)) != 0 ? 1 : 0;
                case 21:
                    return Unit.CommandIdle ? 1 : 0;
                case 22:
                    return Unit.MasterSlot == Unit.Slot ? 0 : 1;
                case 25 when a == 1:
                    SetMeshes(hiddenMeshes | (Unit.Monster?.Meshes[1] ?? 0));
                    break;
                case 25 when a == 3:
                    Modified = true;
                    color = new Vector3(b - 128);
                    break;
                case 25 when a == 4:
                    Modified = true;
                    int level = b >= 256 ? b - 256 : b;
                    color = new Vector3(level - 128);
                    translucent = level < 70;
                    if (b < 256)
                    {
                        weaponColor = color;
                        weaponTranslucent = translucent;
                    }
                    break;
                case 26:
                    return MeshCount();
                case 27:
                    color = Vector3.Zero;
                    weaponColor = Vector3.Zero;
                    translucent = false;
                    weaponTranslucent = false;
                    break;
            }
            return 0;
        }

        private int MeshCount()
        {
            return rig.Model(Unit, TranceModel).Nodes.Count(node => node.ParentIndex == 0 && node.Name.Contains("mesh", StringComparison.Ordinal));
        }

        private void StoreJoint(nint address, Matrix4x4 world)
        {
            Ff9BattleEffectBuffer.Require(address, 32, write: true);
            // The plugin reads a column-vector fixed-point rotation, padded to a
            // word boundary, followed by three full-width coordinates (Y down).
            WriteVector(address, new Vector3(-world.M11, -world.M21, world.M31) * 4096);
            WriteVector(address + 6, new Vector3(-world.M12, world.M22, -world.M32) * 4096);
            WriteVector(address + 12, new Vector3(world.M13, world.M23, world.M33) * 4096);
            Marshal.WriteInt16(address, 18, 0);
            Marshal.WriteInt32(address, 20, (int)world.M41);
            Marshal.WriteInt32(address, 24, (int)(-world.M42 - attachmentOffset));
            Marshal.WriteInt32(address, 28, (int)world.M43);
        }

        private static void Store(nint address, Vector3 position, bool horizontalOnly = false)
        {
            Ff9BattleEffectBuffer.Require(address, 3 * sizeof(short), write: true);
            WriteVector(address, position, horizontalOnly);
        }

        private static void WriteVector(nint address, Vector3 position, bool horizontalOnly = false)
        {
            Marshal.WriteInt16(address, (short)position.X);
            if (!horizontalOnly)
            {
                Marshal.WriteInt16(address, 2, (short)position.Y);
            }
            Marshal.WriteInt16(address, 4, (short)position.Z);
        }
    }
}
