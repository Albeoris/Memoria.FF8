using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal readonly record struct NativeBattleFireHeldMotion(int Draw, short DeltaX, short DeltaY, short DeltaZ, short DeltaScale);

public static partial class NativeBattleFireEffect
{
    internal static ImmutableArray<NativeBattleModuleDraw> RedrawHalfFrame(ImmutableArray<NativeBattleModuleDraw> draws, ImmutableArray<NativeBattleFireHeldMotion> motions, uint graphicsFlags)
    {
        if (draws.IsDefault || motions.IsDefault)
        {
            throw new InvalidDataException("Fire held redraw requires its captured sprite occurrences.");
        }
        ImmutableArray<NativeBattleModuleDraw>.Builder? redrawn = (graphicsFlags & 0x201) == 0 ? draws.ToBuilder() : null;
        int moving = 0;
        int occurrences = 0;
        for (int i = 0; i < draws.Length; i++)
        {
            NativeBattleModuleDraw draw = draws[i];
            if (draw is not { Kind: NativeBattleModuleDrawKind.Sprite, Anchor: { } anchor, Resource: { } resource })
            {
                throw new InvalidDataException("Fire held redraw requires a sprite with its native anchor and resource.");
            }
            occurrences += resource.Address == 0xDEDDD8 ? 0 : 1;
            if (resource.Address is 0xDEDC2C or 0xDEDDD8)
            {
                continue;
            }
            if (moving >= motions.Length || motions[moving].Draw != i || (resource.Address != 0xDEDF84 && resource.Id != 5))
            {
                throw new InvalidDataException("Fire held redraw motion lost its matching sprite occurrence.");
            }
            NativeBattleFireHeldMotion motion = motions[moving++];
            if (redrawn is not null)
            {
                int scale = Midpoint(draw.Scale, motion.DeltaScale);
                redrawn[i] = draw with
                {
                    Anchor = anchor with { X = Midpoint(anchor.X, motion.DeltaX), Y = Midpoint(anchor.Y, motion.DeltaY), Z = Midpoint(anchor.Z, motion.DeltaZ) },
                    Scale = scale,
                    DepthOffset = -(scale >> ParticleDepthShift)
                };
            }
        }
        if (moving != motions.Length || occurrences > 256)
        {
            throw new InvalidDataException("Fire held redraw exceeds or disagrees with its native occurrence bank.");
        }
        return redrawn is null ? draws : redrawn.MoveToImmutable();
    }

    private static short Midpoint(int start, short displacement) => unchecked((short)(start + displacement / 2));
}
