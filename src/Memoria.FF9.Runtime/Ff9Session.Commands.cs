using Memoria.FF9.Events;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    private void VibrationCommand(int opcode, EventArguments args)
    {
        if (Field.Vibration == null)
        {
            if (opcode == 0xf7 && args.Byte() == 0)
            {
                return;
            }
            throw new InvalidDataException($"Missing vibration data for field {Field.Id}.");
        }
        VibrationPlayback player = State.Vibration ??= VibrationPlayback.Create(Field.Vibration);
        switch (opcode)
        {
            case 0xf6:
                player.Play(args.Byte());
                break;
            case 0xf7:
                player.Activate(args.Byte() != 0);
                break;
            case 0xf8:
            case 0xf9:
                player.Select(args.Byte(), args.Byte(), args.Byte() != 0, exclusive: opcode == 0xf8);
                break;
            case 0xfa:
                player.Rate = args.Int16();
                break;
            case 0xfb:
                int flags = args.Byte();
                player.Loop = (flags & 8) != 0;
                player.ReverseAtEnd = (flags & 16) != 0;
                break;
            case 0xfc:
                player.Start = args.Byte();
                player.End = args.Byte();
                break;
        }
    }

    private FieldOverlay GetOverlay(int index)
    {
        if (Field.Background is not { } scene || (uint)index >= scene.Overlays.Count)
        {
            throw new InvalidDataException($"Missing overlay {index} on field {Field.Id}.");
        }
        return scene.Overlays[index];
    }

    EventResult IEventHost.Execute(EventObject actor, int opcode, EventArguments args)
    {
        Executing?.Invoke(actor.Id, actor.ProgramCounter - 1, opcode);
        FieldActor owner = Actor(actor.Id);
        switch (opcode)
        {
            case 0xe0:
                if (Progress.FrogCount < short.MaxValue)
                {
                    Progress.FrogCount++;
                }
                break;
            case 0xae:
                State.QuadMist = QuadMistMatch.Open(Progress, resources.CardRules, (ushort)args.UInt16());
                StartQuadMistAudio();
                return EventResult.Stop;
            case 0xaf:
                Progress.ClearCards();
                break;
            case 0xb0:
                State.MapNameMessage = args.UInt16();
                break;
            case 0xb1:
                State.MapNameMessage = null;
                break;
            case 0xb7:
            case 0xb8:
                if (World != null)
                {
                    BindWorldCamera(owner, opcode == 0xb7);
                }
                break;
            case 0xdf:
                owner.OvalRatio = (byte)args.Byte();
                break;
            case 0xb6:
                nextMap = args.UInt16();
                return EventResult.Stop;
            case 0x57 when World != null:
                Progress.World!.SetEncounterRate(args.Byte());
                break;
            case 0x57:
                State.Encounters.SetRate(args.Byte());
                break;
            case 0x3c:
            {
                byte pattern = (byte)args.Byte();
                State.Encounters.Scenes = new((ushort)args.UInt16(), (ushort)args.UInt16(), (ushort)args.UInt16(), (ushort)args.UInt16(), pattern, 0);
                break;
            }
            case 0xc4 when World != null:
                SetWorldParameter(args.Byte(), args.Int16());
                break;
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
            case 0xac:
            {
                // A disc request yields its owner and changes field at the end of the tick.
                int destination = args.UInt16();
                Progress.DiscIndex = destination >> 14;
                nextMap = destination & 0x3fff;
                return EventResult.Yield;
            }
            case 0x2b:
                nextMap = args.UInt16();
                return EventResult.Stop;
            case 0x2c:
                Machine.ControlId = actor.Id;
                if (State.Scroll is { UsesReleasedTarget: true } previousScroll)
                {
                    State.Scroll = previousScroll with { ReleasedTarget = false };
                }
                break;
            case 0x2d:
                State.UserControl = false;
                SetHereIcon(0);
                State.HereIconAnimations = 0;
                State.HereIconMessages = 0;
                break;
            case 0x2e:
                State.UserControl = true;
                SetHereIcon(1);
                break;
            case 0x2f:
                owner.Model = args.UInt16();
                owner.ShortHair = SelectHair(owner.Model);
                owner.Flags |= 1;
                owner.EyeHeight = args.Byte() * 4;
                if (Field.Background != null)
                {
                    owner.RenderQueue = resources.FieldActors.InitialQueue(State.Map, actor.ScriptId);
                }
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
                SetFacing(opcode == 0x87 ? Actor(args.ObjectId()) : owner, args.Byte() << 4);
                break;
            case 0x47:
                owner.FocusFlags = args.Byte() & 7;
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
            case 0x6b:
                State.ClearColor = new((byte)args.Byte(), (byte)args.Byte(), (byte)args.Byte());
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
                owner.FocusFlags |= 3;
                break;
            case 0x8f:
            {
                FieldActor target = Actor(args.ObjectId());
                int[] color = [(byte)args.Byte(), (byte)args.Byte(), (byte)args.Byte()];
                if ((target.Attributes & FieldActor.ColorPending) == 0)
                {
                    target.Color = color;
                    target.Attributes |= FieldActor.ColorActive | FieldActor.ColorPending;
                    return EventResult.Retry;
                }
                target.Attributes &= ~FieldActor.ColorPending;
                break;
            }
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
                int id = opcode == 0xad ? args.ObjectId() : actor.Id;
                FieldActor target = Actor(id);
                int x = args.Int16();
                int y = args.Int16();
                Place(target, x, args.Int16(), y);
                if (Field.Background != null && resources.FieldActors.PositionQueue(State.Map, id, target.Position) is int queue)
                {
                    target.RenderQueue = queue;
                }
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
                State.Fade = new ScreenFade(args.Byte(), args.Byte(), args.Byte(), args.Byte(), args.Byte(), args.Byte()).Begin(State.Frame, State.Fade);
                break;
            case 0xb9:
            case 0xba:
            {
                int pad = args.Byte();
                int mask = args.UInt16();
                if ((uint)pad >= State.InputMasks.Length)
                {
                    throw new InvalidDataException($"Invalid controller index {pad}.");
                }
                State.InputMasks[pad] = opcode == 0xb9 ? State.InputMasks[pad] | mask : State.InputMasks[pad] & ~mask;
                break;
            }
            case 0xef:
                SetHereIcon(args.Byte());
                break;
            case 0x7f:
            case 0x80:
                owner.ShadowDisabled = opcode == 0x80;
                break;
            case 0x81:
                owner.ShadowScale = new(args.Byte(), args.Byte());
                owner.ShadowScaleSpecified = true;
                break;
            case 0x82:
                owner.ShadowOffset = new(args.Int16(), args.Int16());
                break;
            case 0x83:
                owner.ShadowDirection = args.Byte();
                break;
            case 0x84:
                owner.ShadowDirection = null;
                break;
            case 0x85:
                owner.ShadowIntensity = args.Byte();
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
                int id = args.ObjectId();
                // The script shifts a 32-bit value and stores the result in a 16-bit mask.
                int mesh = args.Byte() & 31;
                if (mesh >= 16 || !State.Actors.TryGetValue(id, out FieldActor? target))
                {
                    break;
                }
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
                int id = args.ObjectId();
                int x = args.Byte();
                int y = args.Byte();
                int z = args.Byte();
                if (State.Actors.TryGetValue(id, out FieldActor? target))
                {
                    target.Scale = new(x, y, z);
                    // NG-197. These actors switch texture tracks when their scale is set.
                    if (State.Map == 576 && id is 4 or >= 8 and <= 11)
                    {
                        target.TextureAnimations.Remove(2);
                        target.TextureAnimations[1] = new TexturePlayback(State.Frame, true);
                    }
                }
                break;
            }
            case 0x1f:
            case 0x20:
            case 0x95:
            case 0x96:
            {
                int speaker = opcode is 0x95 or 0x96 ? args.ObjectId() : actor.Id;
                int window = args.Byte();
                int flags = args.Byte();
                int text = args.UInt16();
                OpenDialog(window, flags, text, speaker);
                if (opcode is 0x1f or 0x95)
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
                foreach ((int window, DialogState dialog) in State.Dialogs)
                {
                    dialog.Raise(window);
                }
                break;
            case 0x23:
                return Walk(owner, args.Int16(), args.Int16());
            case 0x24:
            {
                FieldActor target = Actor(args.ObjectId());
                return Walk(owner, target.Position.X, target.Position.Z, target);
            }
            case 0x25:
                BeginWalk(owner);
                break;
            case 0x26:
                owner.Speed = args.Byte();
                break;
            case 0x3d:
                owner.Animation.First = args.Byte();
                owner.Animation.Last = args.Byte();
                break;
            case 0x3e:
                owner.Animation.DefaultSpeed = args.Byte();
                break;
            case 0x3f:
                owner.Animation.SetMode(args.Byte(), args.Byte());
                break;
            case 0x40:
            case 0xbd:
            {
                FieldActor target = opcode == 0xbd ? Actor(args.ObjectId()) : owner;
                int clip = args.UInt16();
                StartScriptAnimation(target, clip);
                if (opcode == 0x40)
                {
                    CheckPreEndingAnimation(actor.Id, clip);
                }
                break;
            }
            case 0x41:
            case 0xbe:
                return (opcode == 0xbe ? Actor(args.ObjectId()) : owner).Animation.Executing ? EventResult.Retry : EventResult.Continue;
            case 0x42:
                owner.Animation.Stop(owner);
                break;
            case 0xd7:
                State.ActiveTimeEventIcon = args.Byte();
                break;
            case 0x68:
                State.Bubble = args.Byte();
                State.HereIcon = 0;
                break;
            case 0xb3:
            case 0xda:
            {
                int slot = args.Byte();
                int operation = args.Byte();
                int value = opcode == 0xb3 ? args.Int16() : args.Byte();
                ApplyFieldSprite(slot, new ModelEffect(operation, value, args.Int16(), args.Int16()));
                break;
            }
            case 0xb5:
            {
                int leader = args.ObjectId();
                if (leader == actor.Id)
                {
                    owner.AnimationLeader = null;
                    owner.Animation.Mode = 0;
                    owner.Animation.Stop(owner);
                }
                else if (Machine.Find(leader) != null)
                {
                    owner.AnimationLeader = leader;
                    owner.Animation.Mode = 0;
                    owner.Animation.Automatic = false;
                    owner.Animation.Executing = true;
                }
                break;
            }
            case 0xb2:
                State.Selection = PartySelection.Open(Progress.Party, args.Byte(), args.UInt16());
                return EventResult.Stop;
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
            case 0xdb:
            case 0xf1:
            case 0xf2:
            {
                PartyMember? member = Progress.Party.Find(args.Byte());
                int value = opcode is 0x62 or 0xd9 or 0xdb ? args.Byte() : args.Int16();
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
                        Progress.Party.SetFieldVitals(member.Slot, clearStatus: value);
                        break;
                    case 0xdb:
                        member.VictoryPose = (byte)value;
                        break;
                    case 0xf1:
                        Progress.Party.SetFieldVitals(member.Slot, hp: value);
                        break;
                    case 0xf2:
                        Progress.Party.SetFieldVitals(member.Slot, mp: value);
                        break;
                }
                break;
            }
            case 0xf3:
            case 0xf4:
            {
                PartyMember? member = Progress.Party.Find(args.Byte());
                int ability = args.Byte();
                if (member != null && member.MenuType < resources.Party.Learnable.Length)
                {
                    var learnable = resources.Party.Learnable[member.MenuType];
                    int index = Array.FindIndex(learnable, row => row.Id == ability);
                    if (index >= 0)
                    {
                        member.AbilityPoints[index] = opcode == 0xf3 ? 0 : learnable[index].MaxAp;
                        member.Update(resources.Party, false, false, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(Machine.Globals));
                    }
                }
                break;
            }
            case 0xf5:
                State.ScriptGameOver = true;
                return EventResult.Stop;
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
                Navigation.SetTriangle(args.Int16(), args.Byte() != 0);
                break;
            case 0xcb:
                Navigation.SetFloor(args.Byte(), args.Byte() != 0);
                break;
            case 0x102:
                Navigation.Motion(args.Byte()).SetActive(args.Byte() != 0);
                break;
            case 0x103:
                Navigation.Motion(args.Byte()).SetMode(args.Byte());
                break;
            case 0x104:
                Navigation.Motion(args.Byte()).Floor = args.Byte();
                break;
            case 0x105:
                Navigation.Motion(args.Byte()).Rate = (short)args.Int16();
                break;
            case 0x106:
                Navigation.Motion(args.Byte()).Algorithm = args.Byte();
                break;
            case 0x107:
            {
                FieldFloorMotion motion = Navigation.Motion(args.Byte());
                motion.Minimum = (short)args.Int16();
                motion.Maximum = (short)args.Int16();
                break;
            }
            case 0x108:
                Navigation.Motion(args.Byte()).Axis = args.Byte();
                break;
            case 0x10a:
                Navigation.SetFrame(args.Byte(), args.Byte());
                break;
            case 0x50:
            case 0xbc:
                return (opcode == 0xbc ? Actor(args.ObjectId()) : owner).TurnRemaining > 0 ? EventResult.Retry : EventResult.Yield;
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
                PanCamera(args.Int16(), args.Int16(), args.Byte(), args.Byte(), false);
                break;
            case 0x70:
                PanCamera(0, 0, args.Byte(), args.Byte(), true);
                break;
            case 0x71:
                SetCameraActive(args.Byte() != 0, args.Byte(), args.Byte());
                break;
            case 0x72:
                State.AimHeight = args.Int16();
                break;
            case 0x73:
            case 0x74:
                State.CameraUnlocked = opcode == 0x74;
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
                if (menu == 0)
                {
                    State.Menu = OpenPartyMenu();
                    return EventResult.Stop;
                }
                if (menu == 4 && index == 0)
                {
                    State.SavePrompt = true;
                    return EventResult.Stop;
                }
                if (menu == 2)
                {
                    State.Shop = ShopMenu.Open(index, resources.Party);
                    State.Shop.Validate(resources.Party, Progress);
                    return EventResult.Stop;
                }
                if (menu != 1)
                {
                    throw new NotSupportedException($"Unsupported event menu {menu}.");
                }
                OpenNamePrompt(index);
                return EventResult.Stop;
            }
            case 0xe7:
            {
                int animation = args.Byte();
                int selected = args.Byte();
                IReadOnlyList<FieldAnimationFrame> frames = Field.Background!.Animations[animation].Frames;
                for (int i = 0; i < frames.Count; i++)
                {
                    State.OverlayVisibility[frames[i].OverlayIndex] = i == selected;
                }
                State.Animations[animation].Flags = 1;
                break;
            }
            case 0x5f:
                State.Animations[args.Byte()].SetFrame(args.Byte());
                break;
            case 0x60:
                State.Animations[args.Byte()].Enable(args.Byte() != 0);
                break;
            case 0x61:
                State.Animations[args.Byte()].Rate = args.Int16();
                break;
            case 0x63:
                State.Animations[args.Byte()].Wait[args.Byte()] = (sbyte)args.Byte();
                break;
            case 0x64:
                State.Animations[args.Byte()].Flags |= args.Byte() & 48;
                break;
            case 0x65:
                State.Animations[args.Byte()].SetRange(args.Byte(), args.Byte());
                break;
            case 0xca:
            {
                int animation = args.Byte();
                State.Animations[animation].Reset(State, Field.Background!.Animations[animation], args.Byte() != 0);
                break;
            }
            case 0x7e:
            {
                int camera = args.Byte();
                if (Field.Background == null || (uint)camera >= Field.Background.Cameras.Count)
                {
                    throw new InvalidDataException($"Missing camera {camera} on field {Field.Id}.");
                }
                State.Camera = camera;
                break;
            }
            case 0x98:
                owner.Animation.Repeats = args.Byte();
                break;
            case 0x9e:
                StartExit();
                break;
            case 0xa0:
                return Walk(owner, Progress.ExitX, Progress.ExitZ);
            case 0xa2:
            case 0xe8:
            {
                int x = args.Int16();
                int y = args.Int16();
                return Walk(owner, x, args.Int16(), slide: opcode == 0xe8, y: y);
            }
            case 0xa4:
                CalculateExit(owner);
                break;
            case 0xa5:
                return Walk(owner, args.Int16(), args.Int16(), slide: true);
            case 0xa8:
                SetPathing(owner, args.Byte() != 0);
                break;
            case 0x2a:
            case 0x8c:
            {
                int options = (byte)args.Byte();
                int pattern = opcode == 0x8c ? (sbyte)args.Byte() : -1;
                StartFieldBattle(args.UInt16(), options, pattern: pattern);
                return EventResult.Stop;
            }
            case 0x9c:
            case 0x9d:
                owner.Animation.Mode = opcode == 0x9c ? 1 : 0;
                owner.Animation.First = opcode == 0x9c ? 0 : (byte)(owner.JumpEnd + 1);
                owner.Animation.Last = opcode == 0x9c ? (byte)(owner.JumpStart - 1) : 255;
                StartScriptAnimation(owner, owner.Jump);
                if (opcode == 0x9d)
                {
                    owner.ShadowDisabled = false;
                }
                break;
            case 0xe2:
                owner.JumpFrom = owner.Position;
                owner.JumpTo = new(args.Int16(), args.Int16(), args.Int16());
                owner.JumpDuration = args.Byte();
                if (owner.JumpDuration == 0)
                {
                    owner.JumpDuration = 8;
                }
                owner.JumpTick = 0;
                owner.Pathing = false;
                owner.ShadowDisabled = true;
                owner.Animation.JumpPending = true;
                owner.Animation.First = owner.JumpStart;
                owner.Animation.Last = owner.JumpEnd;
                StartScriptAnimation(owner, owner.Jump);
                owner.Animation.Speed = (byte)((owner.JumpEnd - owner.JumpStart) * 16 / owner.JumpDuration);
                break;
            case 0xdc:
                return AdvanceJump(owner);
            case >= 0xf6 and <= 0xfc:
                VibrationCommand(opcode, args);
                break;
            case 0x55:
                owner.WalkTurnSpeed = args.Byte();
                if (owner.WalkTurnSpeed == 0)
                {
                    owner.WalkTurnSpeed = 255;
                }
                break;
            case 0xfd:
                // The field preload hint has no effect on script state.
                _ = args.Byte();
                _ = args.Int16();
                break;
            case 0x5a:
            {
                int index = args.Byte();
                FieldOverlay overlay = GetOverlay(index);
                OverlayPosition origin = State.OverlayPositions.GetValueOrDefault(index, overlay.Origin);
                int x = Math.Clamp((int)(short)(origin.X + args.Int16()), overlay.MinX, overlay.MaxX);
                int y = Math.Clamp((int)(short)(origin.Y + args.Int16()), overlay.MinY, overlay.MaxY);
                int depth = Field.MoveDepth(index, origin.Depth, args.Int16());
                SetOverlayPosition(index, new OverlayPosition(x, y, depth));
                break;
            }
            case 0x4c:
            {
                FieldActor child = Actor(args.ObjectId());
                int parentId = args.ObjectId();
                FieldActor parent = Actor(parentId);
                int bone = args.Byte();
                if (World == null)
                {
                    if (child.Model < 0 || parent.Model < 0)
                    {
                        break;
                    }
                    // Attachment is conditional on the carrier's transform lookup.
                    // A missing transform must leave any current parent intact.
                    var model = Field.Motions?.ReadModel(parent.Model) ?? resources.ReadModel(resources.Catalog.Geometry.Resolve(parent.Model));
                    if (model.FindNode(FormattableString.Invariant($"bone{bone:D3}")) < 0)
                    {
                        break;
                    }
                }
                child.ParentId = parentId;
                child.ParentBone = bone;
                child.ParentOffset = World == null ? resources.FieldActors.AttachmentOffset(Field.Id, Machine.Globals, parent.ParentOffset) : parent.ParentOffset;
                break;
            }
            case 0x4d:
            {
                int id = args.ObjectId();
                if (State.Actors.TryGetValue(id, out FieldActor? child))
                {
                    child.ParentId = null;
                }
                break;
            }
            case 0xd8:
            {
                int strength = args.Byte();
                int speed = args.Byte();
                Progress.RainStrength = strength;
                State.Rain = strength == 0 && speed > 0 && State.Rain is { } previous
                    ? previous with { Speed = speed, HoldFrame = State.Frame }
                    : new FieldRain(Math.Min(strength, 130), speed, State.Frame);
                break;
            }
            case 0xd4:
                owner.ParentOffset = new(-args.Int16(), -args.Int16(), -args.Int16());
                break;
            case 0xe4:
            {
                int index = args.Byte();
                bool enabled = args.Byte() != 0;
                int speed = args.Int16();
                int displacement = args.Int16();
                bool offsetAlongX = args.Byte() != 0;
                FieldOverlay layer = GetOverlay(index);
                OverlayMotion motion = State.OverlayMotions.GetValueOrDefault(index, OverlayMotion.Initial(layer));
                OverlayPosition start = State.OverlayPositions.GetValueOrDefault(index, new OverlayPosition(layer.X, layer.Y, layer.Depth));
                motion = motion with { Phase = motion.Phase ?? OverlayPhase.At(start) };
                State.OverlayMotions[index] = motion.WithOffsetScroll(enabled, (short)speed, (short)displacement, offsetAlongX, State.Frame);
                break;
            }
            case 0xe6:
            {
                int index = args.Byte();
                bool anchored = args.Byte() != 0;
                OverlayMotion motion = State.OverlayMotions.GetValueOrDefault(index, OverlayMotion.Initial(GetOverlay(index)));
                State.OverlayMotions[index] = motion with { Flags = anchored ? motion.Flags | 1 : motion.Flags & ~1 };
                break;
            }
            case 0xc3:
            {
                int index = args.Byte();
                GetOverlay(index);
                State.OverlayWindows[index] = args.Byte();
                break;
            }
            case 0xc9:
            {
                int id = args.Byte();
                OverlayWindow window = State.ScrollWindows.GetValueOrDefault(id, OverlayWindow.Default);
                State.ScrollWindows[id] = window with { X = args.Int16(), Y = args.Int16(), Width = args.Int16(), Height = args.Int16() };
                break;
            }
            case 0xed:
            {
                int id = args.Byte();
                OverlayWindow window = State.ScrollWindows.GetValueOrDefault(id, OverlayWindow.Default);
                State.ScrollWindows[id] = window with { AlphaX = args.Int16(), AlphaY = args.Int16() };
                break;
            }
            case 0x5c:
            case 0x5d:
            {
                int index = args.Byte();
                bool enabled = args.Byte() != 0;
                int x = args.Int16();
                int y = args.Int16();
                FieldOverlay overlay = GetOverlay(index);
                OverlayMotion motion = State.OverlayMotions.GetValueOrDefault(index, OverlayMotion.Initial(overlay));
                State.OverlayMotions[index] = motion.WithScroll(opcode == 0x5d, enabled, x, y, State.Frame);
                break;
            }
            case 0x5e:
            {
                int index = args.Byte();
                OverlayPosition origin = State.OverlayPositions.GetValueOrDefault(index, GetOverlay(index).Origin);
                SetOverlayPosition(index, new OverlayPosition((short)args.Int16(), (short)args.Int16(), origin.Depth));
                break;
            }
            case 0x48:
                Progress.AddItem(args.Int16(), args.Byte());
                break;
            case 0x49:
                Progress.RemoveItem(args.Int16(), args.Byte());
                break;
            case 0xce:
                Progress.ChangeGil(args.Int24());
                break;
            case 0xcf:
                Progress.ChangeGil(-args.Int24());
                break;
            case 0xc0:
            case 0xc1:
            case 0xc2:
            {
                FieldActor target = Actor(args.ObjectId());
                int index = args.Byte();
                if (opcode == 0xc2)
                {
                    target.TextureAnimations.Remove(index);
                }
                else
                {
                    target.TextureAnimations[index] = new TexturePlayback(State.Frame, opcode == 0xc0);
                }
                break;
            }
            case 0x91:
                owner.AutoTurn = args.Byte() != 0;
                break;
            case 0x1e:
            {
                int index = args.Byte();
                FieldCamera camera = Field.Background?.Cameras[index] ?? throw new InvalidDataException("A camera viewport requires a background.");
                int minX = Math.Min(args.Int16() + 160, camera.Width - 160);
                int maxX = Math.Max(args.Int16() - 160, 160);
                int minY = Math.Min(args.Int16() + 112, camera.Height - 112);
                int maxY = Math.Max(args.Int16() - 112, 112);
                State.Viewports[index] = new CameraBounds(minX, maxX, minY, maxY);
                break;
            }
            case 0xea:
            {
                var center = CameraCenter();
                State.ScreenX = (int)center.X;
                State.ScreenY = (int)center.Y;
                break;
            }
            case 0xeb:
                State.Dialogs.Clear();
                State.DialogWaits.Clear();
                break;
            case 0xee:
                State.SleepDisabled = false;
                break;
            case 0xf0:
                State.DashEnabled = true;
                break;
            case 0x7c:
            {
                int mask = args.Int16();
                int position = args.Byte();
                State.ChoiceMask = mask;
                int index = -1;
                while (position-- >= 0 && mask > 0)
                {
                    index += mask & 1;
                    mask >>= 1;
                }
                State.InitialChoice = Math.Max(0, index);
                break;
            }
            case 0xcc:
                owner.Attributes |= args.Int16();
                break;
            case 0xcd:
                owner.Attributes &= ~args.Int16();
                break;
            case 0xd5:
            case 0xd6:
                foreach (EventObject item in Machine.Objects)
                {
                    if (item.Kind != EventObjectKind.Actor)
                    {
                        continue;
                    }
                    FieldActor model = Actor(item.Id);
                    if (opcode == 0xd6)
                    {
                        model.Flags = (model.Flags & ~1) | model.SavedVisibility;
                    }
                    else
                    {
                        model.SavedVisibility = model.Flags & 1;
                        if ((model.Flags & 32) == 0)
                        {
                            model.Flags &= ~1;
                        }
                    }
                }
                break;
            case 0x37:
                owner.Pitch = args.Byte() & 255;
                owner.Roll = args.Byte() & 255;
                break;
            case 0x89:
            case 0x8a:
            {
                var position = opcode == 0x8a ? Actor(args.ObjectId()).Position : new System.Numerics.Vector3(args.Int16(), args.Int16(), args.Int16());
                ProjectSound(position, args.Byte());
                break;
            }
            case 0x69:
                Progress.TimerTicks = Math.Max(0, args.Int16()) * FieldTicksPerSecond;
                break;
            case 0x7d:
                Progress.TimerRunning = args.Byte() != 0;
                break;
            case 0x8d:
                Progress.TimerVisible = args.Byte() != 0;
                Progress.TimerRunning = false;
                break;
            default:
                throw new NotSupportedException($"Unsupported field command 0x{opcode:X2} on map {Field.Id}.");
        }
        return EventResult.Continue;
    }
}
