using Memoria.FF9.Events;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    EventResult IEventHost.Execute(EventObject actor, int opcode, EventArguments args)
    {
        Executing?.Invoke(actor.Id, actor.ProgramCounter - 1, opcode);
        FieldActor owner = Actor(actor.Id);
        switch (opcode)
        {
            case 0x1d:
            case 0xbf:
                Place(opcode == 0xbf ? Actor(args.ObjectId()) : owner, args.Int16(), args.Int16());
                break;
            case 0x27:
                State.AttributeMask = (byte)args.Byte();
                break;
            case 0x28:
                DispatchMovie(args.Byte(), args.UInt16(), args.Byte());
                break;
            case 0x2b:
                nextMap = args.UInt16();
                return EventResult.Stop;
            case 0x2c:
                Machine.ControlId = actor.Id;
                break;
            case 0x2d:
            case 0x2e:
                State.UserControl = opcode == 0x2e;
                break;
            case 0x2f:
                owner.Model = args.UInt16();
                owner.Flags |= 1;
                owner.EyeHeight = args.Byte() * 4;
                break;
            case 0x33:
                owner.Idle = args.UInt16();
                break;
            case 0x34:
                owner.Walk = args.UInt16();
                break;
            case 0x35:
                owner.Run = args.UInt16();
                break;
            case 0x36:
            case 0x87:
                (opcode == 0x87 ? Actor(args.ObjectId()) : owner).Direction = args.Byte() & 255;
                break;
            case 0x47:
                owner.FocusFlags = args.Byte();
                break;
            case 0x4b:
                owner.Size = args.Byte();
                owner.CollisionRadius = args.Byte();
                owner.TalkRadius = args.Byte();
                break;
            case 0x52:
                owner.Sleep = args.UInt16();
                break;
            case 0x67:
                State.Twist = args.Byte();
                State.AnalogTwist = args.Byte();
                break;
            case 0x6a:
                State.DashEnabled = false;
                break;
            case 0x7a:
                owner.TurnLeft = args.UInt16();
                break;
            case 0x7b:
                owner.TurnRight = args.UInt16();
                break;
            case 0x86:
                owner.IdleSpeeds = [args.Byte(), args.Byte(), args.Byte(), args.Byte()];
                break;
            case 0x88:
            {
                ModelEffect effect = new(args.Byte(), args.Int16(), args.Int16(), args.Int16());
                owner.Effects[effect.Operation] = effect;
                break;
            }
            case 0x8b:
                owner.FocusId = args.Byte();
                owner.FocusTarget = args.Byte();
                break;
            case 0x8f:
                Actor(args.ObjectId()).Color = [args.Byte(), args.Byte(), args.Byte()];
                break;
            case 0x90:
                State.SleepDisabled = true;
                break;
            case 0x92:
            {
                OverlayAttachment attachment = new(args.Byte(), args.Int16(), args.Byte(), (sbyte)args.Byte(), args.Byte(), args.Byte(), args.Byte());
                State.Attachments[attachment.Index] = attachment;
                break;
            }
            case 0x93:
                owner.Flags = (owner.Flags & ~63) | (args.Byte() & 63);
                break;
            case 0xa1:
            case 0xad:
            {
                FieldActor target = opcode == 0xad ? Actor(args.ObjectId()) : owner;
                int x = args.Int16();
                int y = args.Int16();
                Place(target, x, args.Int16(), y);
                break;
            }
            case 0xa9:
                Project(args.ObjectId());
                break;
            case 0xaa:
            case 0xab:
                State.MenuEnabled = opcode == 0xaa;
                break;
            case >= 0xc5 and <= 0xc8:
            {
                FieldSound sound = new(args.Int16(), args.Int16(), opcode >= 0xc6 ? args.Int24() : 0, opcode >= 0xc7 ? args.Byte() : 0, opcode == 0xc8 ? args.Byte() : 0);
                Sound?.Invoke(sound);
                break;
            }
            case 0xe3:
                State.Signal = args.Byte();
                break;
            case 0xec:
                State.Fade = new ScreenFade(args.Byte(), args.Byte(), args.Byte(), args.Byte(), args.Byte(), args.Byte());
                break;
            case 0xef:
                State.HereIcon = args.Byte();
                break;
            case 0x7f:
            case 0x80:
                owner.ShadowDisabled = opcode == 0x80;
                break;
            case 0x81:
                owner.ShadowScale = new(args.Byte(), args.Byte());
                break;
            case 0x82:
                owner.ShadowOffset = new(args.Int16(), args.Int16());
                break;
            case 0x29:
            {
                int count = args.Byte();
                if (count is < 3 or > 8)
                {
                    throw new InvalidDataException($"Invalid region vertex count {count}.");
                }
                owner.Region = new System.Numerics.Vector2[count];
                for (int i = 0; i < count; i++)
                {
                    owner.Region[i] = new(args.Int16(), args.Int16());
                }
                break;
            }
            case 0x39:
            case 0x3a:
            {
                FieldActor target = Actor(args.ObjectId());
                int mesh = args.Byte();
                if (opcode == 0x3a)
                {
                    target.HiddenMeshes.Add(mesh);
                }
                else
                {
                    target.HiddenMeshes.Remove(mesh);
                }
                break;
            }
            case 0x3b:
                owner.Index = args.Byte();
                break;
            case 0x59:
                State.OverlayColors[args.Byte()] = [args.Byte(), args.Byte(), args.Byte()];
                break;
            case 0x5b:
                State.OverlayVisibility[args.Byte()] = args.Byte() != 0;
                break;
            case 0x66:
                State.MessageValues[args.Byte()] = args.Int16();
                break;
            case 0x94:
                owner.Jump = args.UInt16();
                owner.JumpStart = args.Byte();
                owner.JumpEnd = args.Byte();
                break;
            case 0x9f:
            {
                FieldActor target = Actor(args.ObjectId());
                int x = args.Byte();
                int z = args.Byte();
                target.Scale = new(x, args.Byte(), z);
                break;
            }
            case 0x1f:
            case 0x20:
            {
                int window = args.Byte();
                int flags = args.Byte();
                int text = args.UInt16();
                OpenDialog(window, flags, text, actor);
                if (opcode == 0x1f)
                {
                    WaitForDialog(actor, window);
                    return EventResult.Yield;
                }
                break;
            }
            case 0x21:
                State.Dialogs.Remove(args.Byte());
                break;
            case 0x54:
                WaitForDialog(actor, args.Byte());
                return EventResult.Yield;
            case 0x8e:
                State.Dialogs.Clear();
                break;
            case 0x23:
                return Walk(owner, args.Int16(), args.Int16());
            case 0x24:
            {
                FieldActor target = Actor(args.ObjectId());
                return Walk(owner, target.Position.X, target.Position.Z);
            }
            case 0x25:
                owner.LastDistance = float.MaxValue;
                break;
            case 0x26:
                owner.Speed = args.Byte();
                break;
            case 0x3d:
                owner.Animation.First = args.Byte();
                owner.Animation.Last = args.Byte();
                break;
            case 0x3e:
                owner.Animation.Speed = args.Byte();
                break;
            case 0x3f:
                owner.Animation.Mode = args.Byte() & 7;
                owner.Animation.Repeats = args.Byte();
                break;
            case 0x40:
            case 0xbd:
            {
                FieldActor target = opcode == 0xbd ? Actor(args.ObjectId()) : owner;
                int clip = args.UInt16();
                target.Animation.Start(clip, resources.ReadAnimation(clip).FrameCount);
                break;
            }
            case 0x41:
            case 0xbe:
                return (opcode == 0xbe ? Actor(args.ObjectId()) : owner).Animation.Executing ? EventResult.Retry : EventResult.Continue;
            case 0x42:
                owner.Animation.Stop();
                break;
            case 0x68:
                State.Bubble = args.Byte();
                break;
            case 0xb3:
            case 0xda:
            {
                int slot = args.Byte();
                int operation = args.Byte();
                int value = opcode == 0xb3 ? args.Int16() : args.Byte();
                State.Sprites[(slot << 8) | operation] = new ModelEffect(operation, value, args.Int16(), args.Int16());
                break;
            }
            case 0xb4:
                Progress.Party.SetReserve(args.UInt16());
                break;
            case 0xdd:
                Progress.Party.Remove(args.Byte());
                Machine.BindParty(Progress.Party.Slots);
                break;
            case 0xe9:
                Machine.BindParty(Progress.Party.Slots);
                break;
            case 0xfe:
                Progress.Party.Join(resources.Party, args.Byte(), args.Byte() != 0, args.Byte(), args.Byte(), args.Byte(), System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(Machine.Globals));
                break;
            case 0x62:
            case 0xd9:
            case 0xf1:
            case 0xf2:
            {
                PartyMember? member = Progress.Party.Find(args.Byte());
                int value = opcode is 0x62 or 0xd9 ? args.Byte() : args.Int16();
                if (member == null)
                {
                    break;
                }
                switch (opcode)
                {
                    case 0x62:
                        member.Row = value;
                        break;
                    case 0xd9:
                        member.Status &= ~value;
                        break;
                    case 0xf1:
                        member.Hp = Math.Clamp(value, 0, member.MaxHp);
                        break;
                    case 0xf2:
                        member.Mp = Math.Clamp(value, 0, member.MaxMp);
                        break;
                }
                break;
            }
            case 0xde:
            {
                PartyMember? member = Progress.Party.Find(args.Byte());
                int text = args.UInt16();
                if (member != null)
                {
                    Progress.Names[member.Slot] = FieldMessages.PlainText(Field.Messages[text]);
                }
                break;
            }
            case 0x9a:
                SetTriangle(args.Int16(), args.Byte() != 0);
                break;
            case 0xcb:
                SetFloor(args.Byte(), args.Byte() != 0);
                break;
            case 0x50:
            case 0xbc:
                return (opcode == 0xbc ? Actor(args.ObjectId()) : owner).TurnRemaining > 0 ? EventResult.Retry : EventResult.Continue;
            case 0x56:
            case 0xbb:
                Turn(opcode == 0xbb ? Actor(args.ObjectId()) : owner, args.Byte(), args.Byte());
                break;
            case 0x99:
                owner.TurnSpeed = args.Byte();
                break;
            case 0x9b:
                Turn(owner, Angle(args.Int16() - owner.Position.X, args.Int16() - owner.Position.Z) >> 4, owner.TurnSpeed);
                break;
            case 0xa7:
                Turn(owner, args.Byte(), owner.TurnSpeed);
                break;
            case 0x6f:
                State.Scroll = new CameraScroll(State.Frame, args.Int16(), args.Int16(), args.Byte(), args.Byte(), false);
                break;
            case 0x70:
                State.Scroll = new CameraScroll(State.Frame, 0, 0, args.Byte(), args.Byte(), true);
                break;
            case 0x71:
                State.CameraActive = args.Byte() != 0;
                State.Scroll = new CameraScroll(State.Frame, State.ScreenX, State.ScreenY, args.Byte(), args.Byte(), State.CameraActive);
                break;
            case 0x72:
                State.AimHeight = args.Int16();
                break;
            case 0x73:
            case 0x74:
                State.CameraLocked = opcode == 0x73;
                break;
            case 0x51:
            {
                int id = args.ObjectId();
                int speed = args.Byte();
                if (State.Actors.TryGetValue(id, out FieldActor? target))
                {
                    Turn(owner, Angle(target.Position.X - owner.Position.X, target.Position.Z - owner.Position.Z) >> 4, speed);
                }
                break;
            }
            case 0x75:
            {
                int menu = args.Byte();
                int index = args.Byte();
                if (menu != 1)
                {
                    throw new NotSupportedException($"Unsupported event menu {menu}.");
                }
                State.Naming = Progress.Party.Find(index)?.Slot ?? throw new InvalidDataException($"Unknown name entry {index}.");
                return EventResult.Stop;
            }
            default:
                throw new NotSupportedException($"Unsupported field command 0x{opcode:X2} on map {Field.Id}.");
        }
        return EventResult.Continue;
    }
}
