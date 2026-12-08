using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal sealed record NativeBattleHeldCastingTask(NativeBattleModuleKind Kind, ImmutableArray<byte> Payload);

internal sealed record NativeBattleHeldCastingFrame(ImmutableArray<NativeBattleHeldCastingTask?> Tasks, NativeBattleHeldEffectView View, bool Frozen);

public sealed partial record NativeBattleModuleState
{
    internal static bool HasCastingHalfFrame(NativeBattleModuleKind kind) => kind is NativeBattleModuleKind.CastingRing5753A0 or NativeBattleModuleKind.CastingGround575250 or NativeBattleModuleKind.CastingParticle574F50 or NativeBattleModuleKind.CastingTrail5751A0;

    internal static ImmutableArray<NativeBattleModuleDraw> RedrawCastingHalfFrame(ImmutableArray<NativeBattleModuleDraw> draws, NativeBattleHeldCastingFrame source)
    {
        if (draws.IsDefault || source.Tasks.IsDefault || draws.Length != source.Tasks.Length)
        {
            throw new InvalidDataException("Held casting redraw requires the preceding module draw occurrences.");
        }
        ImmutableArray<NativeBattleModuleDraw>.Builder result = draws.ToBuilder();
        for (int i = 0; i < draws.Length; i++)
        {
            NativeBattleModuleDraw draw = draws[i];
            if (draw.Kind == NativeBattleModuleDrawKind.Sound)
            {
                continue;
            }
            NativeBattleHeldCastingTask task = source.Tasks[i] ?? throw new InvalidDataException("Held casting redraw lost its module callback source.");
            if (draw.PresentationOwnerEffect is not null || !HasCastingHalfFrame(task.Kind))
            {
                throw new NotSupportedException("Held casting redraw requires an ordinary registered module draw.");
            }
            if (!source.Frozen)
            {
                result[i] = RedrawCastingOccurrence(draw, task);
            }
        }
        return result.MoveToImmutable();
    }

    private static NativeBattleModuleDraw RedrawCastingOccurrence(NativeBattleModuleDraw draw, NativeBattleHeldCastingTask task)
    {
        ImmutableArray<byte> payload = task.Payload;
        short phase = S16(payload, 0);
        switch (task.Kind)
        {
            case NativeBattleModuleKind.CastingRing5753A0 when phase < 15:
            {
                NativeBattleVector scale = draw.MeshScale ?? throw new InvalidDataException("Held casting ring requires its source mesh scale.");
                return draw with { MeshScale = scale with { Y = Half(scale.Y, S16(payload, 22)) }, MeshFade = draw.MeshFade + (phase >= 5 ? 409 / 2 : 0) };
            }
            case NativeBattleModuleKind.CastingGround575250 when phase < 14:
            {
                NativeBattleVector scale = draw.MeshScale ?? throw new InvalidDataException("Held casting ground requires its source mesh scale.");
                short radius = Half(scale.X, S16(payload, 18));
                return draw with { MeshScale = scale with { X = radius, Z = radius }, MeshFade = draw.MeshFade + (phase >= 0 ? 292 / 2 : 0) };
            }
            case NativeBattleModuleKind.CastingParticle574F50 when phase < 18:
            {
                NativeBattleModuleAnchor center = ReadAnchor(payload, 4);
                short angle = Half(S16(payload, 12), S16(payload, 14));
                short radius = S16(payload, 20);
                radius = Half(radius, radius >> 6);
                NativeBattleVector offset = NativeBattlePoseMatrices.RotateVector(new(0, angle, 0), new(0, 0, unchecked((short)-radius)));
                return draw with
                {
                    Anchor = center with
                    {
                        X = unchecked((short)(center.X + offset.X)),
                        Y = unchecked((short)(Half(center.Y, S16(payload, 10)) + offset.Y)),
                        Z = unchecked((short)(center.Z + offset.Z))
                    }
                };
            }
            case NativeBattleModuleKind.CastingTrail5751A0 when phase > 0:
            {
                NativeBattleModuleAnchor anchor = draw.Anchor ?? throw new InvalidDataException("Held casting trail requires its source sprite position.");
                short scale = Half(draw.Scale, -64);
                return draw with { Anchor = anchor with { Y = Half(anchor.Y, S16(payload, 10)) }, Scale = scale, DepthOffset = -(scale >> 3) };
            }
            default:
                return draw;
        }
    }

    private static short Half(int source, int displacement) => unchecked((short)(source + (short)displacement / 2));
}
