using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>6C6A00's dual cursor projected overlay, original body layer and height-fade packets.</summary>
public static class NativeBattleQuezacotlSkinnedPackets
{
    private static readonly ImmutableArray<int> EmptyDepths = [0, 0, 0, 0];

    public static NativeBattleQuezacotlSkinBatch Emit6C6A00(ReadOnlySpan<byte> face, IReadOnlyList<NativeBattleQuezacotlSkinnedVertex> vertices, NativeBattleQuezacotlSkinContext context, NativeBattleSummonColors colors, int commonOffset = 0, int effectOffset = 0)
    {
        return Emit6C6A00(face, vertices, context, colors, commonOffset, effectOffset, context.PilotIdentity);
    }

    internal static NativeBattleQuezacotlSkinBatch Emit6C6A00(ReadOnlySpan<byte> face, IReadOnlyList<NativeBattleQuezacotlSkinnedVertex> vertices, NativeBattleQuezacotlSkinContext context, NativeBattleSummonColors colors, int commonOffset, int effectOffset, NativeBattlePilotVisualIdentity? pilotIdentity)
    {
        bool quad = face.Length == 20;
        int count = quad ? 4 : 3;
        if (face.Length is not (16 or 20) || vertices.Count != count || context.DepthShift > 31 || context.WindowBefore3.IsDefault || context.WindowBefore3.Length != 3 || context.WindowAfter3.IsDefault || context.WindowAfter3.Length != 3)
        {
            throw new InvalidDataException("Native6C6A00 requires its original FT3/FT4 face, projected vertices and E2 templates.");
        }
        byte combined = 0;
        byte shared = 255;
        bool hasWorld = true;
        for (int corner = 0; corner < count; corner++)
        {
            NativeBattleQuezacotlSkinnedVertex vertex = vertices[corner];
            combined |= vertex.Flags;
            shared &= vertex.Flags;
            hasWorld &= vertex.World.HasValue;
        }
        if (combined >= 0x10 || shared != 0)
        {
            return new([], 0, 0);
        }
        Span<uint> screens = stackalloc uint[count];
        Span<short> fades = stackalloc short[count];
        for (int corner = 0; corner < count; corner++)
        {
            screens[corner] = vertices[corner].Screen ?? throw new NotSupportedException("Native6C6A00 requires its executed6C74D0 screen DWORD.");
        }
        int union = 0;
        int intersection = 0xFFFF;
        for (int corner = 0; corner < count; corner++)
        {
            short fade = vertices[corner].Fade ?? throw new NotSupportedException("Native6C6A00 requires its actual height-fade WORD.");
            fades[corner] = fade;
            union |= unchecked((ushort)fade);
            intersection &= unchecked((ushort)fade);
        }
        if (union == 0 || NativeBattleModulePackets.Nclip(screens[0], screens[1], screens[2]) < 0)
        {
            return new([], 0, 0);
        }
        Span<int> depths = stackalloc int[4];
        depths[3] = 0;
        uint sum = 0;
        for (int corner = 0; corner < count; corner++)
        {
            ushort depth = vertices[corner].QuarterDepth ?? throw new NotSupportedException("Native6C6A00 requires its quarter-depth WORDs.");
            depths[corner] = depth;
            sum += depth;
        }
        uint average = unchecked(sum * (quad ? 0x100u : 0x155u)) >> 12;
        int bucket = checked(context.TableBaseBucket + ((int)average >> context.DepthShift));
        ImmutableArray<int> payload = ImmutableArray.Create<int>(depths);
        ImmutableArray<NativeBattleQuezacotlSkinWrite>.Builder writes = ImmutableArray.CreateBuilder<NativeBattleQuezacotlSkinWrite>(intersection == 4096 ? 4 : 8);
        uint sourceUv0 = BinaryPrimitives.ReadUInt32LittleEndian(face[8..]);
        uint sourceUv1 = BinaryPrimitives.ReadUInt32LittleEndian(face[12..]);
        ushort sourceUv2 = BinaryPrimitives.ReadUInt16LittleEndian(face[(quad ? 16 : 6)..]);
        ushort sourceUv3 = quad ? BinaryPrimitives.ReadUInt16LittleEndian(face[18..]) : (ushort)0;
        int effect = effectOffset;
        int packetLayer = 0;
        int commonLength = quad ? 40 : 32;
        Window(context.WindowBefore3);
        SkinWrites overlay = new(commonLength, commonOffset, retainOwnedStorage: true);
        overlay.Word(0, (uint)(commonLength / 4 - 1) << 24);
        overlay.Word(4, context.OverlayRgb | (quad ? 0x2E000000u : 0x26000000u));
        Span<int> us = stackalloc int[count];
        Span<int> vs = stackalloc int[count];
        for (int corner = 0; corner < count; corner++)
        {
            us[corner] = vertices[corner].U ?? throw new NotSupportedException("Native6C6A00 requires its generated IR1 texture BYTE.");
        }
        for (int corner = 0; corner < count; corner++)
        {
            vs[corner] = vertices[corner].V ?? throw new NotSupportedException("Native6C6A00 requires its generated IR2 texture BYTE.");
        }
        Adjust(us, context.UOffset, context.UPeriod);
        Adjust(vs, context.VOffset, context.VPeriod);
        for (int corner = 0; corner < count; corner++)
        {
            overlay.Word(8 + corner * 8, screens[corner]);
            overlay.Byte(12 + corner * 8, unchecked((byte)us[corner]));
            overlay.Byte(13 + corner * 8, unchecked((byte)vs[corner]));
        }
        overlay.Word16(14, context.Clut);
        overlay.Word16(22, context.TexturePage);
        Link(NativeBattleQuezacotlSkinBank.Common, overlay);
        Window(context.WindowAfter3);
        if (intersection == 4096)
        {
            SkinWrites body = new(commonLength, effect, retainOwnedStorage: true);
            body.Word(0, (uint)(commonLength / 4 - 1) << 24);
            body.Word(4, context.ModelRgb | (quad ? 0x2C000000u : 0x24000000u));
            Body(body, false, screens);
            Link(NativeBattleQuezacotlSkinBank.Effect, body);
            effect = checked(effect + commonLength);
        }
        else
        {
            int texturedLength = quad ? 52 : 40;
            int flatLength = quad ? 36 : 28;
            SkinWrites body = new(texturedLength, effect, retainOwnedStorage: true);
            SkinWrites glow = new(flatLength, checked(effect + texturedLength), retainOwnedStorage: true);
            body.Word(0, (uint)(texturedLength / 4 - 1) << 24);
            body.Word(4, quad ? 0x3E000000u : 0x36000000u);
            glow.Word(0, (uint)(flatLength / 4 - 1) << 24);
            Body(body, true, screens);
            for (int corner = 0; corner < count; corner++)
            {
                glow.Word(8 + corner * 8, screens[corner]);
            }
            writes.Add(new(NativeBattleQuezacotlSkinBank.Effect, body.Attempt(null)));
            writes.Add(new(NativeBattleQuezacotlSkinBank.Effect, glow.Attempt(null)));
            SkinWrites bodyColors = new(texturedLength, effect, retainOwnedStorage: true);
            Span<int> ir = stackalloc int[] { (byte)context.ModelRgb, (byte)(context.ModelRgb >> 8), (byte)(context.ModelRgb >> 16) };
            for (int corner = 0; corner < count; corner++)
            {
                //45E0E0 loads RGB once. Each45E9D0 uses the preceding IR result, so attenuation is cumulative.
                for (int component = 0; component < 3; component++)
                {
                    ir[component] = Math.Clamp(NativePrecision53.RoundInteger(ir[component] * (fades[corner] * (double)colors.FixedScale)), short.MinValue, short.MaxValue);
                    bodyColors.Byte(4 + corner * 12 + component, unchecked((byte)ir[component]));
                    body.Byte(4 + corner * 12 + component, unchecked((byte)ir[component]));
                }
            }
            Link(NativeBattleQuezacotlSkinBank.Effect, bodyColors, body.Words());
            SkinWrites glowColors = new(flatLength, checked(effect + texturedLength), retainOwnedStorage: true);
            for (int corner = 0; corner < count; corner++)
            {
                int level = fades[corner] >> 5;
                uint rgb = unchecked((uint)(level * 0x010101));
                glowColors.Word(4 + corner * 8, rgb + (corner == 0 ? quad ? 0x3A000000u : 0x32000000u : 0));
                glow.Word(4 + corner * 8, rgb + (corner == 0 ? quad ? 0x3A000000u : 0x32000000u : 0));
            }
            Link(NativeBattleQuezacotlSkinBank.Effect, glowColors, glow.Words());
            effect = checked(effect + texturedLength + flatLength);
            SkinWrites mode = new(8, effect, retainOwnedStorage: true);
            mode.Word(0, 0x01000000);
            mode.Word(4, 0xE1000240);
            Link(NativeBattleQuezacotlSkinBank.Effect, mode);
            effect = checked(effect + 8);
        }
        return new(writes.MoveToImmutable(), commonLength, effect - effectOffset);

        void Window(ImmutableArray<uint> template)
        {
            SkinWrites window = new(12, effect, retainOwnedStorage: true);
            for (int index = 0; index < 3; index++)
            {
                window.Word(index * 4, template[index]);
            }
            Link(NativeBattleQuezacotlSkinBank.Effect, window);
            effect = checked(effect + 12);
        }

        void Link(NativeBattleQuezacotlSkinBank bank, SkinWrites packet, ImmutableArray<uint> words = default)
        {
            ImmutableArray<uint> command = words.IsDefault ? packet.Words() : words;
            uint opcode = command[1] >> 24 & 0xFC;
            ImmutableArray<int> vertexPayload = EmptyDepths;
            // 45C7A0 selects the current depth FIFO by opcode, including command bits ORed from the model color.
            if (opcode is >= 0x20 and <= 0x3C)
            {
                if ((opcode & 8) != 0)
                {
                    vertexPayload = quad ? payload : [context.PriorDepthFifo ?? throw new NotSupportedException("Native45C7A0 quad opcode after only three quarter-depth loads requires the retained SZ0 WORD."), payload[0], payload[1], payload[2]];
                }
                else
                {
                    vertexPayload = quad ? [payload[1], payload[2], payload[3], 0] : payload;
                }
            }
            NativeBattlePilotVisualGeometry? geometry = null;
            if ((command[1] >> 24 & 0xE0) == 0x20 && pilotIdentity is { } identity && hasWorld && (((command[1] >> 24 & 8) != 0) == quad))
            {
                geometry = new(identity with { Primitive = unchecked(identity.Primitive * 397 + (int)bank * 31 + packetLayer++) }, vertices[0].World!.Value, vertices[1].World!.Value, vertices[2].World!.Value, quad ? vertices[3].World!.Value : default, (byte)count) { DepthQuantum = 4, DepthDivisor = 4 };
            }
            NativeBattleGeometryPrimitive primitive = new(bucket, command, vertexPayload) { PilotGeometry = geometry };
            writes.Add(new(bank, packet.Attempt(primitive)));
        }

        void Body(SkinWrites packet, bool gouraud, ReadOnlySpan<uint> positions)
        {
            for (int corner = 0; corner < count; corner++)
            {
                packet.Word(8 + corner * (gouraud ? 12 : 8), positions[corner]);
            }
            packet.Word(12, sourceUv0);
            packet.Word(gouraud ? 24 : 20, sourceUv1);
            packet.Word16(gouraud ? 36 : 28, sourceUv2);
            if (quad)
            {
                packet.Word16(gouraud ? 48 : 36, sourceUv3);
            }
        }
    }

    private static void Adjust(Span<int> coordinates, int offset, byte period)
    {
        int minimum = coordinates[0];
        foreach (int value in coordinates)
        {
            minimum = Math.Min(minimum, value);
        }
        int spread = 0;
        foreach (int value in coordinates)
        {
            spread |= value - minimum;
        }
        int combined = 0;
        foreach (ref int value in coordinates)
        {
            value = unchecked((spread > 128 ? (value - 128) & 255 : value) + offset);
            combined |= value;
        }
        if (combined > 255)
        {
            foreach (ref int value in coordinates)
            {
                value = unchecked((byte)(value - period));
            }
        }
    }
}
