using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff9FieldAudio
{
    public void Dispatch(FieldSound sound)
    {
        // Script operands are signed. The sound protocol uses a 16-bit command
        // with bit 6 choosing one of the two resident effect slots.
        int command = sound.Command & 0xffbf;
        int slot = (sound.Command >> 6) & 1;
        int id = sound.Id;
        int first = sound.Parameter;
        int second = sound.Value;
        int third = sound.Balance;
        switch (command)
        {
            case 0x0000:
            case 0x0700:
                Play(Ff9SoundBank.Music, id, 127, held: command == 0x0700);
                return;
            case 0x0800:
                SuspendMusic(id);
                return;
            case 0x0900:
                if (savedMusic != null)
                {
                    Play(Ff9SoundBank.Music, savedMusic.Key.Id, 127);
                }
                return;
            case 0xd000:
            case 0xd080:
                Play(Ff9SoundBank.Effect, id, third, second, command == 0xd080 ? slot : -1);
                return;
            case 0xa000:
                Play(Ff9SoundBank.Stream, id, streamVolume, first);
                return;
            case 0x6201:
                streamVolume = first;
                break;
            case 0x620a:
                output.Movie.Gain = Math.Clamp(first / 127d, 0, 1) * movieGain;
                return;
        }

        for (int i = channels.Count - 1; i >= 0; i--)
        {
            Channel channel = channels[i];
            if (channel == savedMusic && command == 0x0109 || !Matches(channel, command, id, slot))
            {
                continue;
            }

            switch (command)
            {
                case 0x0100:
                case 0x0109:
                case 0x1189:
                case 0x2100:
                case 0x5180:
                    Remove(i);
                    break;
                case 0x5100:
                    if (first <= 0)
                    {
                        Remove(i);
                    }
                    else
                    {
                        channel.FadingOut = true;
                        Fade(channel, 0, first / 1000d);
                    }
                    break;
                case 0x1880:
                case 0x1980:
                    channel.Held = command == 0x1880;
                    UpdatePause(channel);
                    break;
                case 0x4201:
                case 0x5501:
                case 0x5581:
                case 0x6201:
                    Fade(channel, first, 0);
                    break;
                case 0x9201:
                case 0x9281:
                    Fade(channel, second, 0);
                    break;
                case 0x8301:
                case 0x8601:
                case 0x9601:
                case 0x9681:
                    Fade(channel, second, first / 60d);
                    break;
                case 0xd301:
                case 0xd381:
                    Fade(channel, third, second / 60d);
                    break;
                case 0xc401:
                case 0xcb01:
                    Fade(channel, third, first / 60d, second);
                    break;
                case 0x4203:
                case 0x5503:
                case 0x5583:
                case 0x9203:
                case 0x9283:
                    channel.Pitch = command >= 0x9200 ? second : first;
                    SetPitch(channel);
                    break;
                case 0x5505:
                case 0x5585:
                case 0x6205:
                case 0x9205:
                case 0x9285:
                    channel.Pan = command >= 0x9200 ? second : first;
                    SetPan(channel);
                    break;
            }
        }
    }

    private void SuspendMusic(int id)
    {
        Channel? current = channels.Find(item => item.Key.Bank == Ff9SoundBank.Music && item != savedMusic && (id == -1 || item.Key.Id == id));
        if (current == null)
        {
            return;
        }
        if (savedMusic != null)
        {
            Remove(channels.IndexOf(savedMusic));
        }
        savedMusic = current;
        current.Held = true;
        UpdatePause(current);
    }

    private static bool Matches(Channel channel, int command, int id, int slot)
    {
        bool selected = channel.Key.Id == id || id == -1;
        switch (channel.Key.Bank)
        {
            case Ff9SoundBank.Music:
                return (command & 0x3000) == 0 && (selected || command is 0x0109 or 0x8601 or 0xcb01);
            case Ff9SoundBank.Stream:
                return (command & 0x3000) == 0x2000;
            case Ff9SoundBank.Effect:
                bool resident = (command & 0x80) != 0;
                if ((command & 0x3000) != 0x1000 || resident != (channel.Slot >= 0))
                {
                    return false;
                }
                if (command is 0x1880 or 0x1980)
                {
                    return channel.Slot == slot;
                }
                return selected || command == 0x1189 || (command & 0xff00) is 0x5500 or 0x9600;
            default:
                return false;
        }
    }

    private void Fade(Channel channel, int destination, double duration, double? start = null)
    {
        channel.Volume = duration <= 0 ? new Ramp(destination) : new Ramp(start ?? channel.Volume.At(time), destination, time, time + duration);
        SetVolume(channel);
    }
}
