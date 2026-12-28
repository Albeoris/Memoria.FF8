using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class CrossWorldMenu
{
    private sealed record Roster(string[] Names, PixelImage?[] Portraits, byte[]? InitialFf9 = null);
    private readonly Lazy<Roster> initialFf9;

    private byte[] StartFf9() => initialFf9.Value.InitialFf9!;
    private sealed record RosterNames(object? Revision, Task<Roster> Loading) : IDisposable
    {
        private readonly Dictionary<int, Texture2D> textures = [];

        internal Texture2D? Portrait(GraphicsDevice device, int id)
        {
            if (!Loading.IsCompletedSuccessfully || Loading.Result.Portraits[id] is not { } pixels)
            {
                return null;
            }
            if (!textures.TryGetValue(id, out Texture2D? texture))
            {
                texture = MonoGameUiCanvas.CreateTexture(device, pixels);
                textures.Add(id, texture);
            }
            return texture;
        }

        public void Dispose()
        {
            foreach (Texture2D texture in textures.Values)
            {
                texture.Dispose();
            }
            textures.Clear();
        }
    }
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
        pendingRoster = LoadRoster(SessionGame.Ff8).Loading;
    }

    private RosterNames LoadRoster(SessionGame game)
    {
        object? revision = RosterRevision(draft, game);
        bool story = game == Host && game is SessionGame.Ff7 or SessionGame.Ff8;
        var key = (game, story);
        if (!rosterNames.TryGetValue(key, out RosterNames? names) || !ReferenceEquals(revision, names.Revision))
        {
            // The mapping editor keeps the story role on the left and the visitor's chosen name on the right.
            CombinedSessionSave current = story ? draft with { CharacterNameOverrides = null } : draft;
            LaunchOptions resources = options;
            names?.Dispose();
            names = new(revision, Task.Run(() => game == SessionGame.Ff9 && revision == null ? initialFf9.Value : ReadRoster(current, game, resources, story, portraits: true)));
            rosterNames[key] = names;
        }
        return names;
    }

    private string[] Names(SessionGame game)
    {
        Task<Roster> loading = LoadRoster(game).Loading;
        if (loading.IsFaulted)
        {
            notice ??= loading.Exception!.GetBaseException().Message;
        }
        return loading.IsCompletedSuccessfully ? loading.Result.Names : FallbackNames(game);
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
        return ReadRoster(source, game, options, story, portraits: false).Names;
    }

    private static Roster ReadRoster(CombinedSessionSave source, SessionGame game, LaunchOptions options, bool story, bool portraits)
    {
        string[] names = FallbackNames(game).ToArray();
        PixelImage?[] faces = new PixelImage?[names.Length];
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
                            if (portraits)
                            {
                                faces[id] = CrossoverAppearance.DecodePortrait(installation.GetMenuPortrait(id));
                            }
                        }
                    }
                    break;
                }
                for (int id = 0; id < names.Length; id++)
                {
                    int identity = story ? seven.Progress.Party.FirstOrDefault(actor => Ff7NativeCharacterIdentity.IsFlashbackAlias(actor) && Ff7NativeCharacterIdentity.RecordId(actor) == id, id) : id;
                    string native = Ff7CharacterDisplayName.Resolve(seven.Progress.Characters, identity, installation?.Language == "ja", installation);
                    names[id] = story && identity == id ? source.CharacterNameOverrides?.GetValueOrDefault(id) ?? native : native;
                    if (portraits && installation != null)
                    {
                        faces[id] = CrossoverAppearance.DecodePortrait(installation.GetMenuPortrait(identity));
                    }
                }
                break;
            }
            case SessionGame.Ff8:
            {
                GameplaySaveComponentDocument? document = source.Ff8Payload != null ? CrossoverSaveAdapter.ReadFf8(source) : null;
                NativeMenuArtwork? artwork = portraits && Directory.Exists(options.GameDirectory) ? NativeMenuArtwork.Load(options.GameDirectory) : null;
                for (int id = 0; id < names.Length; id++)
                {
                    int identity = story && document?.Characters.DreamEnabled == true && id < document.Characters.Records.Length ? document.Characters.Records[id].CharacterId : id;
                    if (document != null)
                    {
                        names[id] = CrossoverGuestFieldVitals.ReadGuestName(document, identity);
                    }
                    faces[id] = artwork?.GetCharacterPortrait(identity);
                }
                break;
            }
            case SessionGame.Ff9 when options.Ff9GameDirectory is { Length: > 0 }:
            {
                string language = options.Ff9Language ?? "US";
                if (source.Ff9Payload is { } payload)
                {
                    using MemoryStream stream = new(payload, writable: false);
                    language = Ff9Session.ReadSaveLanguage(stream);
                }
                using Ff9Resources resources = CrossWorldSession.OpenFf9(options, language);
                // Preview and first visit share one immutable snapshot. The campaign receives it
                // only when the player starts this world or commits an edit to one of its visitors.
                byte[]? initial = portraits && source.Ff9Payload == null ? Ff9Session.NewGame(resources, retainEffectGraphics: false).Capture() : null;
                var roster = Ff9Session.ReadRoster(resources, source.Ff9Payload ?? initial);
                names = roster.Select(entry => entry.Name).ToArray();
                if (portraits)
                {
                    UnityUiAtlas atlas = resources.ReadUiAtlas("Face Atlas");
                    PixelImage pixels = UnityTextureCache.Decode(atlas.Texture);
                    for (int id = 0; id < names.Length; id++)
                    {
                        string name = resources.Catalog.Portraits[roster[id].SerialId];
                        faces[id] = CrossoverAppearance.DecodePortrait(pixels, atlas.Sprites[name]);
                    }
                }
                return new(names, faces, initial);
            }
        }
        return new(names, faces);
    }
}
