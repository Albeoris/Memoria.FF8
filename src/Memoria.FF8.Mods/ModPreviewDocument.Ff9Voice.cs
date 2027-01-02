using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF8.Mods;

public sealed partial class ModPreviewDocument
{
    private const string Ff9VoiceRoot = Ff9ModMount.SoundRoot + Ff9ModMount.VoiceRoot;

    private static bool IsFf9Voice(ModFile file)
    {
        return file.RelativePath.StartsWith(Ff9VoiceRoot, StringComparison.OrdinalIgnoreCase) && Path.GetExtension(file.RelativePath).ToLowerInvariant() is ".ogg" or ".bytes";
    }

    private static ModPreviewMediaSources ResolveFf9Voice(ModFile file)
    {
        return new(null, null, Ff9AudioInput(file), false);
    }

    private static ModPreviewMediaInput Ff9AudioInput(ModFile file)
    {
        bool vorbis = file.RelativePath.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase);
        string name = Path.ChangeExtension(Path.GetFileName(file.RelativePath), ".ogg");
        ModPreviewMediaInput after;
        if (file.ResolveFileSegment() != null)
        {
            Ff9AudioSource source = Ff9ModMount.Audio(file, vorbis);
            after = new(name, null) { Segment = new(source.Path, source.Offset, source.Format.EncodedLength) };
        }
        else
        {
            // Staged archive entries have no directly seekable file. Supply only the selected Vorbis stream.
            after = new(name, null, () =>
            {
                byte[] bytes = file.ReadBytes();
                if (vorbis)
                {
                    return bytes;
                }
                AkbAudio audio = IsFf9Voice(file) ? AkbAudio.ParseVoice(bytes) : AkbAudio.Parse(bytes);
                return bytes.AsSpan(AkbAudio.PayloadOffset, audio.EncodedLength).ToArray();
            });
        }
        return after;
    }
}
