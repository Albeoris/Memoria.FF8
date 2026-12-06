using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect187Controller
{
    private const int FallingParticleSize = 24;
    private const int ParticleBankCapacity = 150;

    public static NativeBattleEffect187Step AdvanceFalling647F80(NativeBattleEffect187Frame frame, uint address, NativeBattleEffect187Resources resources, NativeBattleEffect187Inputs inputs)
    {
        (frame, uint spriteAddress) = Allocate(frame, 180);
        (frame, uint scratchAddress) = Allocate(frame, 104);
        NativeBattleEffectArena scratch = Context(frame, scratchAddress, 104);
        NativeBattlePackedMatrix32 view = inputs.ReadView(frame);
        ReadOnlySpan<byte> viewBytes = view.Bytes.AsSpan();
        ReadOnlySpan<bool> viewKnown = view.Known.AsSpan();
        if (viewBytes.Length == 32 && viewKnown.Length == 32)
        {
            scratch.WriteWithKnownness(8, viewBytes, viewKnown);
        }
        else
        {
            scratch = CopyBytes(PackedArena(view), 0, scratch, 8, 32);
        }
        NativeBattleEffectArena sprite = Context(frame, spriteAddress, 180).Write(0, BitConverter.GetBytes(0xE3CFD0u)).Write(4, BitConverter.GetBytes((ushort)0)).Write(12, BitConverter.GetBytes(4096)).Write(20, BitConverter.GetBytes(4096)).Write(0x24, BitConverter.GetBytes((ushort)2));
        frame = frame with { Memory = NativeBattleEffect315Gte.LoadAlternateTranslation64DDA0(NativeBattleEffect315Gte.LoadRotation45DE50(frame.Memory, view), view) };
        NativeBattleEffectArena particle = NativeBattleEffectArena.CreateUnknown(FallingParticleSize);
        // A splash can write back before the current rain row, even when both banks alias.
        NativeBattleEffectArena spawnedRipple = NativeBattleEffectArena.CreateUnknown(FallingParticleSize);
        Span<byte> matrixBytes = stackalloc byte[32];
        Span<bool> matrixKnown = stackalloc bool[32];
        int survivors = 0;
        uint rainBank = frame.State.ReadParticleBankAddress(0xE41E50);
        for (int index = 0; index < ParticleBankCapacity; index++)
        {
            uint rowAddress = checked(rainBank + (uint)(index * FallingParticleSize));
            if ((ReadDword(frame, rowAddress) & 1) == 0)
            {
                continue;
            }
            NativeBattleEffectArena row = ReadFallingParticleRow(frame, rowAddress, particle);
            frame = PrepareFallingRain(frame, row, sprite, out int width);
            frame = DrawFallingSprite(frame, ref sprite, resources, inputs, Visual187(frame, address, inputs, 0xE3CFD0, rowAddress));
            if ((inputs.ReadFlags(frame) & 0x201) != 0)
            {
                continue;
            }
            short velocity = ParticleSigned(row, 0x12);
            row = ParticleWord(row, 10, ParticleSigned(row, 10) + velocity);
            row = ParticleWord(row, 0x12, velocity + (velocity >> 5));
            if (ParticleSigned(row, 10) < 0)
            {
                survivors++;
            }
            else
            {
                row.WriteUInt32(0, 0);
                uint? wave = FindFreeParticle(frame, 0xE41E54, inputs.CapturePresentation ? Read(frame, address) : null);
                if (wave is uint destination)
                {
                    NativeBattleEffectArena ripple = ReadFallingParticleRow(frame, destination, spawnedRipple);
                    ripple.WriteUInt32(0, 1);
                    ripple = ParticleWord(ParticleWord(ripple, 4, 0), 6, width + ParticleRoll(ref frame) % 1024 + 1024);
                    ripple = ParticleWord(ParticleWord(ParticleWord(ripple, 8, ParticleSigned(row, 8)), 10, 0), 12, ParticleSigned(row, 12));
                    frame = WriteBytes(frame, destination, ripple, FallingParticleSize);
                }
            }
            frame = WriteBytes(frame, rowAddress, row, FallingParticleSize);
        }
        sprite.WriteUInt32(0, 0xE3CFF8);
        sprite.WriteUInt16(0x24, 0x200);
        scratch.WriteUInt16(0, 0x400);
        scratch.WriteUInt32(2, 0);
        NativeBattleActionMatrix basis = NativeBattleGfMatrices.Euler56CE30(new(0x400, 0, 0));
        NativeBattlePackedMatrix32.WriteMatrix(basis, null, matrixBytes, matrixKnown);
        scratch.WriteWithKnownness(8, matrixBytes[..20], matrixKnown[..20]);
        uint rippleBank = frame.State.ReadParticleBankAddress(0xE41E54);
        NativeBattleActionMatrix camera = view.ReadMatrix();
        for (int index = 0; index < ParticleBankCapacity; index++)
        {
            uint rowAddress = checked(rippleBank + (uint)(index * FallingParticleSize));
            if ((ReadDword(frame, rowAddress) & 1) == 0)
            {
                continue;
            }
            NativeBattleEffectArena row = ReadFallingParticleRow(frame, rowAddress, particle);
            int scale = ParticleSigned(row, 6);
            NativeBattleActionMatrix local = NativeBattlePoseMatrices.Scale56BEF0(basis, scale, scale, scale) with { X = ParticleSigned(row, 8), Y = ParticleSigned(row, 10), Z = ParticleSigned(row, 12) };
            NativeBattleActionMatrix matrix = NativeBattleGfMatrices.Compose56C2F0(camera, local);
            uint scaleWord = unchecked((uint)scale);
            scratch.WriteUInt32(0x48, scaleWord);
            scratch.WriteUInt32(0x4C, scaleWord);
            scratch.WriteUInt32(0x50, scaleWord);
            NativeBattlePackedMatrix32.WriteMatrix(matrix, null, matrixBytes, matrixKnown);
            scratch.WriteWithKnownness(0x28, matrixBytes, matrixKnown);
            NativeBattleGeometryRegisters geometry = NativeBattleGeometry.LoadMatrix(Registers(frame).Geometry, matrix, true, true, null);
            frame = frame with { Memory = frame.Memory with { GeometryRegisters = geometry } };
            sprite = ParticleWord(sprite, 4, ParticleSigned(row, 4));
            frame = DrawFallingSprite(frame, ref sprite, resources, inputs, Visual187(frame, address, inputs, 0xE3CFF8, rowAddress));
            if ((inputs.ReadFlags(frame) & 0x201) == 0)
            {
                row = ParticleWord(row, 4, ParticleSigned(row, 4) + 1);
                if (ParticleSigned(sprite, 0x28) < 0)
                {
                    row.WriteUInt32(0, 0);
                }
                else
                {
                    survivors++;
                }
                frame = WriteBytes(frame, rowAddress, row, FallingParticleSize);
            }
        }
        // 571C80 updates this local scratch. COMMON delivery reads the resulting batch
        // and its own packet cursor. Retain the final temporary bytes before release.
        frame = PublishContext(PublishContext(frame, scratchAddress, scratch, 104), spriteAddress, sprite, 180);
        frame = Release(Release(frame, 104), 180);
        if ((inputs.ReadFlags(frame) & 0x201) != 0)
        {
            return new(frame, 0);
        }
        (frame, _) = Allocate(frame, 104);
        NativeBattleModulePoolTask task = Read(frame, address);
        int age = Signed(task, 12);
        if (age is >= 0 and <= 150)
        {
            int births = Math.Min(ParticleRoll(ref frame) % 6 + age / 4 + 1, 30);
            for (int birth = 0; birth < births; birth++)
            {
                uint? free = FindFreeParticle(frame, 0xE41E50, inputs.CapturePresentation ? Read(frame, address) : null);
                if (free is not uint destination)
                {
                    break;
                }
                NativeBattleEffectArena row = ReadFallingParticleRow(frame, destination, particle);
                row.WriteUInt32(0, 1);
                row = ParticleWord(ParticleWord(row, 4, 0), 6, ParticleRoll(ref frame) % 1152 + 768);
                row = ParticleWord(row, 8, ParticleRoll(ref frame) % 6000 - 3000);
                row = ParticleWord(row, 10, -4000 - ParticleRoll(ref frame) % 1000);
                row = ParticleWord(row, 12, ParticleRoll(ref frame) % 10000 - 5000);
                row = ParticleWord(row, 0x12, ParticleRoll(ref frame) % 550 + 180);
                frame = WriteBytes(frame, destination, row, FallingParticleSize);
            }
        }
        frame = Release(frame, 104);
        ushort next = unchecked((ushort)(task.ReadWord(12) + 1));
        frame = Write(frame, address, Read(frame, address).WriteWord(12, next));
        return new(frame, unchecked((short)next) >= 4 && survivors == 0 ? 2 : 0);
    }

    internal static NativeBattleEffectArena ReadFallingParticleRow(NativeBattleEffect187Frame frame, uint address, NativeBattleEffectArena detached)
    {
        int length = RegionLength(frame, address, FallingParticleSize, out _, out int stateKind);
        if (stateKind != 1 || length != FallingParticleSize)
        {
            return ReadBytes(frame, address, FallingParticleSize);
        }
        NativeBattleEffectArena common = frame.Memory.Arena ?? throw new NotSupportedException("Effect187 requires its current COMMON owner.");
        return CopyBytes(common, checked((int)(address - CommonAddress)), detached, 0, FallingParticleSize);
    }

    internal static NativeBattleEffect187Frame PrepareFallingRain(NativeBattleEffect187Frame frame, NativeBattleEffectArena row, NativeBattleEffectArena sprite, out int width)
    {
        NativeBattleVector point = new(ParticleSigned(row, 8), ParticleSigned(row, 10), ParticleSigned(row, 12));
        NativeBattleGeometryRegisterStep loaded = NativeBattleGeometry.LoadVector(Registers(frame), 0, point, Padding(row, 14));
        NativeBattleLightBackTransform.PreparedTransform transform = NativeBattleLightBackTransform.Prepare(frame.Memory.ScriptedLighting ?? NativeBattleScriptedLightingMemory.Unknown());
        NativeBattleScriptedColorRegisters colors = transform.Evaluate(point.X, point.Y, point.Z).Publish(loaded.Colors);
        width = ParticleSigned(row, 6);
        ImmutableArray<byte?> rotation = NativeBattleEffect315Gte.DiagonalRotation64DE00(unchecked((ushort)width));
        sprite.WriteUInt32(0x10, unchecked((uint)(width * 2 + 0x1200)));
        if (colors.Ir[0] is null || colors.Ir[1] is null || colors.Ir[2] is null)
        {
            throw new NotSupportedException("Effect187 cannot publish unobserved IR translation lanes.");
        }
        NativeBattleGeometryRegisters geometry = loaded.Geometry with { Rotation20 = rotation, Translation = colors.Ir };
        return frame with { Memory = frame.Memory with { GeometryRegisters = geometry, ScriptedColorRegisters = colors } };
    }

    private static NativeBattleEffect187Frame TransformParticlePosition(NativeBattleEffect187Frame frame, NativeBattleEffectArena row)
    {
        NativeBattleVector point = new(ParticleSigned(row, 8), ParticleSigned(row, 10), ParticleSigned(row, 12));
        frame = Publish(frame, NativeBattleGeometry.LoadVector(Registers(frame), 0, point, Padding(row, 14)));
        return frame with { Memory = NativeBattleEffect315Gte.TransformAlternate4607E0(frame.Memory) };
    }

    private static NativeBattleEffect187Frame DrawSprite(NativeBattleEffect187Frame frame, uint address, NativeBattleEffect187Resources resources, NativeBattleEffect187Inputs inputs, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        NativeBattleModuleSpriteDraw drawn = NativeBattleEffect187SpriteDrawing.Draw571C80(frame.Memory, Context(frame, address, 180), resources.Sprite, inputs.ReadProjection(frame), inputs.ReadCameraRoll(frame), pilotIdentity);
        frame = PublishContext(frame with { Memory = drawn.Memory }, address, drawn.Temporary180, 180);
        return inputs.Execute(frame, new NativeBattleEffect187DeliverBatch(drawn.Batch, 0x1D8E054));
    }

    private static NativeBattleEffect187Frame DrawFallingSprite(NativeBattleEffect187Frame frame, ref NativeBattleEffectArena sprite, NativeBattleEffect187Resources resources, NativeBattleEffect187Inputs inputs, NativeBattlePilotVisualIdentity? pilotIdentity)
    {
        NativeBattleModuleSpriteDraw drawn = NativeBattleEffect187SpriteDrawing.Draw571C80(frame.Memory, sprite, resources.Sprite, inputs.ReadProjection(frame), inputs.ReadCameraRoll(frame), pilotIdentity);
        sprite = drawn.Temporary180;
        return inputs.Execute(frame with { Memory = drawn.Memory }, new NativeBattleEffect187DeliverBatch(drawn.Batch, 0x1D8E054));
    }

    internal static uint? FindFreeParticle(NativeBattleEffect187Frame frame, uint global, NativeBattleModulePoolTask? owner = null)
    {
        uint start = frame.State.ReadParticleBankAddress(global);
        const int bankSize = ParticleBankCapacity * FallingParticleSize;
        int length = RegionLength(frame, start, bankSize, out _, out int stateKind);
        NativeBattleEffectArena? common = stateKind == 1 && length == bankSize ? frame.Memory.Arena : null;
        for (int index = 0; index < ParticleBankCapacity; index++)
        {
            uint address = checked(start + (uint)(index * FallingParticleSize));
            uint flags = common is null ? ReadDword(frame, address) : common.ReadUInt32(checked((int)(address - CommonAddress)));
            if (flags == 0)
            {
                if (owner is not null)
                {
                    NativeBattleShotVisualLifetimes.Allocated(187, owner, unchecked((int)address));
                }
                return address;
            }
        }
        return null;
    }
    private static NativeBattlePilotVisualIdentity? Visual187(NativeBattleEffect187Frame frame, uint address, NativeBattleEffect187Inputs inputs, uint source, uint? row = null)
    {
        if (!inputs.CapturePresentation)
        {
            return null;
        }
        NativeBattleModulePoolTask task = Read(frame, address);
        NativeBattlePilotVisualIdentity identity = NativeBattlePilotVisualLifetimes.Identity(187, task);
        if (row is uint physicalRow)
        {
            identity = NativeBattleShotVisualLifetimes.Identity(187, task, identity, unchecked((int)physicalRow));
            return NativeBattleShotVisualLifetimes.Resource(identity, source);
        }
        return identity with { ResourceGeneration = source };
    }

}
