using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private void DrawNativePrimitiveSprite(NativeBattlePreparedPrimitiveFrame frame, in NativeBattleLogicalCommandView command, NativeBattlePrimitiveDrawMode drawMode, byte pass, NativeBattleEffectTextureState? textures, NativeBattlePrimitiveCapabilities? capabilities, NativeBattlePcTextureWindowCache? textureWindowCache, IReadOnlyList<NativeBattleTextureReplacement>? replacements, NativeBattleEffectTextureState? previousTextureOwner, TextureReplacementReuse replacementReuse, NativeBattleSamplerState samplerState)
    {
        bool semi = (command.Opcode & 2) != 0;
        if (pass == 1 && semi || pass == 2 && !semi)
        {
            return;
        }
        ImmutableArray<NativeBattleSprite64Corner> corners = NativeBattleSprite64Geometry.ExpandWords(command.WordSpan, command.Flags20);
        NativeBattlePrimitiveDepthState depthState = frame.LastDepthState ?? throw new NotSupportedException("Native sprite rendering requires its retained depth owner.");
        NativeBattlePrimitiveColorState colorState = frame.LastColorState ?? throw new NotSupportedException("Native sprite rendering requires its retained diffuse color owner.");
        ReadOnlySpan<int> sourceDepths = command.VertexPayloadSpan;
        bool perspective = !sourceDepths.IsEmpty && sourceDepths[0] != 0 && (frame.LastDescriptorPerspective ?? throw new NotSupportedException("Native sprite rendering requires its executed descriptor depth mode."));
        ImmutableArray<int> depths = sourceDepths.IsEmpty ? [] : [sourceDepths[0], sourceDepths[0], sourceDepths[0], sourceDepths[0]];
        ImmutableArray<NativeBattlePrimitiveDepthVertex> projected = depthState.Project461220(command.OrderingBucket ?? throw new InvalidDataException("Native sprite lacks its original OT bucket."), perspective, command.Flags20, depths);
        int mode = drawMode.BlendMode ?? throw new NotSupportedException("Native sprite diffuse color requires its executed ABR.");
        NativeBattlePrimitiveColor diffuse = colorState.Textured(command.WordSpan[0], semi, mode, false);
        TexturePrimitiveSample firstSample = new(corners[0].TextureU, corners[0].TextureV);
        PixelImage texture = ResolveNativePrimitiveTexture(frame, command, drawMode, textures, capabilities, textureWindowCache, replacements, colorState, previousTextureOwner, replacementReuse, samplerState, 0, false, out NativeTextureSampling sampling, firstSample);
        NativeBattlePrimitiveViewportProjector viewportProjector = default;
        Submit(command, 0, semi ? mode : -1, texture, sampling);
        if (!semi)
        {
            uint filter = drawMode.SpriteFilter?.Current ?? throw new NotSupportedException("Native opaque sprite requires its retained filter control.");
            if (filter != 0)
            {
                NativeSoftwareNormalViewportDerived viewport = drawMode.NormalViewport ?? throw new NotSupportedException("Native filtered sprite requires its executed normal viewport.");
                if (viewport.ScaleFlags != 0)
                {
                    if (TextureFiltering)
                    {
                        samplerState.Apply(NativeBattleSamplerTransition.OpaqueQueued0);
                        texture = ResolveNativePrimitiveTexture(frame, command, drawMode, textures, capabilities, textureWindowCache, replacements, colorState, previousTextureOwner, replacementReuse, samplerState, 0, false, out sampling, firstSample);
                    }
                    Submit(command, 4, 0, texture, sampling);
                }
            }
        }

        void Submit(in NativeBattleLogicalCommandView command, int offset, int blend, PixelImage texture, NativeTextureSampling sampling)
        {
            PrimitiveVertex a = At(command, 0);
            PrimitiveVertex b = At(command, 1);
            PrimitiveVertex c = At(command, 2);
            QueueNativePrimitive(a, b, c, texture, blend, pass, actorOpacity: frame.ActorOpacity(command.PresentationActorId), sampler: sampling.Sampler);
            QueueNativePrimitive(b, At(command, 3), c, texture, blend, pass, actorOpacity: frame.ActorOpacity(command.PresentationActorId), sampler: sampling.Sampler);

            PrimitiveVertex At(in NativeBattleLogicalCommandView command, int index)
            {
                NativeBattleSprite64Corner corner = corners[index];
                if (!viewportProjector.IsPrepared)
                {
                    viewportProjector = new(ProjectionBounds, command.Flags20, drawMode);
                }
                Vector2 position = viewportProjector.Project(unchecked(corner.X + offset), unchecked(corner.Y + offset));
                Vector2 uv = new Vector2(corner.TextureU, corner.TextureV) * sampling.Scale + sampling.Offset;
                return new(position.X, position.Y, projected[index].Depth, projected[index].ReciprocalW, uv, diffuse.Rgb, 127);
            }
        }
    }
}
