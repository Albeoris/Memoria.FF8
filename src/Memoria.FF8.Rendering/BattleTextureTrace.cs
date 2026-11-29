namespace Memoria.FF8.Rendering;

public sealed class BattleTextureTrace
{
    public long DecodeTicks { get; internal set; }
    public long Decodes { get; internal set; }
    public long DecodedPixels { get; internal set; }
    public long ModelReplacementTicks { get; internal set; }
    public long ModelReplacementCalls { get; internal set; }
    public long ModelReplacementImages { get; internal set; }
    public long ModelReplacementPixels { get; internal set; }
    public long EffectReplacementTicks { get; internal set; }

    public void Reset()
    {
        DecodeTicks = 0;
        Decodes = 0;
        DecodedPixels = 0;
        ModelReplacementTicks = 0;
        ModelReplacementCalls = 0;
        ModelReplacementImages = 0;
        ModelReplacementPixels = 0;
        EffectReplacementTicks = 0;
    }
}
