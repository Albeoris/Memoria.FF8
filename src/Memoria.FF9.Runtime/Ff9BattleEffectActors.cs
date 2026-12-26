using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

internal sealed partial class Ff9BattleEffectNative
{
    private byte[] MakeScene()
    {
        // Two camera flags, first spawn coordinates, eight 32-byte actor records
        // and the optional initial camera matrices.
        byte[] scene = new byte[352];
        BattleSceneFlags flags = battle.Resources.Scene.Flags;
        scene[2] = (byte)(flags.HasFlag(BattleSceneFlags.FixedCamera1) ? 1 : 0);
        scene[3] = (byte)(flags.HasFlag(BattleSceneFlags.FixedCamera2) ? 1 : 0);
        BattleSpawn spawn = battle.Resources.Scene.Patterns[battle.PatternIndex].Spawns[0];
        Write(scene, 4, spawn.X);
        Write(scene, 6, spawn.Z);

        // Records are dense even when the party contains fewer than four characters.
        // The battle mask inside each record retains the sparse gameplay slot number.
        int index = 0;
        foreach (Actor actor in actors.Values)
        {
            BattleUnit unit = actor.Unit;
            Span<byte> record = scene.AsSpan(8 + 32 * index, 32);
            index++;
            record[0] = (byte)(unit.IsPlayer ? 1 : 0);
            record[1] = (byte)(unit.Member?.Slot ?? unit.Slot - 4);
            record[2] = (byte)(unit.AttachedTo.HasValue ? 1 : 0);
            record[3] = (byte)unit.Position;
            record[4] = unit.TargetBone;
            record[5] = (byte)(unit.Member?.Equipment[0] ?? 0);
            record[6] = (byte)(unit.Member?.SerialId ?? 0);
            if (unit.Member is PartyMember member)
            {
                record[7] = checked((byte)resources.Catalog.BattleModels.WeaponBone(member.SerialId));
            }
            BinaryPrimitives.WriteInt32LittleEndian(record[8..], actor.Radius);
            BinaryPrimitives.WriteInt32LittleEndian(record[12..], actor.Radius);
            BinaryPrimitives.WriteInt32LittleEndian(record[16..], actor.Radius * 2);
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
    private sealed class Actor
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
        private int rotation;

        public BattleUnit Unit { get; }
        public Vector3 Position { get; private set; }
        public int Radius => Unit.Monster?.Radius ?? 256;
        public bool Modified { get; private set; }
        public bool? TranceModel { get; set; }
        public Ff9BattleEffectPose? SequencePose { get; set; }

        public Actor(Ff9BattleEffectRig rig, BattleUnit unit, int players, BattlePattern pattern, int frame)
        {
            this.frame = frame;
            this.rig = rig;
            Unit = unit;
            motion = Ff9BattlePose.DefaultIdle(unit);
            hidden = unit.Hidden;
            hiddenMeshes = unit.HiddenMeshes;
            origin = Ff9BattlePose.Origin(unit, players, pattern, frame);
            Position = origin;
        }

        public Ff9BattleEffectPose Pose()
        {
            Ff9BattleEffectPose pose = !motionOverride && SequencePose != null
                ? SequencePose
                : new Ff9BattleEffectPose(Position, Unit.Heading + rotation * (360f / 4096), motion, motionFrame, hidden, hiddenMeshes);
            return pose with
            {
                Hidden = hidden,
                HiddenMeshes = hiddenMeshes,
                ColorOffset = color,
                WeaponColorOffset = weaponColor,
                Translucent = translucent,
                WeaponTranslucent = weaponTranslucent
            };
        }

        public void Advance()
        {
            if (!Unit.MotionPaused)
            {
                motionFrame++;
            }
            if (Unit.Has(BattleCondition.Float))
            {
                origin.Y = Ff9BattlePose.FloatY(++frame);
                Position = Position with { Y = origin.Y };
            }
        }

        public Vector3 Joint(int bone)
        {
            return rig.Joint(Unit, SequencePose ?? Pose(), bone, TranceModel);
        }

        public int Handle(int operation, int a, int b, int c, nint address)
        {
            motionOverride |= operation is 2 or 4 or 11 or 12;
            Modified |= motionOverride || operation == 18;
            switch (operation)
            {
                case 1:
                    Store(address, (a & 1) == 0 ? SequencePose?.Position ?? Position : origin, a >= 2);
                    break;
                case 2:
                    Position = new Vector3(Marshal.ReadInt16(address), Marshal.ReadInt16(address, 2), Marshal.ReadInt16(address, 4));
                    break;
                case 3:
                    Store(address, new Vector3(0, a == 0 ? -rotation : rotation + Unit.Heading * 4096 / 360, 0));
                    break;
                case 4:
                    rotation = a switch
                    {
                        0 => 0,
                        1 => 2048,
                        _ => Marshal.ReadInt16(address, 2) - 2048 - Unit.Heading * 4096 / 360
                    };
                    break;
                case 5:
                    int scale = Ff9BattlePose.Scale(Unit, SequencePose?.Scale);
                    Marshal.WriteInt32(address, scale);
                    Marshal.WriteInt32(address, 4, scale);
                    Marshal.WriteInt32(address, 8, scale);
                    return 1;
                case 9:
                    return rig.Clip(Unit, motion).FrameCount;
                case 10:
                    return motionFrame;
                case 11:
                    motionFrame = a;
                    break;
                case 12:
                    motion = a == -1 ? Ff9BattlePose.DefaultIdle(Unit) : (byte)a;
                    motionFrame = 0;
                    break;
                case 14 when a == 0:
                    Store(address, Joint(b));
                    break;
                case 14 when a == 1:
                    return (int)Joint(b).Y;
                case 15:
                    return Unit.Targetable ? 1 : 0;
                case 17:
                    return hidden ? 1 : 0;
                case 18:
                    hidden = a != 0;
                    break;
                case 20 when a is 0 or 1:
                    uint statuses = Unit.Status | (a == 1 ? Unit.Monster?.PermanentStatuses ?? 0 : 0);
                    return (statuses & (uint)((c << 16) | b)) != 0 ? 1 : 0;
                case 22:
                    return Unit.AttachedTo.HasValue ? 1 : 0;
                case 25 when a is 0 or 1 or 2:
                    Modified = true;
                    hiddenMeshes = a switch
                    {
                        0 => ushort.MaxValue,
                        1 => hiddenMeshes | (Unit.Monster?.Meshes[1] ?? 0),
                        _ => 0
                    };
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
                    return rig.Model(Unit, TranceModel).Nodes.Count(node => node.ParentIndex == 0 && node.Name.Contains("mesh", StringComparison.Ordinal));
                case 27:
                    color = Vector3.Zero;
                    weaponColor = Vector3.Zero;
                    translucent = false;
                    weaponTranslucent = false;
                    break;
            }
            return 0;
        }

        private static void Store(nint address, Vector3 position, bool horizontalOnly = false)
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
