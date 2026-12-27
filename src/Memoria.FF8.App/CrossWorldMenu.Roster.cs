using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossWorldMenu
{
    private sealed record RosterNames(object? Revision, Task<string[]> Loading);
    private readonly Dictionary<(SessionGame Game, bool Story), RosterNames> rosterNames = [];

    private static object? RosterRevision(CombinedSessionSave source, SessionGame game)
    {
        return game switch
        {
            SessionGame.Ff7 => source.Ff7,
            SessionGame.Ff8 => source.Ff8Payload,
            SessionGame.Ff9 => source.Ff9Payload,
            _ => throw new ArgumentOutOfRangeException(nameof(game))
        };
    }

    private void ShowRoster()
    {
        if (CanInspect)
        {
            OpenDetails();
            return;
        }
        pendingRoster = LoadNames(SessionGame.Ff8);
    }

    private Task<string[]> LoadNames(SessionGame game)
    {
        object? revision = RosterRevision(draft, game);
        bool story = game == Host && game is SessionGame.Ff7 or SessionGame.Ff8;
        var key = (game, story);
        if (!rosterNames.TryGetValue(key, out RosterNames? names) || !ReferenceEquals(revision, names.Revision))
        {
            CombinedSessionSave current = draft;
            LaunchOptions resources = options;
            names = new(revision, Task.Run(() => ReadRosterNames(current, game, resources, story)));
            rosterNames[key] = names;
        }
        return names.Loading;
    }

    private string[] Names(SessionGame game)
    {
        Task<string[]> loading = LoadNames(game);
        if (loading.IsFaulted)
        {
            notice ??= loading.Exception!.GetBaseException().Message;
        }
        return loading.IsCompletedSuccessfully ? loading.Result : FallbackNames(game);
    }

    // Inventory edits do not rename a guest or change which story actor owns a slot.
    private void KeepRosterNames(SessionGame game, CombinedSessionSave previous)
    {
        foreach (var key in rosterNames.Keys.Where(key => key.Game == game).ToArray())
        {
            if (ReferenceEquals(rosterNames[key].Revision, RosterRevision(previous, game)))
            {
                rosterNames[key] = rosterNames[key] with { Revision = RosterRevision(draft, game) };
            }
        }
    }

    internal static string[] ReadRosterNames(CombinedSessionSave source, SessionGame game, LaunchOptions options, bool story = false)
    {
        string[] names = FallbackNames(game).ToArray();
        switch (game)
        {
            case SessionGame.Ff7:
            {
                using SeventhHeavenMount mount = new();
                Ff7Installation? installation = string.IsNullOrEmpty(options.Ff7GameDirectory) ? null : mount.Open(options);
                if (source.Ff7 is not { } seven)
                {
                    if (installation is not null)
                    {
                        for (int id = 0; id < names.Length; id++)
                        {
                            names[id] = Ff7GameTextExport.CharacterName(installation, id);
                        }
                    }
                    break;
                }
                for (int id = 0; id < names.Length; id++)
                {
                    int identity = story ? seven.Progress.Party.FirstOrDefault(actor => Ff7NativeCharacterIdentity.IsFlashbackAlias(actor) && Ff7NativeCharacterIdentity.RecordId(actor) == id, id) : id;
                    string native = Ff7CharacterDisplayName.Resolve(seven.Progress.Characters, identity, installation?.Language == "ja", installation);
                    names[id] = story && identity == id ? source.CharacterNameOverrides?.GetValueOrDefault(id) ?? native : native;
                }
                break;
            }
            case SessionGame.Ff8 when source.Ff8Payload is not null:
            {
                GameplaySaveComponentDocument document = CrossoverSaveAdapter.ReadFf8(source);
                for (int id = 0; id < names.Length; id++)
                {
                    int identity = story && document.Characters.DreamEnabled && id < document.Characters.Records.Length ? document.Characters.Records[id].CharacterId : id;
                    names[id] = CrossoverGuestFieldVitals.ReadGuestName(document, identity);
                }
                break;
            }
            case SessionGame.Ff9 when options.Ff9GameDirectory is { Length: > 0 } directory:
            {
                string language = options.Ff9Language ?? "US";
                if (source.Ff9Payload is { } payload)
                {
                    using MemoryStream stream = new(payload, writable: false);
                    language = Ff9Session.ReadSaveLanguage(stream);
                }
                using Ff9Resources resources = Mods.Ff9ModMount.Open(directory, language);
                return Ff9Session.ReadRosterNames(resources, source.Ff9Payload);
            }
        }
        return names;
    }
}
