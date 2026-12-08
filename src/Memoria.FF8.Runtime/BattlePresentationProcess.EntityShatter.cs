using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    internal readonly record struct ShatterFragmentMotion(int X, int Y, int Z, int VelocityX, int VelocityY, int VelocityZ, int SpinY, int SpinZ);
    internal sealed record EntityShatterRun(ushort Effect, uint Serial, int ModelSlot, NativeBattleModuleAnchor Position, short Facing, NativeBattleShatterProgram Program, ImmutableArray<ShatterFragmentMotion> Motion, int NextTick = 0, int LastDrawnTick = -1, bool StartSoundPending = true);

    private ImmutableArray<EntityShatterRun> entityShatters = [];
    private uint nextEntityShatterSerial;

    internal bool TryScheduleNativeShatter(ushort effect, BattleModelOwner target)
    {
        ArgumentNullException.ThrowIfNull(target);
        RequireAdmissionWindow();
        return NativeGraphics is { } graphics && TryScheduleNativeShatter(effect, target, graphics);
    }

    private bool TryScheduleNativeShatter(ushort effect, BattleModelOwner target, NativeBattleGraphicsState graphics)
    {
        if (!HasBattleEntry || entityShatters.Length >= 8 || !graphics.ActorModels.Roster.Contains(target) ||
            graphics.ActorModels.Get(target).Rotation14 is not short facing || NativeCamera?.Projection is null ||
            resources.ReadEntityShatterProgram?.Invoke(effect) is not { } program)
        {
            return false;
        }
        NativeBattleModuleAnchor position = ReadNativeModelAnchor(graphics, target);
        int modelSlot = nativeActionPackets.ModelAliases.TryEncodeExact(target, out byte ownSlot) ? ownSlot : NativeBattleModelBoundary.CellCount + graphics.ActorModels.Roster.Owners.ToImmutableArray().IndexOf(target);
        uint serial = nextEntityShatterSerial;
        uint seed = unchecked(0x5EED0000u + (uint)modelSlot * 977u + serial * 7919u);
        short turn = unchecked((short)(facing + program.Settings.Turn));
        ImmutableArray<ShatterFragmentMotion> motion = PrepareShatterMotion(program, turn, seed);
        entityShatters = entityShatters.Add(new(effect, serial, modelSlot, position, turn, program, motion));
        nextEntityShatterSerial = unchecked(serial + 1);
        return true;
    }

    private NativeBattleGraphicsState AdvanceEntityShatters(NativeBattleGraphicsState graphics, bool battleLogic)
    {
        if (entityShatters.IsEmpty)
        {
            return graphics;
        }
        bool advance = battleLogic && (graphics.Flags & 1) == 0;
        ImmutableArray<EntityShatterRun>.Builder retained = ImmutableArray.CreateBuilder<EntityShatterRun>(entityShatters.Length);
        foreach (EntityShatterRun run in entityShatters)
        {
            NativeBattleEntityShatter settings = run.Program.Settings;
            if (run.StartSoundPending)
            {
                PlayShatterSound(settings.Sound, run.Position);
                if (settings.WholeTicks == 0)
                {
                    PlayShatterSound(settings.BreakSound, run.Position);
                }
            }
            int tick = battleLogic ? run.NextTick : run.LastDrawnTick;
            int age = tick - settings.WholeTicks;
            if (age >= Math.Max(settings.Life, settings.BurstTicks))
            {
                continue;
            }
            if (tick >= 0)
            {
                graphics = DrawEntityShatter(graphics, run, tick, age);
            }
            int next = advance ? tick + 1 : run.NextTick;
            if (advance && next == settings.WholeTicks)
            {
                PlayShatterSound(settings.BreakSound, run.Position);
            }
            retained.Add(run with { NextTick = next, LastDrawnTick = tick, StartSoundPending = false });
        }
        entityShatters = retained.ToImmutable();
        return graphics;
    }

    private NativeBattleGraphicsState DrawEntityShatter(NativeBattleGraphicsState graphics, EntityShatterRun run, int tick, int age)
    {
        NativeBattleEntityShatter settings = run.Program.Settings;
        NativeBattleCameraProjection projection = NativeCamera?.Projection ?? throw new InvalidDataException("Entity shatter requires the published battle projection.");
        NativeBattleSummonColors colors = resources.NativeGraphics?.Rules.SummonColors ?? throw new InvalidDataException("Entity shatter requires the resident defensive interpolation constants.");
        if (age < 0)
        {
            return Draw(graphics, run.Program.Whole, run.Position, run.Facing, 0, settings.Scale, tick == 0 && settings.WholeTicks > 1 ? 1 : 2, 0);
        }
        if (age < settings.BurstTicks && run.Program.Burst is { } burst)
        {
            int fade = age == 0 ? 2 : 4 + Math.Min(3, (age - 1) * 4 / Math.Max(1, settings.BurstTicks - 1));
            int scale = Math.Min(short.MaxValue, settings.BurstScale + age * settings.BurstScale / 4);
            graphics = Draw(graphics, burst, run.Position, run.Facing, 0, scale, fade, 1);
        }
        if (age < settings.Life)
        {
            int fade = age < settings.FadeAfter ? 2 : 4 + Math.Min(3, (age - settings.FadeAfter) * 4 / Math.Max(1, settings.Life - settings.FadeAfter));
            for (int i = 0; i < run.Motion.Length; i++)
            {
                ShatterFragmentMotion motion = run.Motion[i];
                int gravity = (settings.Gravity << 4) * age * (age - 1) / 2;
                NativeBattleModuleAnchor position = run.Position with
                {
                    X = unchecked((short)(run.Position.X + ((motion.X + motion.VelocityX * age) >> 4))),
                    Y = unchecked((short)(run.Position.Y + ((motion.Y + motion.VelocityY * age + gravity) >> 4))),
                    Z = unchecked((short)(run.Position.Z + ((motion.Z + motion.VelocityZ * age) >> 4)))
                };
                graphics = Draw(graphics, run.Program.Fragments[i].Mesh, position, unchecked((short)(run.Facing + motion.SpinY * age)), unchecked((short)(motion.SpinZ * age)), settings.Scale, fade, i + 2);
            }
        }
        return graphics;

        NativeBattleGraphicsState Draw(NativeBattleGraphicsState current, NativeBattleStaticMeshResource mesh, NativeBattleModuleAnchor position, short rotation, short orientation, int scale, int fade, int piece)
        {
            NativeBattleModuleDraw draw = new(NativeBattleModuleDrawKind.Defensive, 0)
            {
                Anchor = position, Rotation = rotation, Orientation = orientation, Scale = scale, Phase = (ushort)fade,
                PilotIdentity = new(run.Effect, run.Program.Whole.Address, run.ModelSlot, run.Serial, piece)
            };
            return AppendNativeModulePacketBatch(current, NativeBattleDefensivePackets.Emit570650(draw, mesh, projection, colors), null, null);
        }
    }

    private static ImmutableArray<ShatterFragmentMotion> PrepareShatterMotion(NativeBattleShatterProgram program, short facing, uint seed)
    {
        NativeBattleEntityShatter settings = program.Settings;
        ImmutableArray<short> rotation = NativeBattlePoseMatrices.RotationWords(new(0, facing, 0));
        ImmutableArray<ShatterFragmentMotion>.Builder motions = ImmutableArray.CreateBuilder<ShatterFragmentMotion>(program.Fragments.Length);
        foreach (NativeBattleShatterProgram.Fragment fragment in program.Fragments)
        {
            NativeBattleVector center = fragment.Center;
            int x = RotateAndScale(center, 0), y = RotateAndScale(center, 3), z = RotateAndScale(center, 6);
            double magnitude = Math.Sqrt((double)x * x + (double)y * y + (double)z * z);
            double velocity = settings.Speed + Next(settings.SpeedRandom + 1);
            int spinY = Next(2 * settings.Spin + 1) - settings.Spin;
            int spinZ = Next(2 * settings.Spin + 1) - settings.Spin;
            motions.Add(new(x << 4, y << 4, z << 4, Velocity(x), Velocity(y) - (settings.Rise << 4), Velocity(z), spinY, spinZ));

            int Velocity(int coordinate) => magnitude == 0 ? 0 : (int)(16 * velocity * coordinate / magnitude);
        }
        return motions.MoveToImmutable();

        int RotateAndScale(NativeBattleVector center, int row)
        {
            long rotated = ((long)rotation[row] * center.X + (long)rotation[row + 1] * center.Y + (long)rotation[row + 2] * center.Z) >> 12;
            return (int)(rotated * settings.Scale >> 12);
        }

        int Next(int maximum)
        {
            seed = unchecked(seed * 1103515245u + 12345u);
            return (int)((seed >> 16) % (uint)maximum);
        }
    }

    private void PlayShatterSound(ushort? sound, NativeBattleModuleAnchor position)
    {
        if (sound is ushort id)
        {
            PublishNativeModuleSound(id, 0x8000, position);
        }
    }
}
