using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleEffectRenderer
{
    private readonly UnityTextureCache statusTextures = new();

    private readonly Ff9SpsMaterials statusMaterials = new(resources, reciprocalDepth: true);
    private readonly List<StatusMarker> markers = [];

    private readonly record struct StatusMarker(int Index, int Queue, Vector3 Point, int Order);

    internal void DrawStatuses(ITriangleRenderer renderer, Ff9Battle battle, Ff9BattleRenderer.View view, Func<int, int, Vector3> jointPosition)
    {
        DrawStatuses(renderer, new BattleSceneFrame(battle), view, jointPosition);
    }

    internal void DrawStatuses(ITriangleRenderer renderer, BattleSceneFrame battle, Ff9BattleRenderer.View view, Func<int, int, Vector3> jointPosition)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (statusTextureInUse)
        {
            return;
        }

        BattleStatusCatalog catalog = resources.StatusCatalog;
        int timer = Math.Max(0, battle.Frame - 1) & ushort.MaxValue;
        markers.Clear();
        foreach (BattleUnit actor in battle.Units)
        {
            Ff9BattleEffectPose? pose = ActorPose(actor.MasterSlot);
            if (!actor.Active || !actor.Alive || actor.Status == 0 || (pose?.Hidden ?? actor.Hidden) || actor.IsPlayer && pose?.Motion == 17)
            {
                continue;
            }

            float heading = (pose?.Heading ?? actor.Heading) * (MathF.PI / 180);
            float scale = (pose?.Scale ?? actor.Scale) / 4096f;
            for (int i = 0; i < catalog.Marks.Length; i++)
            {
                BattleStatusMark mark = catalog.Marks[i];
                if ((actor.Status & mark.Mask) == 0 || (actor.Status & mark.Blocked) != 0)
                {
                    continue;
                }

                BattleIcon joint = actor.Monster?.Icons[mark.Anchor] ?? catalog.Characters[actor.Member!.SerialId][mark.Anchor];
                Vector3 offset = new Vector3(joint.Z * MathF.Sin(heading), -joint.Y, joint.Z * MathF.Cos(heading)) * (16 * scale);
                Vector3 point = Vector3.Transform(jointPosition(actor.MasterSlot, joint.Bone) + offset, view.Camera);
                if (point.Z >= 1 && float.IsFinite(point.Z))
                {
                    int queue = statusMaterials[mark.Sprite == null ? 0 : mark.Blend].Queue;
                    markers.Add(new StatusMarker(i, queue, point, markers.Count));
                }
            }
        }

        markers.Sort(static (a, b) =>
        {
            int order = a.Queue.CompareTo(b.Queue);
            if (order == 0)
            {
                order = b.Point.Z.CompareTo(a.Point.Z);
            }
            return order != 0 ? order : a.Order.CompareTo(b.Order);
        });
        foreach (StatusMarker marker in markers)
        {
            BattleStatusMark mark = catalog.Marks[marker.Index];
            BattleStatusImages images = resources.StatusImages(marker.Index);
            Vector3 point = marker.Point;
            float attenuation = view.CameraDistance(point) * catalog.DistanceScale;
            if (images.Sprite is FieldSps sprite)
            {
                TriangleMaterial material = statusMaterials[mark.Blend].Material with { Texture = statusTextures.Get(images.Textures[0]) };
                float size = Math.Min(3, attenuation * mark.Scale);
                float spread = Math.Max(0.33f, 1 / (attenuation * mark.Distance));
                SpsSprite[] particles = sprite.Frames[timer % sprite.Frames.Length];
                for (int i = 0; i < particles.Length; i++)
                {
                    SpsSprite particle = particles[i];
                    Vector2 uv = new(particle.Uv.X / 256, 1 - particle.Uv.Y / 256);
                    Vector2 extent = new(sprite.Size.X / 256, -sprite.Size.Y / 256);
                    // The vertical offset is scaled in quarter units before expansion.
                    Vector2 delta = new((int)(particle.Center.X * spread), (int)(particle.Center.Y * spread / 4) * 4);
                    float offset = (particles.Length - i) / 100f;
                    DrawIcon(renderer, view, point, size, delta, offset, sprite.Size * 2, uv, extent, new Vector4(particle.Color * (2f / 255), 1), material);
                }
            }
            else
            {
                int frame = timer % 9 * images.Textures.Length / 9;
                TriangleMaterial material = statusMaterials[0].Material with { Texture = statusTextures.Get(images.Textures[frame]) };
                float size = Math.Clamp(attenuation, 0.3f, 1);
                Vector2 delta = new(mark.Offset.X, -mark.Offset.Y);
                DrawIcon(renderer, view, point, size, delta, mark.Offset.Z, new Vector2(50), Vector2.Zero, Vector2.One, Vector4.One, material);
            }
        }
    }

    private static void DrawIcon(ITriangleRenderer renderer, Ff9BattleRenderer.View view, Vector3 point, float size, Vector2 delta, float offset, Vector2 radius, Vector2 uv, Vector2 extent, Vector4 color, in TriangleMaterial material)
    {
        float z = point.Z - offset * size / view.Near;
        if (z < 1)
        {
            return;
        }

        float depth = 1 / z;
        float pixels = view.Focal * depth * size / view.Near;
        Vector2 center = view.Project(point) + delta * pixels;
        Vector2 start = center - radius * pixels;
        Vector2 end = center + radius * pixels;
        if (start.X >= view.Width || start.Y >= view.Height || end.X < 0 || end.Y < 0)
        {
            return;
        }

        TriangleVertex topLeft = new(start, depth, 1, uv, color);
        TriangleVertex topRight = new(new Vector2(end.X, start.Y), depth, 1, uv + new Vector2(extent.X, 0), color);
        TriangleVertex bottomLeft = new(new Vector2(start.X, end.Y), depth, 1, uv + new Vector2(0, extent.Y), color);
        TriangleVertex bottomRight = new(end, depth, 1, uv + extent, color);
        renderer.Draw(topLeft, topRight, bottomLeft, material);
        renderer.Draw(bottomLeft, topRight, bottomRight, material);
    }
}
