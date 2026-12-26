using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed record MovieBackground(MovieTrack Track, IReadOnlyDictionary<int, MovieMask> Masks, Func<int, UnityTexture2D> ReadSheet)
{
    internal int MovieId { get; init; }

    // NG-195. The camera and mask hold different frames while the movie keeps playing.
    public FieldCamera? CameraAt(int frame)
    {
        return Track.CameraAt(MovieId == 0x409 && frame is >= 1152 and <= 1155 ? 1151 : frame);
    }

    public bool TryGetMask(int map, int frame, out MovieMask mask)
    {
        // The imported sheet keys are zero-based. Only field 2933 uses the
        // original image number directly as a sheet key.
        int key = map == 2933 ? frame : frame + 1;
        if (MovieId == 0x409 && key is >= 1150 and <= 1154)
        {
            key = 1149;
        }
        return Masks.TryGetValue(key - 1, out mask);
    }
}

public sealed partial class Ff9Resources
{
    public MovieBackground? ReadMovieBackground(int id)
    {
        string name = MovieName(id);
        UnityArchive common = Bundle(7);
        if (!common.Assets.TryGetValue($"assets/resources/commonasset/mbgdata/{name}.mbgdata.bytes", out UnityObject? track))
        {
            return null;
        }
        MovieTrack dataTrack = MovieTrack.Parse(common.ReadTextAsset(track));
        if (!dataTrack.Frames.Any(frame => frame.Camera != null))
        {
            return null;
        }

        string prefix = $"embeddedasset/movie/mask/{name}/{name}_";
        UnityArchive embedded = Archive(Path.Combine(data, "resources.assets"));
        Dictionary<int, MovieMask> masks = [];
        for (int sheet = 0; embedded.Assets.TryGetValue($"{prefix}{sheet}.txt", out UnityObject? descriptor); sheet++)
        {
            MovieMask.ReadSheet(embedded.ReadTextAsset(descriptor), sheet, masks);
        }
        return new MovieBackground(dataTrack, masks, sheet => embedded.ReadTexture2D(Find(embedded, $"{prefix}{sheet}"))) { MovieId = id };
    }
}
