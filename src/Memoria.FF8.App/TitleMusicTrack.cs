using System.Globalization;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;

namespace Memoria.FF8;

internal sealed record TitleMusicTrack(string Key, string Label)
{
    internal const string Default = "default";
    internal const string Off = "off";
    internal const int Ff8Default = 96;
    private const string TrackPrefix = "track:";

    internal static TitleMusicTrack[] ReadFf8(ResourceService resources, ModCatalogSnapshot catalog)
    {
        var files = resources.GetSource<IGameFileSource>() ?? throw new NotSupportedException("The selected FFVIII installation has no file catalog.");
        var replacements = new ExternalMusicResolver(catalog);
        return new NativeMusicCatalog(resources).MusicFiles()
            .Where(track => files.FileExists(new ResourceKey(track.Filename).Path["data/".Length..]) || replacements.Resolve(track.Filename) is not null)
            .Select(track => new TitleMusicTrack(TrackPrefix + track.Id.ToString(CultureInfo.InvariantCulture), Path.GetFileNameWithoutExtension(track.Filename)))
            .ToArray();
    }

    internal static TitleMusicTrack[] ReadFf7(Ff7Installation installation, IReadOnlyList<string> names)
    {
        HashSet<string> available = new(Ff7MusicResources.AvailableTitleTracks(installation, names.Skip(1)), StringComparer.Ordinal);
        return ReadFf7(names, available.Contains);
    }

    internal static TitleMusicTrack[] ReadFf7(IReadOnlyList<string> names, Func<string, bool> isAvailable)
    {
        return names.Skip(1).Select(name => name.ToLowerInvariant()).Distinct(StringComparer.Ordinal).Where(isAvailable)
            .Select(name => new TitleMusicTrack(TrackPrefix + name, name)).ToArray();
    }

    internal static int? ResolveFf8(string selection, IReadOnlyList<TitleMusicTrack> tracks)
    {
        if (selection == Off)
        {
            return null;
        }
        return tracks.Any(track => track.Key == selection) ? int.Parse(selection.AsSpan(TrackPrefix.Length), CultureInfo.InvariantCulture) : Ff8Default;
    }

    internal static string ResolveFf7(string selection, IReadOnlyList<TitleMusicTrack> tracks, IReadOnlyList<string> names)
    {
        return tracks.Any(track => track.Key == selection) ? selection[TrackPrefix.Length..] : names[Ff7Scene.ResolveTitleMusicTrack(names)];
    }
}
