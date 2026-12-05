using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverNativeRenzokukenVisualStep(CrossoverNativeRenzokukenEntryState State, NativeBattleGraphicsModel Model, ImmutableArray<NativeBattleRenzokuken160Sound> Sounds, ImmutableArray<NativeBattleRenzokuken160SharedTask> SharedTasks);

internal static partial class CrossoverNativeRenzokukenEntry
{
    public static CrossoverNativeRenzokukenVisualStep AdvanceVisuals(CrossoverNativeRenzokukenEntryState source, NativeBattleGraphicsModel caster, NativeBattleGraphicsResource resource, NativeBattleTriggerWidget? widget, NativeBattleCameraProjection projection, short roll, NativeBattleSummonColors colors, NativeBattleLogicalOrdering? priorOrdering = null)
    {
        if (source.Callbacks < 2 || source.Frame.Effect.ReturnedDescriptor == 0 || caster.ModelId4 != source.CasterModelId || (caster.Flags0 & 2) == 0)
        {
            throw new InvalidOperationException("Renzokuken visual callbacks require their active source replacement and descriptor.");
        }
        ushort variant = source.Resources.ActorResource.MagicId;
        NativeBattleRenzokukenVariantProfile? profile = variant == 160 ? null : NativeBattleRenzokukenVariantProfile.ForEffect(variant);
        NativeBattlePoseSource pose = resource.PoseSource ?? throw new InvalidDataException("Renzokuken has no original source body pose.");
        NativeBattleActionMatrix view = projection.View ?? throw new InvalidDataException("Renzokuken has no host projection in source coordinates.");
        NativeBattleRenzokuken160Resources resources = source.Resources with { DefaultModelColor = colors.Transition };
        NativeBattleLogicalOrdering ordering = priorOrdering ?? NativeBattleLogicalOrdering.Clear();
        short depth = source.StageDepth;
        ImmutableArray<NativeBattleRenzokuken160Sound>.Builder sounds = ImmutableArray.CreateBuilder<NativeBattleRenzokuken160Sound>();
        ImmutableArray<NativeBattleRenzokuken160SharedTask>.Builder shared = ImmutableArray.CreateBuilder<NativeBattleRenzokuken160SharedTask>();
        NativeBattleRenzokuken160Frame frame = profile is null ? NativeBattleRenzokuken160Controller.Advance600930(source.Frame, AdvanceChild, AdvanceParticles) : NativeBattleRenzokukenVariantController.AdvanceRoot(source.Frame, profile, AdvanceChild, AdvanceParticles);
        return new(source with { Frame = frame, Callbacks = source.Callbacks + 1, Ordering = ordering, StageDepth = depth }, caster, sounds.ToImmutable(), shared.ToImmutable());

        NativeBattleRenzokuken160State Core(NativeBattleRenzokuken160Frame current) => profile is null ? current.Memory.Renzokuken160! : NativeBattleRenzokukenVariantController.ReadState(current).Core;

        NativeBattleGraphicsModel ReadModel(BattleModelOwner actor) => actor == source.SourceOwner ? caster : throw new InvalidDataException("Renzokuken queried an unbound graphics actor.");

        NativeBattleRenzokuken160ChildStep AdvanceChild(NativeBattleRenzokuken160Frame current, NativeBattleEffectTaskPool pool, int slot)
        {
            ImmutableArray<byte> segments = Core(current).AbSegments;
            if (segments.IsEmpty && widget is { SourceMagicId: ushort magic } && magic == variant)
            {
                segments = widget.Block.Segments;
            }
            NativeBattleRenzokuken160Inputs inputs = new(0, segments, ReadModel, Execute)
            {
                ReadBoneCount = actor => actor == source.SourceOwner ? pose.BoneCount : throw new InvalidDataException("Renzokuken queried an unbound skeleton."),
                ReadBone = (actor, bone, fraction) => NativeBattlePoseMatrices.ReadBone(ReadModel(actor), pose, checked((byte)bone), fraction),
                ReadWeaponTip = actor => NativeBattleRenzokuken160Controller.ReadWeaponTip5FFEE0(ReadModel(actor), resource)
            };
            uint callback = pool.Slots[slot].Callback;
            return profile is not null ? callback switch
            {
                var id when id == profile.ControllerCallback => NativeBattleRenzokukenVariantController.AdvanceController(current, pool, slot, inputs, resources, profile),
                var id when id == profile.TrailCallback => NativeBattleRenzokuken160Controller.Advance5FFAA0(current, pool, slot, inputs, view, projection, current.Memory.ScriptedGraphics, colors),
                var id when id == profile.SpiralCallback => NativeBattleRenzokuken160Controller.Advance5FFFE0(current, pool, slot, inputs),
                var id when id == profile.ContactCallback => NativeBattleRenzokuken160Controller.Advance600110(current, pool, slot, inputs, resources, profile.ImpactCallback, profile.HasContactOffsets ? contact => ContactOrigin(current, contact) : null),
                var id when id == profile.ImpactCallback => NativeBattleRenzokuken160Controller.Advance6004A0(current, pool, slot, inputs, resources, view, projection, colors),
                0x61F590 when variant == 141 => NativeBattleRenzokukenVariantController.Advance61F590(current, pool, slot, inputs, resources, view, projection, colors),
                0x5A8340 when variant == 259 => NativeBattleRenzokukenVariantController.Advance5A8340(current, pool, slot, inputs, resources, view, projection, colors),
                0x58D130 when variant == 332 => NativeBattleRenzokukenVariantController.Advance58D130(current, pool, slot, inputs, resources, view, projection, colors),
                0x58D2D0 when variant == 332 => NativeBattleRenzokukenVariantController.Advance58D2D0(current, pool, slot, inputs, resources, view, projection, colors),
                0x58B3A0 when variant == 333 => NativeBattleRenzokukenVariantController.Advance58B3A0(current, pool, slot, inputs, resources, view, projection, colors),
                0x58B520 when variant == 333 => NativeBattleRenzokukenVariantController.Advance58B520(current, pool, slot, inputs, resources, view, projection, colors),
                _ => throw new NotSupportedException($"Renzokuken{variant} callback {callback:X} has no source owner.")
            } : callback switch
            {
                0x5FF180 => NativeBattleRenzokuken160Controller.Advance5FF180(current, pool, slot, inputs, resources),
                0x5FFAA0 => NativeBattleRenzokuken160Controller.Advance5FFAA0(current, pool, slot, inputs, view, projection, current.Memory.ScriptedGraphics, colors),
                0x5FFFE0 => NativeBattleRenzokuken160Controller.Advance5FFFE0(current, pool, slot, inputs),
                0x600110 => NativeBattleRenzokuken160Controller.Advance600110(current, pool, slot, inputs, resources),
                0x6004A0 => NativeBattleRenzokuken160Controller.Advance6004A0(current, pool, slot, inputs, resources, view, projection, colors),
                0x600780 => NativeBattleRenzokuken160Controller.Advance600780(current, pool, slot, inputs, resources, view, projection, colors),
                _ => throw new NotSupportedException($"Renzokuken160 callback {callback:X} has no source owner.")
            };
        }

        NativeBattleRenzokukenContactOrigin ContactOrigin(NativeBattleRenzokuken160Frame current, int contact)
        {
            NativeBattleRenzokuken160State state = Core(current);
            NativeBattleActionMatrix body = caster.GeometryWorldMatrix ?? throw new InvalidDataException("Renzokuken contact has no source actor matrix.");
            ImmutableArray<NativeBattleVector> offsets = resources.ContactOffsets ?? throw new InvalidDataException("Renzokuken contact has no source offset table.");
            NativeBattleVector offset = NativeBattleGfMatrices.RotateShort56C4F0(body, offsets[contact]);
            NativeBattleVector origin = new(unchecked((short)(state.Origin.X + offset.X)), unchecked((short)(state.Origin.Y + offset.Y)), unchecked((short)(state.Origin.Z + offset.Z)));
            return new(origin, null);
        }

        NativeBattleRenzokuken160Frame AdvanceParticles(NativeBattleRenzokuken160Frame current) => NativeBattleRenzokuken160Controller.AdvanceParticles600980(current, resources, 0, (actual, sprite) =>
        {
            NativeBattleRenzokuken160SpritePackets drawn = NativeBattleRenzokuken160Drawing.DrawSprite571C80(sprite, projection, view, roll);
            NativeBattleEffectPacketWrite written = NativeBattleEffectPacketArena.Append(actual.Memory, Cursor(actual), ordering, drawn.Packets, NativeBattleEffectGouraudWrites.FullDword);
            ordering = written.Ordering;
            return new(actual with { Memory = written.Memory, Effect = actual.Effect with { DrawArenaOffset = written.Cursor } }, drawn.AnimationEnded);
        });

        NativeBattleRenzokuken160Frame Execute(NativeBattleRenzokuken160Frame current, NativeBattleRenzokuken160Operation operation)
        {
            switch (operation)
            {
                case NativeBattleRenzokuken160ActorFlags flags:
                    caster = caster with { Flags0 = flags.Flags };
                    break;
                case NativeBattleRenzokuken160ActorColor color:
                    caster = caster with { Color40 = color.Color };
                    break;
                case NativeBattleRenzokuken160Stage stage:
                    depth = checked((short)stage.Intensity);
                    break;
                case NativeBattleRenzokuken160Sound sound:
                    sounds.Add(sound);
                    break;
                case NativeBattleRenzokuken160SharedTask task:
                    shared.Add(task);
                    break;
                case NativeBattleRenzokuken160TrailDraw trail:
                    return Append(current, trail.Packets, trail.CursorAdvance);
                case NativeBattleRenzokuken160MeshDraw mesh:
                    return Append(current, mesh.Packets, null);
                default:
                    throw new InvalidDataException("Renzokuken emitted a source resource operation outside its entry.");
            }
            return current;
        }

        NativeBattleRenzokuken160Frame Append(NativeBattleRenzokuken160Frame current, NativeBattleGfGeometryBatch batch, int? advance)
        {
            int start = Cursor(current);
            NativeBattleEffectPacketWrite written = NativeBattleEffectPacketArena.Append(current.Memory, start, ordering, batch);
            ordering = written.Ordering;
            return current with { Memory = written.Memory, Effect = current.Effect with { DrawArenaOffset = advance is int bytes ? checked(start + bytes) : written.Cursor } };
        }

        static int Cursor(NativeBattleRenzokuken160Frame current) => current.Effect.DrawArenaOffset ?? throw new InvalidDataException("Renzokuken lost its native packet cursor.");
    }
}
