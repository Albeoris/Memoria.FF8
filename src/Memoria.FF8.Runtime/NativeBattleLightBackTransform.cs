using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public static class NativeBattleLightBackTransform
{
    public static NativeBattleEffectMemory LoadBone(NativeBattleEffectMemory memory, NativeBattlePackedMatrix32 bone)
    {
        bone.Validate();
        NativeBattleScriptedLightingMemory lighting = memory.ScriptedLighting ?? NativeBattleScriptedLightingMemory.Unknown();
        NativeBattleScriptedBackColor back = lighting.BackColor ?? NativeBattleScriptedBackColor.Unknown();
        for (int row = 0; row < 3; row++)
        {
            int offset = 20 + row * 4;
            if (!bone.Known.AsSpan().Slice(offset, 4).ToArray().All(value => value))
            {
                back = back with { Known = (back.Known ?? [true, true, true]).SetItem(row, false) };
                continue;
            }
            back = back.WriteLane(row, BinaryPrimitives.ReadInt32LittleEndian(bone.Bytes.AsSpan().Slice(offset, 4)));
        }
        return memory with { ScriptedLighting = lighting with { LightMatrix = new(bone.Bytes.Take(20).ToImmutableArray(), bone.Known.Take(20).ToImmutableArray()), BackColor = back } };
    }

    public static NativeBattleEffectMemory Transform(NativeBattleEffectMemory memory, int slot)
    {
        if ((uint)slot >= 3)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }
        NativeBattleScriptedLightingMemory lighting = memory.ScriptedLighting ?? NativeBattleScriptedLightingMemory.Unknown();
        NativeBattleGeometryRegisters geometry = memory.GeometryRegisters ?? NativeBattleGeometryRegisters.Unknown();
        NativeBattleScriptedColorRegisters colors = memory.ScriptedColorRegisters ?? NativeBattleScriptedColorRegisters.Unknown();
        PreparedTransform transform = Prepare(lighting);
        geometry.Validate();
        colors.Validate();
        Result result;
        if (slot == 0)
        {
            result = colors.NormalInput is { } input
                ? transform.Evaluate(Word(input, colors.NormalInputKnown, 0), Word(input, colors.NormalInputKnown, 2), Word(input, colors.NormalInputKnown, 4))
                : transform.Evaluate(null, null, null);
        }
        else
        {
            ImmutableArray<byte?> vector = slot == 1 ? geometry.V1 : geometry.V2;
            result = transform.Evaluate(Word(vector, 0), Word(vector, 2), Word(vector, 4));
        }
        return memory with { GeometryRegisters = geometry, ScriptedColorRegisters = result.Publish(colors) };
    }

    public static NativeBattleEffectMemory TransformIr(NativeBattleEffectMemory memory)
    {
        NativeBattleScriptedLightingMemory lighting = memory.ScriptedLighting ?? NativeBattleScriptedLightingMemory.Unknown();
        NativeBattleGeometryRegisters geometry = memory.GeometryRegisters ?? NativeBattleGeometryRegisters.Unknown();
        NativeBattleScriptedColorRegisters colors = memory.ScriptedColorRegisters ?? NativeBattleScriptedColorRegisters.Unknown();
        PreparedTransform transform = Prepare(lighting, useBackColor: false);
        geometry.Validate();
        colors.Validate();
        Result result = transform.Evaluate(Word(colors.Ir[0]), Word(colors.Ir[1]), Word(colors.Ir[2]));
        return memory with { GeometryRegisters = geometry, ScriptedColorRegisters = result.Publish(colors) };

        static short? Word(int? value) => value is int actual ? unchecked((short)actual) : null;
    }

    internal static PreparedTransform Prepare(NativeBattleScriptedLightingMemory lighting, bool useBackColor = true)
    {
        lighting.Validate();
        return new(ReadLane(0), ReadLane(1), ReadLane(2));

        Lane ReadLane(int row)
        {
            int offset = row * 6;
            return new(Coefficient(offset), Coefficient(offset + 2), Coefficient(offset + 4), useBackColor ? lighting.BackColor?.ReadLane(row) : 0);
        }

        short? Coefficient(int offset)
        {
            return lighting.LightMatrix is { } matrix && matrix.Known[offset] && matrix.Known[offset + 1]
                ? BinaryPrimitives.ReadInt16LittleEndian(matrix.Bytes.AsSpan(offset, 2))
                : null;
        }
    }

    internal readonly record struct PreparedTransform(Lane X, Lane Y, Lane Z)
    {
        internal Result Evaluate(short? x, short? y, short? z) => new(X.Evaluate(x, y, z), Y.Evaluate(x, y, z), Z.Evaluate(x, y, z));
    }

    internal readonly record struct Lane(short? X, short? Y, short? Z, int? Translation)
    {
        internal int? Evaluate(short? x, short? y, short? z)
        {
            double? a = Product(X, x);
            double? b = Product(Y, y);
            double? c = Product(Z, z);
            return Translation is int translation && a is double first && b is double second && c is double third
                ? unchecked(NativePrecision53.RoundInteger(third + second + first) + translation)
                : null;
        }

        private static double? Product(short? coefficient, short? component)
        {
            if (coefficient == 0 || component == 0)
            {
                return 0;
            }
            return coefficient is short scale && component is short value ? scale * (value * (1d / 4096d)) : null;
        }
    }

    internal readonly record struct Result(int? X, int? Y, int? Z)
    {
        internal int? FirstIr => Saturate(X);

        internal NativeBattleScriptedColorRegisters Publish(NativeBattleScriptedColorRegisters colors)
        {
            int? y = Saturate(Y);
            int? z = Saturate(Z);
            int? x = FirstIr;
            uint flags = (X != x ? 0x81000000u : 0) | (Y != y ? 0x80800000u : 0) | (Z != z ? 0x00400000u : 0);
            return colors with { Mac = [X, Y, Z], Ir = [x, y, z], Flags = X.HasValue && Y.HasValue && Z.HasValue ? flags : null };
        }

        private static int? Saturate(int? value) => value is int actual ? Math.Clamp(actual, short.MinValue, short.MaxValue) : null;
    }

    private static short? Word(ImmutableArray<byte?> bytes, int offset)
    {
        return bytes[offset] is { } low && bytes[offset + 1] is { } high ? unchecked((short)(low | high << 8)) : null;
    }

    private static short? Word(ImmutableArray<byte> bytes, ImmutableArray<bool>? known, int offset)
    {
        return known is { } mask && (!mask[offset] || !mask[offset + 1]) ? null : BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(offset, 2));
    }
}
