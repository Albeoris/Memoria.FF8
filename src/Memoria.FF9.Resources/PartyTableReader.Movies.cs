using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed record EndingSequence(int Destination, int FirstMovie, int SecondMovie, int Song, int SongFade);
public sealed record MovieSoundNames(string Prefix, IReadOnlyDictionary<string, string> Overrides)
{
    public string Resolve(string movie) => Overrides.GetValueOrDefault(movie) ?? Prefix + movie;
}

internal sealed partial class PartyTableReader
{
    internal EndingSequence ReadEnding()
    {
        Open("HonoluluFieldMain", "FF9FieldMapMain");
        LocateField(Ldfld, "nextMapNo", "FF9StateFieldMap");
        int destination = Number();
        Branch(Bne_un);

        Open("EndingMain", "HonoUpdate");
        int first = ReadMovie();
        int second = ReadMovie();
        Open("EndingMain", "<HonoUpdate>m__10");
        LocateCall("FF9Snd", "ff9endsnd_song_play");
        Expect(Pop);
        int song = Number();
        int fade = Number();
        Expect(Ldc_i4_0);
        if (Number() != 127 || fade < 0 || song < 0)
        {
            throw Invalid();
        }
        Method(Call, "ff9endsnd_song_vol_fade");
        return new EndingSequence(destination, first, second, song, fade);

        int ReadMovie()
        {
            LocateField(Ldsfld, "MBGDiscTable", "MBG");
            int disc = Number();
            Expect(Ldelem_ref);
            int movie = Number();
            Token(Ldelema);
            Field(Ldfld, "name");
            Method(Callvirt, "LoadMovie");
            if ((uint)disc > byte.MaxValue || (uint)movie > byte.MaxValue)
            {
                throw Invalid();
            }
            return disc << 8 | movie;
        }
    }

    internal MovieSoundNames ReadMovieSounds(string language)
    {
        Open("SoundLib", "GetMovieSoundIndex");
        Token(Ldsfld);
        Expect(Stloc_0);
        Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
        while (Next(Ldarg_0))
        {
            Expect(Ldarg_0);
            string key = Text() ?? throw Invalid();
            Method(Call, "Equals");
            Branch(Brfalse);
            string value;
            if (Next(Ldstr))
            {
                value = Text() ?? throw Invalid();
            }
            else
            {
                Token(Call);
                Field(Ldfld, "CurrentLanguage");
                Expect(Stloc_1);
                string common = Text() ?? throw Invalid();
                Expect(Stloc_2, Ldloc_1);
                if (Text() != "Japanese")
                {
                    throw Invalid();
                }
                Method(Call, "op_Equality");
                Branch(Brfalse);
                string localized = Text() ?? throw Invalid();
                Expect(Stloc_2);
                string directory = Text() ?? throw Invalid();
                Expect(Ldloc_2);
                Method(Call, "Concat");
                value = directory + (language == "JP" ? localized : common);
            }
            Expect(Stloc_0);
            Branch(Br);
            if (!names.TryAdd(key, value))
            {
                throw Invalid();
            }
        }
        string prefix = Text() ?? throw Invalid();
        Expect(Ldarg_0);
        Method(Call, "Concat");
        return new MovieSoundNames(prefix, names);
    }
}
