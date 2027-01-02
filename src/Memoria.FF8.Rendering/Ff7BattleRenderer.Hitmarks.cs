using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private readonly Dictionary<(int Sprite, int Palette), Ff7BattleBillboardRenderer> hitmarks = [];

    private Ff7BattleBillboardRenderer LoadSharedHitmarkBillboard(string name, int frameCount, TriangleBlend blend = TriangleBlend.Add)
    {
        PcTexture atlas = grenadeTexture ?? throw new InvalidOperationException("FFVII battle impacts require the original shared hitmark atlas.");
        IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(Read(MagicArchive(), name));
        if (frames.Count != frameCount)
        {
            throw new InvalidDataException($"FFVII battle impact {name} has an unexpected frame count.");
        }
        return new(frames, [atlas], _ => 0, blend);
    }

    private void DrawHitmark(ITriangleRenderer renderer, Ff7BattleHitmarkState state, CameraView view)
    {
        if (state.Completed || state.Anchor is not { } point)
        {
            return;
        }
        IReadOnlyList<Ff7BattleHitmarkCue> cues = state.Definition.Cues;
        for (int i = 0; i < cues.Count; i++)
        {
            Ff7BattleHitmarkCue cue = cues[i];
            int frame = state.Frame - cue.Frame;
            if (frame < 0 || frame >= cue.FrameCount)
            {
                continue;
            }
            if (!hitmarks.TryGetValue((cue.Sprite, cue.Palette), out Ff7BattleBillboardRenderer? sprites))
            {
                PcTexture texture = grenadeTexture ?? throw new InvalidOperationException("FFVII hitmark presentation requires its original battle effect texture.");
                int source = cue.Sprite == 8 ? 5 : cue.Sprite;
                IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = Ff7BattleHitmarkResources.ReadSprite(MagicArchive(), source);
                if (frames.Count != cue.FrameCount)
                {
                    throw new InvalidDataException("FFVII hitmark continuation has a different native frame count.");
                }
                sprites = new(frames, [texture], _ => 0, TriangleBlend.Add, paletteOverride: cue.Palette, useColorKey: true);
                hitmarks.Add((cue.Sprite, cue.Palette), sprites);
            }
            Vector3 anchor = SpriteAnchor(point.X, point.Y, point.Z, state.CollisionRadius, view) + new Vector3(state.Flipped ? -cue.OffsetX : cue.OffsetX, -cue.OffsetY, 0);
            float scale = cue.Scale / 4096f;
            sprites.Draw(renderer, frame, anchor, view.Width, view.Height, view.Focal, scale, state.Flipped ? 3 : 0, axes: cue.Sprite == 8 ? SpriteRoll(512) : null);
        }
    }
}
