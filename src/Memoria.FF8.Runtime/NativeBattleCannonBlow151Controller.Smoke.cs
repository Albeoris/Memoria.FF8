namespace Memoria.FF8.Runtime;

public static partial class NativeBattleCannonBlow151Controller
{
    private static (NativeBattleCannonBlow151Frame Frame, int Result) AdvanceSmoke(NativeBattleCannonBlow151Frame frame, uint address, int age, uint sound, NativeBattleCannonSmokeSprites resources, NativeBattleCannonBlow151Inputs inputs)
    {
        NativeBattleCannonSmoke options = resources.Options;
        NativeBattleCannonSmokeState state = frame.State.Smoke ?? throw new InvalidDataException("A selected smoke effect requires its retained producer state.");
        var puffs = state.Puffs.ToBuilder();
        NativeBattleSmokeCloud cloud = options.Cloud;
        NativeBattleSmokeTrail trail = options.Trail;
        if (age == 1)
        {
            frame = inputs.Execute(frame, new NativeBattleCannonBlow151Sound(sound, 0, 128));
        }
        if (age == 14)
        {
            int targetX = Word(frame, NativeBattleCannonBlow151Profile.TargetPointAddress);
            int targetZ = Word(frame, NativeBattleCannonBlow151Profile.TargetPointAddress + 4);
            for (int puff = 0; puff < cloud.Count; puff++)
            {
                int shade = 256 - Draw(cloud.ShadeRandom + 1);
                int x = (targetX + Centered(cloud.Jitter)) << 4;
                int z = (targetZ + Centered(cloud.Jitter)) << 4;
                int angle = Draw(4096);
                int speed = cloud.SpeedMinimum + Draw(cloud.SpeedRandom);
                int ySpeed = -((cloud.RiseMinimum + Draw(cloud.RiseRandom)) << 4);
                int targetSize = cloud.MinimumSize + Draw(cloud.RandomSize);
                int sprite = cloud.FirstFrame + Draw(cloud.FrameCount);
                Add(new(x, -40 << 4, z,
                    NativeBattleCameraMath.Cosine(angle) * speed >> 8, ySpeed, NativeBattleCameraMath.Sine(angle) * speed >> 8,
                    cloud.StartSize, targetSize, sprite, Draw(4096), Centered(cloud.Spin), Draw(cloud.Delay + 1), state.Tick + options.Hold + Draw(options.ThinRandom + 1), shade, 0, 0));
            }
        }

        if (age >= 1)
        {
            for (int slot = 0; slot < puffs.Count; slot++)
            {
                if (puffs[slot] is not { } puff)
                {
                    continue;
                }
                if (puff.Wait > 0)
                {
                    puffs[slot] = puff with { Wait = puff.Wait - 1 };
                    continue;
                }
                bool isTrail = puff.Life > 0;
                int fade = isTrail ? 256 * puff.Remaining / puff.Life : 256 * Math.Clamp(puff.ThinAt + options.ThinTicks - state.Tick, 0, options.ThinTicks) / options.ThinTicks;
                int shade = isTrail ? 256 : Math.Clamp(puff.Shade - cloud.TopLight * (puff.Y >> 4) / 1000, 64, 400);
                int red = isTrail ? trail.Shade : cloud.Red * shade >> 8;
                int green = isTrail ? trail.Shade : cloud.Green * shade >> 8;
                int blue = isTrail ? trail.Shade : cloud.Blue * shade >> 8;
                int subtract = isTrail ? trail.Subtract : cloud.Subtract;
                Paint(puff.X >> 4, puff.Y >> 4, puff.Z >> 4, puff.Size, puff.Frame, puff.Angle, red * fade >> 8, green * fade >> 8, blue * fade >> 8, subtract * fade >> 8);
                puff = puff with { X = puff.X + puff.Vx, Y = puff.Y + puff.Vy, Z = puff.Z + puff.Vz, Angle = (puff.Angle + puff.Spin) & 4095 };
                if (isTrail)
                {
                    puffs[slot] = puff.Remaining <= 1 ? null : puff with { Remaining = puff.Remaining - 1, Size = Math.Min(0x7000, puff.Size + trail.Grow) };
                    continue;
                }
                int turbulenceX = cloud.Turbulence == 0 ? 0 : Centered(cloud.Turbulence) << 3;
                int turbulenceZ = cloud.Turbulence == 0 ? 0 : Centered(cloud.Turbulence) << 3;
                puffs[slot] = state.Tick >= puff.ThinAt + options.ThinTicks ? null : puff with
                {
                    Vx = puff.Vx - puff.Vx / cloud.Brake + turbulenceX,
                    Vy = Math.Min(puff.Vy - puff.Vy / cloud.Brake, -(cloud.DriftUp << 4)),
                    Vz = puff.Vz - puff.Vz / cloud.Brake + turbulenceZ,
                    Size = puff.Size + (puff.TargetSize - puff.Size) / cloud.Grow,
                    TargetSize = Math.Min(0x7000, puff.TargetSize + 16 * cloud.Swell)
                };
            }
            state = state with { Tick = state.Tick + 1 };
            if (state.PathPoint < 32)
            {
                NativeBattleVector point = PathPoint(state.PathPoint);
                NativeBattleSmokeCanister canister = options.Canister;
                Paint(point.X, point.Y, point.Z, canister.Size, canister.Frame, state.CanisterAge * canister.Spin & 4095, canister.Shade, canister.Shade, canister.Shade, canister.Subtract);
                for (int path = Math.Max(0, state.PathPoint - state.PathStep + 1); path <= state.PathPoint; path++)
                {
                    point = PathPoint(path);
                    for (int birth = 0; birth < trail.PerPoint; birth++)
                    {
                        int x = (point.X + Centered(trail.Jitter)) << 4;
                        int y = (point.Y + Centered(trail.Jitter)) << 4;
                        int z = (point.Z + Centered(trail.Jitter)) << 4;
                        int size = trail.Size + Draw(trail.RandomSize);
                        int sprite = cloud.FirstFrame + Draw(cloud.FrameCount);
                        Add(new(x, y, z, 0, -(trail.Rise << 4), 0, size, size, sprite, Draw(4096), Centered(cloud.Spin), 0, 0, 0, trail.Life, trail.Life));
                    }
                }
                state = state with { PathPoint = state.PathPoint + state.PathStep, PathStep = Math.Max(2, state.PathStep - 1), CanisterAge = state.CanisterAge + 1 };
            }
        }
        frame = frame with { State = frame.State with { Smoke = state with { Puffs = puffs.ToImmutable() } } };
        if (age == 30)
        {
            frame = inputs.Execute(frame, new NativeBattleCannonBlow151ContactsAll(Parameters(frame).Header));
        }
        NativeBattleModulePoolTask task = Read(frame, address).WriteWord(12, unchecked((ushort)(age + 1)));
        return (Write(frame, address, task), age >= 40 && puffs.All(puff => puff is null) ? 2 : 0);

        int Draw(int length)
        {
            frame = DrawRandom(frame, out ushort value);
            return value % length;
        }

        int Centered(int radius) => Draw(2 * radius + 1) - radius;

        void Add(NativeBattleSmokePuff puff)
        {
            int slot = puffs.IndexOf(null);
            if (slot >= 0)
            {
                puffs[slot] = puff;
            }
            else if (puffs.Count < 512)
            {
                puffs.Add(puff);
            }
        }

        NativeBattleVector PathPoint(int index)
        {
            uint point = NativeBattleCannonBlow151Profile.SamplesAddress + (uint)(8 * index);
            return new(Word(frame, point), Word(frame, point + 2), Word(frame, point + 4));
        }

        void Paint(int x, int y, int z, int size, int sprite, int angle, int red, int green, int blue, int subtract)
        {
            NativeBattleVector point = new(unchecked((short)x), unchecked((short)y), unchecked((short)z));
            Pass(1, red, green, blue);
            Pass(2, subtract, subtract, subtract);

            void Pass(int blend, int r, int g, int b)
            {
                frame = frame with
                {
                    Memory = NativeBattleModuleSpriteSetup.Setup571BC0(frame.Memory, inputs.ReadView(frame), point, 0, checked((short)size), unchecked((short)-(size >> 4)))
                };
                (frame, uint temporary) = Allocate(frame, 180);
                uint src = NativeBattleCannonBlow151Profile.SpriteAAddress;
                byte[] color = [(byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255)];
                NativeBattleEffectArena context = Context(frame, temporary, 180).Write(0, BitConverter.GetBytes(src)).Write(4, BitConverter.GetBytes((ushort)sprite))
                    .Write(8, BitConverter.GetBytes(angle)).Write(0x1C, color).Write(0x24, BitConverter.GetBytes((ushort)5));
                frame = PublishContext(frame, temporary, context, 180);
                frame = inputs.Execute(frame, new NativeBattleCannonBlow151DrawSprite180(temporary, src) { SmokeBlend = blend });
                frame = Release(frame, 180);
            }
        }
    }
}
