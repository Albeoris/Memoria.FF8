using System.Globalization;
using System.Text;
using Memoria.FF9.Resources;

namespace Memoria.FF8.Mods;

public static partial class Ff9ModMount
{
    internal const string VoiceRoot = "Voices/";

    private sealed class VoiceCatalog : IFf9VoiceCatalog
    {
        private readonly Dictionary<string, Ff9VoiceKey> keys = new(StringComparer.OrdinalIgnoreCase);

        public Ff9VoiceKey Register(string address)
        {
            if (!keys.TryGetValue(address, out Ff9VoiceKey? key))
            {
                key = new Ff9VoiceKey();
                keys.Add(address, key);
            }
            return key;
        }

        public Ff9VoiceKey? Find(Ff9FieldVoiceRequest request)
        {
            string suffix = request.PageCount > 1 ? FormattableString.Invariant($"_P{request.Page}") : "";
            if (request.Option.HasValue)
            {
                suffix += FormattableString.Invariant($"_{request.Option.Value}");
            }
            string prefix = FormattableString.Invariant($"{request.Zone}/va_{request.Message}");
            if (request.Actor.HasValue && Resolve(request.Language, FormattableString.Invariant($"{prefix}_ID{request.Actor.Value}{suffix}")) is { } byActor)
            {
                return byActor;
            }
            string text = request.Text;
            int newline = text.IndexOf('\n');
            if (newline > 0 && newline + 1 < text.Length && (text[newline - 1] is ':' or '：' || text[newline + 1] is '“' or '「' or '─'))
            {
                string speaker = text[..newline].Replace(":", "").Replace("：", "").Trim();
                if (Resolve(request.Language, $"{prefix}_{speaker}{suffix}") is { } byName)
                {
                    return byName;
                }
            }
            return Resolve(request.Language, prefix + suffix);
        }

        public Ff9VoiceKey? Find(Ff9BattleVoiceRequest request)
        {
            string scene = request.Battle?.ToString(CultureInfo.InvariantCulture) ?? "general";
            return Resolve(request.Language, FormattableString.Invariant($"battle/{scene}/va_{request.Message}"));
        }

        public Ff9VoiceVariant Variant(string relative) => language => Resolve(language, relative);

        private Ff9VoiceKey? Resolve(string language, string relative) => keys.GetValueOrDefault($"{VoiceRoot}{language}/{relative}");
    }

    private static VoiceCatalog Catalog(Ff9Content target) => (VoiceCatalog)(target.VoiceCatalog ??= new VoiceCatalog());

    static partial void ApplyVoice(Ff9Content target, Dictionary<string, ModFile> files)
    {
        if (files.TryGetValue("BattleVoiceEffects.txt", out ModFile? rules))
        {
            target.BattleVoices.AddRange(Ff9BattleVoiceAdapter.Read(Encoding.UTF8.GetString(rules.ReadBytes()), Catalog(target).Variant));
        }
        if (files.TryGetValue("Memoria.ini", out ModFile? settings))
        {
            bool active = false;
            foreach (string line in Encoding.UTF8.GetString(settings.ReadBytes()).TrimStart('\uFEFF').Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (line.StartsWith('['))
                {
                    active = line.Equals("[VoiceActing]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                string[] pair = line.Split(';', 2)[0].Split('=', 2, StringSplitOptions.TrimEntries);
                if (!active || pair.Length != 2 || !int.TryParse(pair[1], out int value))
                {
                    continue;
                }
                Ff9VoiceSettings voice = target.Voice;
                target.Voice = pair[0].ToLowerInvariant() switch
                {
                    "enabled" => voice with { Enabled = value != 0 },
                    "stopvoicewhendialogdismissed" => voice with { StopVoiceWhenDialogDismissed = value != 0 },
                    "autodismissdialogaftercompletion" => voice with { AutoDismissDialogAfterCompletion = value != 0 },
                    "volume" => voice with { Volume = Math.Clamp(value, 0, 100) },
                    _ => voice
                };
            }
        }
    }
}
