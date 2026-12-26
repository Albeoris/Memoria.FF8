using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleEffectRenderer
{
    private readonly UnityTextureCache statusTextures = new();

    public void DrawStatuses(ITriangleRenderer renderer, Ff9Battle battle, int width, int height, Func<int, int, Vector3, (Vector2, float)> projectBone)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (statusTextureInUse)
        {
            return;
        }

        BattleStatusCatalog catalog = resources.StatusCatalog;
        int timer = Math.Max(0, battle.Frame - 1) & ushort.MaxValue;
        foreach (BattleUnit actor in battle.Units)
        {
            Ff9BattleEffectPose? pose = ActorPose(actor.MasterSlot);
            if (!actor.Active || !actor.Alive || actor.Status == 0 || (pose?.Hidden ?? actor.Hidden) || actor.IsPlayer && pose?.Motion == 17)
            {
                continue;
            }

            float heading = (pose?.Heading ?? actor.Heading) * (MathF.PI / 180);
            float scale = Ff9BattlePose.Scale(actor, pose?.Scale) / 4096f;
            for (int i = 0; i < catalog.Marks.Length; i++)
            {
                BattleStatusMark mark = catalog.Marks[i];
                if ((actor.Status & mark.Mask) == 0 || (actor.Status & mark.Blocked) != 0)
                {
                    continue;
                }

                BattleIcon joint = actor.Monster?.Icons[mark.Anchor] ?? catalog.Characters[actor.Member!.SerialId][mark.Anchor];
                Vector3 offset = new Vector3(joint.Z * MathF.Sin(heading), -joint.Y, joint.Z * MathF.Cos(heading)) * (16 * scale);
                (Vector2 center, float distance) = projectBone(actor.Slot, joint.Bone, offset);
                if (distance <= 0 || !float.IsFinite(distance))
                {
                    continue;
                }

                // Differentiate the active projection at the joint. This follows the camera through
                // zoom and roll and also works when the model is tilted or facing away.
                float worldToPixels = 0;
                foreach (Vector3 axis in Axes)
                {
                    Vector2 delta = projectBone(actor.Slot, joint.Bone, offset + axis).Item1 - center;
                    worldToPixels += delta.LengthSquared();
                }
                worldToPixels = MathF.Sqrt(worldToPixels * 0.5f);
                float attenuation = distance * catalog.DistanceScale;
                BattleStatusImages images = resources.StatusImages(i);
                if (images.Sprite is FieldSps sprite)
                {
                    PixelImage texture = statusTextures.Get(images.Textures[0]);
                    float size = Math.Min(3, attenuation * mark.Scale) * worldToPixels;
                    float spread = Math.Max(0.33f, 1 / (attenuation * mark.Distance));
                    TriangleBlend blend = mark.Blend switch
                    {
                        0 => TriangleBlend.HalfAdd,
                        1 => TriangleBlend.Add,
                        2 => TriangleBlend.Subtract,
                        3 => TriangleBlend.QuarterAdd,
                        _ => TriangleBlend.Alpha
                    };

                    foreach (SpsSprite particle in sprite.Frames[timer % sprite.Frames.Length])
                    {
                        Vector2 uv = new(particle.Uv.X / 256, 1 - particle.Uv.Y / 256);
                        Vector2 extent = new(sprite.Size.X / 256, -sprite.Size.Y / 256);
                        Vector2 position = center + particle.Center * (spread * size);
                        DrawIcon(renderer, width, height, position, sprite.Size * (2 * size), texture, uv, extent, new Vector4(particle.Color * (2f / 255), 1), blend);
                    }
                }
                else
                {
                    int frame = timer % 9 * images.Textures.Length / 9;
                    PixelImage texture = statusTextures.Get(images.Textures[frame]);
                    float size = Math.Clamp(attenuation, 0.3f, 1) * worldToPixels;
                    Vector2 position = center + new Vector2(mark.Offset.X, -mark.Offset.Y) * size;
                    DrawIcon(renderer, width, height, position, new Vector2(50 * size), texture, Vector2.Zero, Vector2.One, Vector4.One, TriangleBlend.Alpha);
                }
            }
        }
    }

    private static readonly Vector3[] Axes = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];

    private static void DrawIcon(ITriangleRenderer renderer, int width, int height, Vector2 center, Vector2 radius, PixelImage texture, Vector2 uv, Vector2 extent, Vector4 color, TriangleBlend blend)
    {
        Vector2 start = center - radius;
        Vector2 end = center + radius;
        if (start.X >= width || start.Y >= height || end.X < 0 || end.Y < 0)
        {
            return;
        }

        TriangleMaterial material = new(texture, blend, TriangleDepthComparison.Always, false, Sampler: TriangleSampler.LinearClamp);
        TriangleVertex topLeft = new(start, 0, 1, uv, color);
        TriangleVertex topRight = new(new Vector2(end.X, start.Y), 0, 1, uv + new Vector2(extent.X, 0), color);
        TriangleVertex bottomLeft = new(new Vector2(start.X, end.Y), 0, 1, uv + new Vector2(0, extent.Y), color);
        TriangleVertex bottomRight = new(end, 0, 1, uv + extent, color);
        renderer.Draw(topLeft, topRight, bottomLeft, material);
        renderer.Draw(bottomLeft, topRight, bottomRight, material);
    }
}
