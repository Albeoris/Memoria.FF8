using System.Text.Json.Serialization;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public FieldMusicState Music { get; set; }
}

public sealed partial class Ff9Session
{
    public int? BattleMusic => Battle == null ? null : resources.ReadEncounterMusic(World != null).Track(State.Map, Battle.Resources.Id);

    private void FinishBattleMusic()
    {
        if (Battle is { MusicFaded: true } && (BattleMusic is not int id || Progress.Music.Current is { Held: false } track && track.Id == id))
        {
            Progress.Music = Progress.Music.Apply(Ff9Battle.MuteMusic);
        }
    }
}

public readonly record struct FieldTrack(int Id, int Volume = 127, int Pitch = 0, bool Held = false);

/// <summary>Music requested by the script, independent of mixer and decoder lifetime.</summary>
public readonly record struct FieldMusicState(FieldTrack? Current, FieldTrack? Suspended)
{
    public static bool IsMusic(FieldSound cue) => (cue.Command & 0x3000) == 0;

    public FieldMusicState Apply(FieldSound cue)
    {
        if (!IsMusic(cue))
        {
            return this;
        }

        // Script operands are signed. The sound protocol uses a 16-bit code.
        int command = cue.Command & 0xffbf;
        switch (command)
        {
            case 0:
            case 0x0700:
                bool load = command == 0x0700;
                if (Current is { } current && current.Id == cue.Id)
                {
                    return load ? this : this with { Current = current with { Held = false } };
                }
                if (Suspended is { } saved && saved.Id == cue.Id)
                {
                    return load ? this with { Current = null } : Resume(saved);
                }
                return this with { Current = new FieldTrack(cue.Id, Held: load) };
            case 0x0800:
                if (Current is { } track && (cue.Id == -1 || cue.Id == track.Id))
                {
                    return new FieldMusicState(null, track with { Held = true });
                }
                return this;
            case 0x0900:
                return Suspended is { } previous ? Resume(previous) : this;
            case 0x0109:
                return this with { Current = null };
            default:
                return new FieldMusicState(Adjust(Current, cue, command), Adjust(Suspended, cue, command));
        }
    }

    private static FieldMusicState Resume(FieldTrack track) => new(track with { Held = false }, null);

    private static FieldTrack? Adjust(FieldTrack? value, FieldSound cue, int command)
    {
        if (value is not { } track || !Selected(track.Id, cue, command))
        {
            return value;
        }

        return command switch
        {
            0x0100 => null,
            0x4203 => track with { Pitch = cue.Parameter },
            _ => Fade(track.Id, cue) is { } fade ? track with { Volume = fade.Destination } : track
        };
    }

    public static (int Duration, int? Start, int Destination)? Fade(int id, FieldSound cue)
    {
        int command = cue.Command & 0xffbf;
        if (!Selected(id, cue, command))
        {
            return null;
        }
        return command switch
        {
            0x4201 => (0, null, cue.Parameter),
            0x8301 or 0x8601 => (cue.Parameter, null, cue.Value),
            0xc401 or 0xcb01 => (cue.Parameter, cue.Value, cue.Balance),
            _ => null
        };
    }

    private static bool Selected(int id, FieldSound cue, int command) => cue.Id == -1 || id == cue.Id || command is 0x8601 or 0xcb01;
}
