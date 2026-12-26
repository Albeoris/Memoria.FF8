using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static class FieldTests
{
    public static void Run(string? gameRoot)
    {
        BackgroundTables();
        BackgroundCoverage();
        MovieCameraAndMask();
        WalkmeshQueries();
        if (gameRoot is not null)
        {
            InstalledField(gameRoot);
            InstalledMovieDepth(gameRoot);
        }
    }

    private static void MovieCameraAndMask()
    {
        byte[] track = new byte[404];
        Write32(track, 0, 3);
        foreach (int sector in new[] { 104, 304 })
        {
            Write16(track, sector, 352);
            Write16(track, sector + 2, 8);
        }
        Write16(track, 122, 1);
        Write16(track, 124, 512);
        Write16(track, 126, 4096);
        Write16(track, 134, 4096);
        Write16(track, 142, 4096);
        Write32(track, 152, 1024);
        Write16(track, 156, -3);
        Write16(track, 158, 7);
        MovieTrack parsed = MovieTrack.Parse(track);
        Require(parsed.CameraAt(0) is { } camera && camera.TryProject(new Vector3(8, -4, 0), out Vector3 xy) && xy == new Vector3(161, 125, 1024), "Movie sector projection");
        Require(parsed.CameraAt(1) == null && parsed.CameraAt(2) == null && parsed.CameraAt(-1) == null, "Movie sector range");
        RejectInvalid(() => MovieTrack.Parse(track.AsSpan(1)));
        track[104] = 0;
        RejectInvalid(() => MovieTrack.Parse(track));

        byte[] json = """{"frames":{"0002":{"frame":{"x":4,"y":1,"w":8,"h":4},"rotated":false,"spriteSourceSize":{"x":22,"y":20,"w":8,"h":4},"sourceSize":{"w":32,"h":24}}}}"""u8.ToArray();
        Dictionary<int, MovieMask> frames = [];
        MovieMask.ReadSheet(json, 3, frames);
        Require(frames[1] == new MovieMask(3, 4, 1, 8, 4, 22, 20, 32, 24), "Trimmed mask relative to movie frame");
        RejectInvalid(() => MovieMask.ReadSheet(json, 4, frames));
    }

    private static void BackgroundCoverage()
    {
        FieldCamera camera = new(16, 16, 100, 0, 0, 0, 0, 0, 0, 0, Matrix4x4.Identity);
        byte[] atlas = new byte[72 * 36 * 4];
        int front = (72 * 2 + 2) * 4;
        int back = front + 36 * 4;
        atlas[front] = 128;
        atlas[front + 3] = 255;
        atlas[back + 2] = 128;
        atlas[back + 3] = 255;
        Require(Pixel(FieldBlend.AddQuarter, 10).SequenceEqual<byte>([128, 0, 128, 255]), "ABR 3 uses full premultiplied RGB");
        atlas[front + 3] = 20;
        Require(Pixel(FieldBlend.Add, 10).SequenceEqual<byte>([10, 0, 128, 255]), "ABR 1 retains coverage down to one percent");
        Require(Pixel(FieldBlend.AddQuarter, 10).SequenceEqual<byte>([0, 0, 128, 255]), "ABR 3 rejects coverage below ten percent");
        atlas[front + 3] = 255;
        atlas[back + 3] = 128;
        Require(Pixel(FieldBlend.Add, 30).SequenceEqual<byte>([0, 0, 64, 255]), "covered background writes depth before the additive queue");

        ReadOnlySpan<byte> Pixel(FieldBlend mode, int depth)
        {
            FieldOverlay layer = new(0, 2, 16, 16, 0, 0, depth, 0, 0, 0, [new FieldSprite(0, 0, 0, 0, mode, 0, 0)]);
            FieldOverlay normal = layer with { Depth = 20, Sprites = [new FieldSprite(1, 0, 0, 0, FieldBlend.Normal, 0, 0)] };
            FieldBackground scene = new(0, 0, 0, 2, [camera], [layer, normal], [], []);
            return FieldRenderer.Render(scene, 72, 36, atlas).Rgba.AsSpan(0, 4);
        }
    }

    private static void BackgroundTables()
    {
        byte[] data = new byte[328];
        Write16(data, 0, data.Length);
        Write16(data, 4, 1);
        Write16(data, 6, 3);
        Write16(data, 10, 1);
        Write32(data, 12, 52);
        Write32(data, 16, 68);
        Write32(data, 24, 236);
        Write32(data, 52, (2 << 8) | 1);
        Write16(data, 60, 256);
        Write32(data, 64, 288);
        data[289] = 1;
        data[290] = 1;
        data[291] = 1;
        for (int i = 0; i < 3; i++)
        {
            int overlay = 68 + 56 * i;
            Write32(data, overlay, (i == 2 ? 80 : 30) << 8 | 2);
            Write16(data, overlay + 4, 16);
            Write16(data, overlay + 6, 16);
            Write16(data, overlay + 12, i == 2 ? 0 : -8);
            Write16(data, overlay + 38, 1);
            Write32(data, overlay + 40, 292 + i * 4);
            Write32(data, overlay + 44, 304 + i * 8);
        }

        Write32(data, 296, 4 << 22 | 3 << 12 | 2);
        Write32(data, 312, 1 << 22);
        Write32(data, 316, 1 << 28);
        Write16(data, 236, 100);
        Write16(data, 238, 4096);
        Write16(data, 246, 4096);
        Write16(data, 254, 4096);
        Write32(data, 264, 100);
        Write16(data, 272, 16);
        Write16(data, 274, 16);

        FieldBackground background = FieldBackground.Parse(data);
        FieldCamera camera = background.Cameras.Single();
        Require(camera.TryProject(new Vector3(3, -2, 0), out Vector3 pixel) && pixel == new Vector3(11, 6, 100), "Camera projection");
        Require(!camera.TryProject(new Vector3(0, 0, -100), out _), "Zero-depth camera rejection");
        FieldSprite second = background.Overlays[1].Sprites.Single();
        Require(second is { AtlasIndex: 1, X: 4, Y: 3, Depth: 2, Blend: FieldBlend.Add }, "Packed sprite data");

        byte[] atlas = new byte[108 * 36 * 4];
        for (int tile = 0; tile < 3; tile++)
        {
            for (int y = 2; y < 34; y++)
            {
                for (int x = 2; x < 34; x++)
                {
                    int offset = ((y * 108) + tile * 36 + x) * 4;
                    atlas[offset + tile] = 255;
                    atlas[offset + 3] = 255;
                }
            }
        }

        FieldFrame first = FieldRenderer.Render(background, 108, 36, atlas);
        Require(first.Width == 32 && first.Height == 32, "Atlas scaling");
        Require(first.Rgba.AsSpan(0, 4).SequenceEqual<byte>([255, 0, 0, 255]), "Clipped front sprite");
        Require(first.Rgba.AsSpan(16 * 4, 4).SequenceEqual<byte>([0, 0, 255, 255]), "Depth-sorted backdrop");
        FieldFrame next = FieldRenderer.Render(background, 108, 36, atlas, frame: 1);
        Require(next.Rgba.AsSpan(0, 4).SequenceEqual<byte>([0, 0, 255, 255]), "Animation hides previous sprite");
        Require(next.Rgba.AsSpan(6 * 32 * 4, 4).SequenceEqual<byte>([0, 255, 255, 255]), "Animation position and additive blend");
        FieldOverlayPose[] poses = [new(true, 8, 0, 0), default, new(true, 0, 0, 80)];
        FieldFrame moved = FieldRenderer.Compose(background, 108, 36, atlas, 0, poses);
        Require(moved.Rgba.AsSpan(0, 4).SequenceEqual<byte>([0, 0, 255, 255]) && moved.Rgba.AsSpan(16 * 4, 4).SequenceEqual<byte>([255, 0, 0, 255]), "Runtime overlay placement");
        poses[0] = poses[0] with { Depth = ushort.MaxValue };
        FieldFrame front = FieldRenderer.Compose(background, 108, 36, atlas, 0, poses);
        Require(front.Rgba.AsSpan(16 * 4, 4).SequenceEqual<byte>([255, 0, 0, 255]), "Signed local overlay depth");
        RejectInvalid(() => FieldRenderer.Render(background, 36, 36, new byte[36 * 36 * 4]));
        RejectInvalid(() => FieldBackground.Parse(data.AsSpan(0, data.Length - 1)));
        data[290] = 3;
        RejectInvalid(() => FieldBackground.Parse(data));
        data[290] = 1;
        Write32(data, 68 + 40, 52);
        RejectInvalid(() => FieldBackground.Parse(data));
        Write32(data, 68 + 40, int.MaxValue);
        RejectInvalid(() => FieldBackground.Parse(data));
    }

    private static void WalkmeshQueries()
    {
        byte[] data = new byte[232];
        Write32(data, 0, unchecked((int)0xacdcdead));
        Span<byte> block = data.AsSpan(4);
        Write16(block, 0, block.Length);
        Write16(block, 8, 20);
        Write16(block, 36, 2);
        Write16(block, 38, 60);
        Write16(block, 40, 6);
        Write16(block, 42, 140);
        Write16(block, 48, 1);
        Write16(block, 50, 164);
        Write16(block, 56, 4);
        Write16(block, 58, 196);
        Write16(block, 164 + 10, -20);
        Write16(block, 164 + 28, 2);
        Write16(block, 164 + 30, 220);
        Write32(block, 224, 1);
        Write16(block, 202, 10);
        Write16(block, 210, 10);
        Write16(block, 212, 10);
        Write16(block, 214, 10);
        Write16(block, 216, 10);
        Write16(block, 218, 10);
        for (int i = 0; i < 2; i++)
        {
            int triangle = 60 + i * 40;
            Write16(block, triangle, 1);
            Write16(block, triangle + 6, -1);
            Write16(block, triangle + 12, i);
            Write16(block, triangle + 14, i == 0 ? 1 : 3);
            Write16(block, triangle + 16, 2);
            for (int edge = 0; edge < 3; edge++)
            {
                Write16(block, triangle + 18 + 2 * edge, i * 3 + edge);
                Write16(block, triangle + 24 + 2 * edge, -1);
            }
        }

        Write16(block, 60 + 28, 1);
        Write16(block, 100 + 24, 0);
        FieldWalkmesh mesh = FieldWalkmesh.Parse(data);
        Require(mesh.TryLocate(2, 2, out FieldLocation start) && start.Position == new Vector3(2, 2, 2), "Floor origins and interpolated height");
        Require(mesh.TryMove(start, 8, 8, out FieldLocation next) && next.TriangleIndex == 1 && next.Position.Y == 8, "Cross a shared edge");
        Require(!mesh.TryMove(next, 15, 8, out FieldLocation stopped) && stopped == next, "Stop at boundary");
        Write16(block, 100, 0x8001);
        mesh = FieldWalkmesh.Parse(data);
        Require(!mesh.TryMove(start, 8, 8, out _) && mesh.TryMove(start, 8, 8, out _, player: false), "Player-specific movement mask");
        Require(mesh.TryLocate(8, 8, out _, attributeMask: 0), "Disabled movement mask");
        Write16(block, 100, 1);
        Write16(block, 60 + 28, -1);
        mesh = FieldWalkmesh.Parse(data);
        Require(mesh.TryLocate(8, 8, out _) && !mesh.TryMove(start, 8, 8, out _), "Disconnected geometry");
        Write16(block, 60 + 12, 4);
        RejectInvalid(() => FieldWalkmesh.Parse(data));
        RejectInvalid(() => FieldWalkmesh.Parse([]));
    }

    private static void InstalledMovieDepth(string gameRoot)
    {
        using Ff9Resources resources = new(gameRoot);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        session.ChangeField(1001);
        for (int tick = 0; tick < 360 && session.State.Movie is not { Playing: true, Frame: 167 }; tick++)
        {
            session.Tick();
        }

        FieldActor actor = session.State.Actors[6];
        Require(session.State.Movie is { Frame: 167 } && actor.FrontCamera == false && !actor.CameraVisible, "actor still behind the movie near plane");
        int frame = session.State.Frame;
        session.Tick();
        Require(session.State.Frame == frame && !actor.CameraVisible, "the intermediate movie tick does not advance visibility");
        Ff9Session skipped = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        session.Tick();
        Require(session.State.Movie is { Frame: 168 } && actor.FrontCamera == true && !actor.CameraVisible, "late movie camera enters the visible range");
        session.Tick();
        Require(!actor.CameraVisible, "late camera latch survives a held frame");
        session.Tick();
        Require(session.State.Movie is { Frame: 169 } && actor.CameraVisible, "movie actor enters on the following script frame");

        FieldActor restored = skipped.State.Actors[6];
        Require(restored.FrontCamera == false && !restored.CameraVisible, "visibility survives a restore between movie steps");
        skipped.SkipMovie();
        skipped.Tick();
        Require(skipped.PlayingMovieBackground == null && skipped.State.Frame == frame + 1 && restored.FrontCamera == true && !restored.CameraVisible, "first field frame samples the static camera after a skip");
        skipped.Tick();
        Require(skipped.State.Frame == frame + 2 && restored.CameraVisible, "normal field cadence and actor visibility resume");
    }

    private static void InstalledField(string gameRoot)
    {
        using UnityArchive archive = UnityArchive.Open(Path.Combine(gameRoot, "StreamingAssets", "p0data11.bin"));
        string key = archive.Assets.Keys.Where(path => path.EndsWith(".bgs.bytes", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).First();
        string folder = key[..key.LastIndexOf('/')];
        FieldBackground background = FieldBackground.Parse(archive.ReadTextAsset(archive.Assets[key]));
        FieldWalkmesh mesh = FieldWalkmesh.Parse(archive.ReadTextAsset(archive.Assets[key.Replace(".bgs.", ".bgi.", StringComparison.OrdinalIgnoreCase)]));
        Require(mesh.TryLocate(mesh.StartPosition.X, mesh.StartPosition.Z, out FieldLocation start, mesh.StartPosition.Y), "Installed field start");
        Require(background.Cameras[0].TryProject(start.Position, out Vector3 projected) && projected.X >= 0 && projected.Y >= 0 && projected.X < background.Cameras[0].Width && projected.Y < background.Cameras[0].Height, "Installed camera projection");
        UnityTexture2D atlas = archive.ReadTexture2D(archive.Assets[folder + "/atlas.png"]);
        byte[] rgba = atlas.DecodeRgba32();
        for (int cameraIndex = 0; cameraIndex < background.Cameras.Count; cameraIndex++)
        {
            FieldFrame image = FieldRenderer.Render(background, atlas.Width, atlas.Height, rgba, cameraIndex);
            Require(image.Width == background.Cameras[cameraIndex].Width * FieldRenderer.Scale && image.Height == background.Cameras[cameraIndex].Height * FieldRenderer.Scale, "Installed camera dimensions");
            Require(image.Rgba.Any(value => value is > 0 and < 255), "Installed field color data");
            if (cameraIndex == 0)
            {
                FieldFrame second = FieldRenderer.Render(background, atlas.Width, atlas.Height, rgba, frame: 1);
                Require(!image.Rgba.AsSpan().SequenceEqual(second.Rgba), "Installed background animation");
            }
        }
    }

    private static void Write16(Span<byte> data, int offset, int value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(data[offset..], (ushort)value);
    }

    private static void Write32(Span<byte> data, int offset, int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(data[offset..], value);
    }

    private static void RejectInvalid(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidDataException)
        {
            return;
        }

        throw new InvalidOperationException("Accepted malformed field resource.");
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Failed field check: {description}.");
        }
    }
}
