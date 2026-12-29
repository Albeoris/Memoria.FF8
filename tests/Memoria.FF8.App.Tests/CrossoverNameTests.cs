using Albeoris.Games.FF8.Jsm;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverNameTests
{
    [Fact]
    public void EveryDirectedRolePairPreservesOnlyItsOwnNameOnReload()
    {
        SessionGame[] worlds = [SessionGame.Ff7, SessionGame.Ff8, SessionGame.Ff9];
        CombinedSessionSave original = new() { ActiveGame = SessionGame.Ff9, Ff9Payload = [1] };
        foreach (SessionGame host in worlds)
        {
            foreach (SessionGame source in worlds.Where(game => game != host))
            {
                for (int role = 0; role < WorldRoster.Count(host); role++)
                {
                    for (int guest = 0; guest < WorldRoster.Count(source); guest++)
                    {
                        CharacterAppearanceMapping[] mappings = CharacterMappingAssociations.Assign([], host, role, source, guest);
                        CombinedSessionSave assigned = original with { Mappings = mappings };
                        CombinedSessionSave saved = Reload(CrossoverSaveAdapter.WithPresentationName(assigned, host, role, "Guest"));
                        Assert.Equal(mappings, saved.Mappings);
                        Assert.Equal("Guest", saved.CharacterNameOverride(host, role));
                        Assert.Null(saved.CharacterNameOverride(source, role));
                        int next = (guest + 1) % WorldRoster.Count(source);
                        CharacterAppearanceMapping[] replacement = CharacterMappingAssociations.Assign(saved.Mappings, host, role, source, next);
                        Assert.Null(CrossoverSaveAdapter.WithMappings(saved, replacement).CharacterNameOverride(host, role));
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 4)]
    public void Ff8NativePromptNamesTheMappedVisitorWithoutRenamingTheResident(int subject, int role)
    {
        LaunchOptions options = CrossoverWorldSwitchMenuTests.InstalledOptions();
        Assert.SkipUnless(Directory.Exists(options.GameDirectory) && Directory.Exists(options.Ff9GameDirectory), "Select installed FFVIII and FFIX resources.");
        using GameAssets assets = new(options.GameDirectory);
        using Ff9Resources resources = new(options.Ff9GameDirectory!);
        Ff9Session source = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        string guest = source.CharacterName(source.Progress.Party.Members[1]);
        CombinedSessionSave saved = new()
        {
            ActiveGame = SessionGame.Ff8,
            Ff8Payload = [1],
            Ff8PayloadFormat = "opaque-fixture",
            Ff9Payload = source.Capture(),
            Mappings = CharacterMappingAssociations.Assign([], SessionGame.Ff8, role, SessionGame.Ff9, 1)
        };
        using CrossoverAppearance? appearance = CrossoverAppearance.Create(saved, options);
        GameSession session = new(new GameState
        {
            Scene = SceneKind.Field,
            FieldId = 106,
            InputConfiguration = assets.ReadNewGameInputConfiguration(),
            CharacterVitals = assets.ReadNewGameCharacterVitals(),
            FieldButtonInput = NativeFieldButtonInput.FromColdProcess()
        });
        using GameWorld world = new(session, options.GameDirectory, sharedAssets: assets);
        world.ConfigureCrossover(() => saved, updated => saved = updated, () => throw new InvalidOperationException(), options.Ff9GameDirectory);
        world.SetCrossoverAppearance(appearance);
        byte[] script = GameplaySaveFieldScriptsTests.Encode([1], [[(Jsm.Opcode.LBL, 0), (Jsm.Opcode.RET, 8)], [(Jsm.Opcode.LBL, 1), (Jsm.Opcode.PSHN_L, subject), (Jsm.Opcode.MENUNAME, 0), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8)]]);
        EventEngine events = world.Events;
        events.LoadField(session.State.FieldId, script, []);
        events.Step();
        events.Step();
        Assert.Equal(guest, events.PendingNameDefault);
        Assert.Equal(guest, events.PendingNameReset);
        string original = events.Scene.Names[subject];
        string message = role == 0 ? "{Char Squall}" : "{Char Rinoa}";
        Assert.Equal(guest, world.FieldDialogueNames(message)[subject]);
        Assert.True(events.Apply(new PlayerAction(PlayerActionKind.EnterName, Text: "Wizard")).Accepted);
        Assert.Equal(original, events.Scene.Names[subject]);
        saved = Reload(saved);
        Assert.Equal("Wizard", world.FieldDialogueNames(message)[subject]);
        Assert.Equal("Wizard", saved.CharacterNameOverride(SessionGame.Ff8, role));
        Assert.Equal(guest, appearance!.GuestName(role));
        Assert.Null(CrossoverSaveAdapter.WithMappings(saved, []).Ff8CharacterNameOverrides);
    }

    [Fact]
    public void Ff7PresentationNameSurvivesOnlyTheSameVisitorFromNine()
    {
        CombinedSessionSave original = new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff9Payload = [1],
            Mappings = CharacterMappingAssociations.Assign([], SessionGame.Ff7, 1, SessionGame.Ff9, 3)
        };
        CombinedSessionSave renamed = Ff7CharacterPresentationIdentity.AcceptPresentationName(original, 1, "Knight", edited: true);
        CombinedSessionSave loaded = Reload(renamed);
        Assert.Equal("Knight", loaded.CharacterNameOverrides?[1]);
        Ff7CharacterPresentationIdentity names = new(loaded.Mappings, loaded.CharacterNameOverrides, ff9Names: new Dictionary<int, string> { [1] = "Steiner" });
        Assert.Equal(new("Knight", "Steiner", SessionGame.Ff9, 3, true), names.Resolve(1, "Barret"));
        Assert.Null(CrossoverSaveAdapter.WithMappings(loaded, CharacterMappingAssociations.Assign(loaded.Mappings, 1, 3)).CharacterNameOverrides);
        Assert.Null(CrossoverSaveAdapter.WithMappings(loaded, []).CharacterNameOverrides);
    }

    [Fact]
    public void SteinerPromptAndBothMessageTagsUseTheVisitorAcrossReload()
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(ix), "Select installed FFVII and FFIX resources.");
        LaunchOptions options = CrossoverWorldSwitchMenuTests.InstalledOptions();
        using Ff7Session source = Ff7Session.NewGame(Ff7Installation.Discover(vii!));
        using Ff9Resources resources = new(ix!);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        session.Progress.Party.Slots = [3, -1, -1, -1];
        CombinedSessionSave envelope = new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff7 = source.Capture(),
            Ff9Payload = session.Capture(),
            Mappings = CharacterMappingAssociations.Assign([], SessionGame.Ff9, 3, SessionGame.Ff7, 1)
        };
        using CrossoverAppearance? appearance = CrossoverAppearance.Create(envelope, options);
        CrossoverFf9Host visitors = CrossoverFf9Host.Attach(session, envelope, options, appearance);
        string guest = Assert.IsType<string>(visitors.Name(3));
        string native = session.Progress.CharacterName(resources, session.Progress.Party.Members[3]);
        Assert.NotEqual(native, guest);
        int introduction = Array.FindIndex(resources.Party.NamingEntries, entry => entry.Character == 3);
        int rename = introduction + resources.Party.NamingEntries.Length;
        session.OpenNamePrompt(introduction);
        Assert.Equal(guest, session.State.NameDraft);
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Assert.Same(envelope, visitors.Current);
        Check(guest);
        session.OpenNamePrompt(rename);
        MenuController menu = new();
        Ff9Scene.OpenNamingMenu(menu, session, resources);
        Assert.Equal(guest, menu.NameDraft);
        const string custom = "Captain Red";
        menu.SetNameDraft(custom);
        menu.Execute(new MenuAction("name-save"));
        Assert.False(menu.IsOpen);
        Check(custom);
        session.OpenNamePrompt(rename);
        Assert.Equal(custom, session.State.NameDraft);
        CombinedSessionSave loaded = Reload(visitors.Current with { Ff9Payload = session.Capture() });
        session = Ff9Session.Restore(resources, loaded.Ff9Payload!, retainEffectGraphics: false);
        visitors = CrossoverFf9Host.Attach(session, loaded, options, appearance);
        Check(custom);
        Ff9Scene.OpenNamingMenu(menu, session, resources);
        Assert.Equal(custom, menu.NameDraft);
        menu.Execute(new MenuAction("name-default"));
        Assert.Equal(guest, menu.NameDraft);
        menu.Execute(new MenuAction("name-save"));
        Assert.Null(visitors.Current.Ff9CharacterNameOverrides);
        Check(guest);
        session.OpenNamePrompt(rename);
        session.AcceptName(native);
        Check(native);
        Assert.Equal(native, visitors.Enter(session.Progress.Party.Members[3])?.Name);
        Assert.Null(CrossoverSaveAdapter.WithMappings(loaded, CharacterMappingAssociations.Assign(loaded.Mappings, SessionGame.Ff9, 3, SessionGame.Ff8, 1)).Ff9CharacterNameOverrides);
        CrossoverFf9Host.Attach(session, CrossoverSaveAdapter.WithMappings(loaded, []), options, null);
        Check(native);

        void Check(string name)
        {
            PartyMember member = session.Progress.Party.Members[3];
            Assert.Equal(native, session.Progress.CharacterName(resources, member));
            Assert.Equal(name, session.CharacterName(session.Progress.Party.FieldMember(3)));
            Assert.Equal($"Captain {name}! {name}", session.Progress.MessageText(resources, session.Field, "Captain [STNR]! [PTY1]", new Dictionary<int, int>()));
        }
    }

    private static CombinedSessionSave Reload(CombinedSessionSave save)
    {
        using MemoryStream stream = new();
        CombinedSessionCodec.Write(stream, save);
        stream.Position = 0;
        return Assert.IsType<CombinedSessionSave>(CrossoverSaveAdapter.ReadEnvelope(stream));
    }
}
