namespace Memoria.FF8.Runtime;

/// <summary>45EE80's PC normal-light/color depth interpolation, including its float stores and register saturation.</summary>
public static class NativeBattleScriptedNormalDepthColor
{
    internal readonly record struct PreparedColor(uint Material, float Red, float Green, float Blue, float FarRed, float FarGreen, float FarBlue);

    public static NativeBattleScriptedColorRegisters Transform45EE80(NativeBattleScriptedLightingMemory lighting, NativeBattleVector normal, uint material, short cue, NativeBattleModelRendererRegisters far, NativeBattleScriptedColorRegisters registers)
    {
        lighting.Validate();
        registers.Validate();
        return ApplyDepthCue(PrepareColor(lighting, normal, material, far), cue, registers);
    }

    internal static PreparedColor Prepare(NativeBattleScriptedLightingMemory lighting, NativeBattleVector normal, uint material, NativeBattleModelRendererRegisters far)
    {
        lighting.Validate();
        return PrepareColor(lighting, normal, material, far);
    }

    internal static NativeBattleScriptedColorRegisters Transform45EE80(PreparedColor prepared, short cue, NativeBattleScriptedColorRegisters registers)
    {
        registers.Validate();
        return ApplyDepthCue(prepared, cue, registers);
    }

    private static PreparedColor PrepareColor(NativeBattleScriptedLightingMemory lighting, NativeBattleVector normal, uint material, NativeBattleModelRendererRegisters far)
    {
        NativeBattleScriptedLightingMatrix light = lighting.LightMatrix ?? throw new NotSupportedException("Native normal color requires its current light matrix controls.");
        NativeBattleScriptedLightingMatrix color = lighting.ColorMatrix ?? throw new NotSupportedException("Native normal color requires its current color matrix controls.");
        NativeBattleScriptedBackColor back = (lighting.BackColor ?? throw new NotSupportedException("Native normal color requires its current back-color controls.")).RequireKnown();
        Span<short> lightWords = stackalloc short[9];
        light.CopyRotation(lightWords);
        Span<short> colorWords = stackalloc short[9];
        color.CopyRotation(colorWords);
        Span<float> lit = stackalloc float[3];
        for (int row = 0; row < 3; row++)
        {
            double z = (float)(lightWords[row * 3 + 2] / 4096d) * (double)normal.Z;
            double y = (float)(lightWords[row * 3 + 1] / 4096d) * (double)normal.Y;
            double x = (float)(lightWords[row * 3] / 4096d) * (double)normal.X;
            float value = (float)((z + y) + x);
            lit[row] = BitConverter.SingleToInt32Bits(value) < 0 ? 0f : value;
        }
        ReadOnlySpan<double> backgrounds = stackalloc double[3] { back.Red, (float)back.Green, (float)back.Blue };
        Span<float> colored = stackalloc float[3];
        for (int channel = 0; channel < 3; channel++)
        {
            double first = (float)(colorWords[channel * 3] / 4096d) * (double)lit[0] + backgrounds[channel];
            double second = first + (float)(colorWords[channel * 3 + 1] / 4096d) * (double)lit[1];
            double third = second + (float)(colorWords[channel * 3 + 2] / 4096d) * (double)lit[2];
            colored[channel] = (float)(third * ((byte)(material >> (channel * 8)) / 256d));
        }
        return new(material, colored[0], colored[1], colored[2],
            unchecked((int)(far.FarRed ?? throw new NotSupportedException("Native normal depth color requires its current far-red control."))),
            unchecked((int)(far.FarGreen ?? throw new NotSupportedException("Native normal depth color requires its current far-green control."))),
            unchecked((int)(far.FarBlue ?? throw new NotSupportedException("Native normal depth color requires its current far-blue control."))));
    }

    private static NativeBattleScriptedColorRegisters ApplyDepthCue(PreparedColor prepared, short cue, NativeBattleScriptedColorRegisters registers)
    {
        NativeBattleScriptedNormalColor.ColorResult result = Calculate45EE80(prepared, cue);
        return result.Publish(registers.Rgb[1], registers.Rgb[2], registers.NormalInput, registers.NormalInputKnown, prepared.Material, result.Flags);
    }

    internal static NativeBattleScriptedNormalColor.ColorResult Calculate45EE80(PreparedColor prepared, short cue)
    {
        Span<int> mac = stackalloc int[3];
        Span<int> ir = stackalloc int[3];
        ReadOnlySpan<uint> irFlags = stackalloc uint[3] { 0x81000000, 0x80800000, 0x00400000 };
        ReadOnlySpan<uint> rgbFlags = stackalloc uint[3] { 0x00200000, 0x00100000, 0x00080000 };
        uint flags = 0;
        uint output = prepared.Material & 0xFF000000u;
        ReadOnlySpan<float> colors = stackalloc float[3] { prepared.Red, prepared.Green, prepared.Blue };
        ReadOnlySpan<float> distant = stackalloc float[3] { prepared.FarRed, prepared.FarGreen, prepared.FarBlue };
        double fraction = cue / 4096d;
        for (int channel = 0; channel < 3; channel++)
        {
            float colored = colors[channel];
            double interpolated = BitConverter.SingleToInt32Bits(colored) < 0 ? distant[channel] * fraction : (distant[channel] - (double)colored) * fraction + colored;
            int value = NativePrecision53.RoundInteger(interpolated);
            mac[channel] = value;
            ir[channel] = Math.Clamp(value, 0, 32767);
            if ((uint)value > 32767)
            {
                flags |= irFlags[channel];
            }
            int rgb = value >> 4;
            if ((uint)rgb > 255)
            {
                flags |= rgbFlags[channel];
            }
            output |= (uint)Math.Clamp(rgb, 0, 255) << (channel * 8);
        }
        return new(mac[0], mac[1], mac[2], ir[0], ir[1], ir[2], output, flags);
    }
}
