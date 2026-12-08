using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static partial class NativeEffectProgramAliases
{
    private static bool IsReviewedCannonProgram(NativeBattleEffectBinding binding)
    {
        return binding is { Effect: 151, Entry: NativeBattleCannonBlow151Profile.Entry, Initializer: NativeBattleCannonBlow151Profile.Initializer } &&
            binding.InitializerResource == new NativeBattleEffectInitializerResource("mag150.tim", NativeBattleCannonBlow151Profile.InitializerGlobal);
    }

    private static NativeBattleModuleResource SmokeSprite(NativeBattleModuleResource source, int paletteRow, int blend)
    {
        byte[] bytes = source.Bytes.ToArray();
        int frames = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8));
        for (int frame = 0; frame < frames; frame++)
        {
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(10 + 2 * frame));
            int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset)) & int.MaxValue;
            for (int part = 0; part < count; part++)
            {
                Span<byte> sprite = bytes.AsSpan(offset + 4 + 20 * part, 20);
                ushort clut = BinaryPrimitives.ReadUInt16LittleEndian(sprite[6..]);
                ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(sprite[14..]);
                BinaryPrimitives.WriteUInt16LittleEndian(sprite[6..], (ushort)((clut & 0x3F) | (paletteRow << 6)));
                BinaryPrimitives.WriteUInt16LittleEndian(sprite[14..], (ushort)((flags & ~0x60) | (blend << 5)));
                sprite[3] |= 2;
            }
        }
        return source with { Bytes = [.. bytes] };
    }
}
