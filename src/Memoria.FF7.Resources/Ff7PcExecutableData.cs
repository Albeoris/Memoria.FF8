using System.Buffers.Binary;
using System.Text;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public const string SupportedSha256 = "26998200234F7A49A700BDC1AE5D0A43FD001CC909871A366CF82BDFFAA351C9";

    internal const string Steam2013EnglishSha256 = "68CF1B8C1D732CC00A1DDB02CED161F7C94B06680D9E8641A11C7361417375C2";

    private readonly (string[] Videos, string[] Cameras) commonMovies;
    private readonly (string[] Videos, string[] Cameras)[] discMovies;

    private Ff7PcExecutableData(short[] sinCos, ushort[] angles, (string[] Videos, string[] Cameras) commonMovies, (string[] Videos, string[] Cameras)[] discMovies, string[] musicNames, byte[] fieldRandomTable, byte fieldRandomStep, int[] soundPan, int[] soundVolume, byte[] materiaClasses, short[] materiaStatModifiers, byte[] cameraShakeRandomTable, Ff7PcFieldPresentationData presentation, byte[] fieldEntryFadeAlpha)
    {
        NativePresentation = presentation;
        NativeFieldEntryFadeAlpha = Array.AsReadOnly(fieldEntryFadeAlpha);
        NativeSinCos = Array.AsReadOnly(sinCos);
        NativeArcAngleWords = Array.AsReadOnly(angles);
        NativeArcAngles = Array.AsReadOnly(angles.Select(angle => checked((byte)angle)).ToArray());
        this.commonMovies = commonMovies;
        this.discMovies = discMovies;
        MovieFiles = Array.AsReadOnly<string>([.. commonMovies.Videos, .. discMovies[0].Videos]);
        MusicNames = Array.AsReadOnly(musicNames);
        NativeFieldRandomTable = Array.AsReadOnly(fieldRandomTable);
        FieldRandomStep = fieldRandomStep;
        NativeSoundPan = Array.AsReadOnly(soundPan);
        NativeSoundVolume = Array.AsReadOnly(soundVolume);
        NativeMateriaClasses = Array.AsReadOnly(materiaClasses);
        NativeMateriaStatModifiers = Array.AsReadOnly(materiaStatModifiers);
        NativeCameraShakeRandomTable = Array.AsReadOnly(cameraShakeRandomTable);
    }

    public Ff7PcFieldPresentationData NativePresentation { get; }
    public IReadOnlyList<byte> NativeFieldEntryFadeAlpha { get; }
    public IReadOnlyList<short> NativeSinCos { get; }
    public IReadOnlyList<ushort> NativeArcAngleWords { get; }
    public IReadOnlyList<byte> NativeArcAngles { get; }
    public IReadOnlyList<string> MovieFiles { get; }
    public IReadOnlyList<string> MusicNames { get; }
    public IReadOnlyList<byte> NativeFieldRandomTable { get; }
    public byte FieldRandomStep { get; }
    public IReadOnlyList<int> NativeSoundPan { get; }
    public IReadOnlyList<int> NativeSoundVolume { get; }
    public IReadOnlyList<byte> NativeMateriaClasses { get; }
    public IReadOnlyList<short> NativeMateriaStatModifiers { get; }
    public IReadOnlyList<byte> NativeCameraShakeRandomTable { get; }
    public float FieldNearPlane => 50;
    public float FieldFarPlane => 32000;
    public ushort InitialField => 116;
    public short InitialX => 0;
    public short InitialY => 0;
    public ushort InitialTriangle => 0;
    public byte InitialDirection => 0;
    public byte InitialPersistentBank3Byte0 => 1;
    public IReadOnlyList<byte> InitialParty => Array.AsReadOnly(new byte[] { 0, 255, 255 });
    public ushort InitialAvailableCharacters => 1;

    /// <summary>Converts the original script volume to hundredths of a decibel, before shared host output preferences.</summary>
    public int NativeSoundGain(int volume)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(volume);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(volume, 127);
        return NativeSoundVolume[volume];
    }

    public byte[] CreateInitialPersistentVariables()
    {
        byte[] data = new byte[1280];
        data[28] = 255;
        data[29] = 255;
        data[256 + 9] = 0;
        data[256 + 10] = 255;
        data[256 + 11] = 255;
        data[768] = InitialPersistentBank3Byte0;
        data[768 + 104] = 255;
        return data;
    }

    public static Ff7PcExecutableData LoadForPlay(Ff7Installation installation)
    {
        if (!installation.SupportsResourceLanguage)
        {
            throw new NotSupportedException("The verified Steam 2013 FF7 profile supports English resources only.");
        }
        Ff7PcExecutableData native = Load(installation);
        if (!installation.HasDigitalDiscMedia)
        {
            throw new InvalidDataException("FF7 gameplay requires a verified digital installation: the current Steam/GOG layout at ff7/workingdir/data, or English Steam 2013 with data and ff7_en.exe.");
        }
        Ff7ResourceRole[] missing = installation.MissingGameplayResources();
        if (missing.Length != 0)
        {
            throw new InvalidDataException($"The selected FF7 installation is incomplete for resource language '{installation.Language}'. Missing resources: {string.Join(", ", missing)}. Finish installing the game or verify its files in Steam or GOG Galaxy.");
        }
        return native;
    }

    public static Ff7PcExecutableData Load(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        byte[] directions = image.ReadVirtual(0x908E30, 1024);
        byte[] arc = image.ReadVirtual(0x9067C0, 258);
        short[] sinCos = new short[512];
        ushort[] angles = new ushort[129];
        for (int i = 0; i < sinCos.Length; i++)
        {
            sinCos[i] = BinaryPrimitives.ReadInt16LittleEndian(directions.AsSpan(i * 2));
            if (sinCos[i] < -4096 || sinCos[i] > 4096)
            {
                throw new InvalidDataException("FF7 native direction table exceeds its fixed-point range.");
            }
        }
        for (int i = 0; i < angles.Length; i++)
        {
            angles[i] = BinaryPrimitives.ReadUInt16LittleEndian(arc.AsSpan(i * 2));
            if (angles[i] > 32)
            {
                throw new InvalidDataException("FF7 native angle table exceeds its octant range.");
            }
        }
        (string[] Videos, string[] Cameras) ReadMovies(uint video, uint camera, int count)
        {
            return (ReadMovieNames(image, video, count, ".avi"), ReadMovieNames(image, camera, count, ".cam"));
        }

        var commonMovies = ReadMovies(0x7BAE80, 0x7BB028, 20);
        (string[] Videos, string[] Cameras)[] discMovies =
        [
            ReadMovies(0x7BAED0, 0x7BB078, 34),
            ReadMovies(0x7BAF58, 0x7BB100, 41),
            ReadMovies(0x7BB000, 0x7BB1A8, 10)
        ];
        byte[] musicPointers = image.ReadVirtual(0x9684C8, 99 * 4);
        string[] musicNames = new string[99];
        for (int index = 0; index < musicNames.Length; index++)
        {
            uint address = BinaryPrimitives.ReadUInt32LittleEndian(musicPointers.AsSpan(index * 4));
            byte[] name = image.ReadVirtual(address, 32);
            int terminator = Array.IndexOf(name, (byte)0);
            if (terminator < 1 || name.AsSpan(0, terminator).ContainsAnyInRange((byte)128, byte.MaxValue))
            {
                throw new InvalidDataException("FF7 music resource name is not bounded ASCII.");
            }
            string music = Encoding.ASCII.GetString(name, 0, terminator);
            if (music.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
            {
                throw new InvalidDataException("FF7 music resource identity is invalid.");
            }
            musicNames[index] = music;
        }
        byte[] nativePan = image.ReadVirtual(0x967860, 128 * 4);
        int[] soundPan = new int[128];
        for (int index = 0; index < soundPan.Length; index++)
        {
            soundPan[index] = BinaryPrimitives.ReadInt32LittleEndian(nativePan.AsSpan(index * 4));
            if (soundPan[index] is < -10000 or > 10000)
            {
                throw new InvalidDataException("FF7 native sound panning exceeds the device range.");
            }
        }
        byte[] nativeVolume = image.ReadVirtual(0x967660, 128 * 4);
        int[] soundVolume = new int[128];
        for (int index = 0; index < soundVolume.Length; index++)
        {
            soundVolume[index] = BinaryPrimitives.ReadInt32LittleEndian(nativeVolume.AsSpan(index * 4));
            if (soundVolume[index] is < -10000 or > 0)
            {
                throw new InvalidDataException("FF7 native sound volume exceeds the device attenuation range.");
            }
        }
        if (soundVolume[0] != -10000 || soundVolume[^1] != 0)
        {
            throw new InvalidDataException("FF7 native sound volume endpoints are invalid.");
        }
        byte[] materiaIndices = image.ReadVirtual(0x91ABF8, 16);
        byte[] materiaClasses = image.ReadVirtual(0x91ABF0, materiaIndices.Max() + 1);
        byte[] resolvedMateriaClasses = materiaIndices.Select(index => materiaClasses[index]).ToArray();
        byte[] nativeStatModifiers = image.ReadVirtual(0x8FEEC8, 17 * 16);
        short[] materiaStatModifiers = new short[17 * 8];
        for (int index = 0; index < materiaStatModifiers.Length; index++)
        {
            materiaStatModifiers[index] = BinaryPrimitives.ReadInt16LittleEndian(nativeStatModifiers.AsSpan(index * 2));
        }
        byte[] fieldEntryFadeAlpha = image.ReadVirtual(0x906A78, 257);
        if (fieldEntryFadeAlpha[0] != 0 || fieldEntryFadeAlpha[256] != 255 || fieldEntryFadeAlpha.Zip(fieldEntryFadeAlpha.Skip(1)).Any(pair => pair.First > pair.Second))
        {
            throw new InvalidDataException("FF7 native field-entry fade alpha table has invalid endpoints or ordering.");
        }
        return new Ff7PcExecutableData(sinCos, angles, commonMovies, discMovies, musicNames, image.ReadVirtual(0x9059A0, 256), image.ReadVirtual(0x905E50, 1)[0], soundPan, soundVolume, resolvedMateriaClasses, materiaStatModifiers, image.ReadVirtual(0x905920, 256), ReadFieldPresentationData(image), fieldEntryFadeAlpha) { NativeMateriaRequirementGroups = ReadMateriaRequirementGroups(image) };
    }

    private static Ff7PcExecutableImage GetNativeImage(Ff7Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        return installation.PcExecutableImage;
    }

    internal (string Video, string? Camera) ReadMovie(int movieId, int disc)
    {
        if (disc is < 1 or > 3)
        {
            throw new InvalidDataException("The FFVII movie disc is outside its original execution-data table.");
        }
        int sharedCount = commonMovies.Videos.Length;
        var table = movieId < sharedCount ? commonMovies : discMovies[disc - 1];
        int index = movieId < sharedCount ? movieId : movieId - sharedCount;
        if ((uint)index >= table.Videos.Length)
        {
            throw new InvalidDataException("The FFVII movie index is outside its original execution-data table for the current disc.");
        }
        bool withoutCamera = (disc, movieId) is (1, 36) or (2, 42) or (3, 20 or 21 or 23 or 28);
        return (table.Videos[index], withoutCamera ? null : table.Cameras[index]);
    }

    private static string[] ReadMovieNames(Ff7PcExecutableImage image, uint tableAddress, int count, string extension)
    {
        byte[] pointers = image.ReadVirtual(tableAddress, count * 4);
        string[] movies = new string[count];
        for (int index = 0; index < movies.Length; index++)
        {
            uint address = BinaryPrimitives.ReadUInt32LittleEndian(pointers.AsSpan(index * 4));
            byte[] name = image.ReadVirtual(address, 64);
            int terminator = Array.IndexOf(name, (byte)0);
            if (terminator < 1 || name.AsSpan(0, terminator).ContainsAnyInRange((byte)128, byte.MaxValue))
            {
                throw new InvalidDataException("FF7 movie resource name is not bounded ASCII.");
            }
            string movie = Encoding.ASCII.GetString(name, 0, terminator);
            if (Path.GetFileName(movie) != movie || !movie.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("FF7 movie resource identity is invalid.");
            }
            movies[index] = movie;
        }
        return movies;
    }
}
