using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Assets;

namespace Memoria.FF8;

internal sealed record PreparedCrossover(CombinedSessionSave Envelope, GameState Ff8);

internal static partial class Program
{
    private static int RunFf7(LaunchOptions options)
    {
        string directory = options.Ff7GameDirectory ?? throw new ArgumentException("Select an FFVII installation in the launcher or supply --ff7-game-dir or MEMORIA_FF7_GAME_DIR alongside the primary FFVIII installation.");
        Ff7Installation installation = Ff7Installation.Discover(directory, options.Ff7ResourceLanguage);
        options = options with { Ff7GameDirectory = installation.RootDirectory, Ff7ResourceLanguage = installation.Language };
        if (RecompLauncherEnvironment.IsActive)
        {
            using IResourceSource donor = GameDataSourceFactory.Open(options.GameDirectory, null, options.ResourceLanguage);
            _ = GameDataResources.RequireNativeRuntimeProfile(new ResourceService(donor, options.ResourceLanguage));
        }
        Ff7PcExecutableData native = Ff7PcExecutableData.LoadForPlay(installation);
        if (options.ValidateOnly)
        {
            Console.WriteLine($"Memoria - Final Fantasy VII | {installation.Layout}/{installation.Language} | initial field={native.InitialField}");
            return 0;
        }
        string mediaTools = MediaToolsInstallation.ResolveDirectoryAsync(options.MediaToolsDirectory, Console.Error.WriteLine).GetAwaiter().GetResult();
        CombinedSessionSave? envelope = null;
        if (options.CrossoverStatePath is string statePath)
        {
            using FileStream stream = File.OpenRead(statePath);
            envelope = CrossoverSaveAdapter.NormalizeMappings(CombinedSessionCodec.Read(stream));
        }
        if (envelope?.Ff8Payload is { Length: > 0 })
        {
            if (options.Ff7StartNewGame)
            {
                using Ff7Session fresh = Ff7Session.NewGame(installation);
                envelope = CrossoverSaveAdapter.WithNewFf7Campaign(envelope, fresh.Capture());
            }
            return RunCombined(options, envelope, mediaTools);
        }
        using GameAssets? appearanceAssets = envelope?.Mappings.Length > 0 ? new GameAssets(options.GameDirectory) : null;
        IFf7ActorAppearance? appearance = Ff7AppearanceSelection.Create(envelope?.Mappings ?? [], installation, appearanceAssets);
        using Ff7Game game = new(installation, mediaTools, options.ControlExclusive ? options.SavePath : options.CrossoverSavePath, new Ff7ProjectionDepth(native.FieldNearPlane, native.FieldFarPlane), null, envelope, appearance, options);
        game.Run();
        return 0;
    }

    private static int RunCombined(LaunchOptions options, CombinedSessionSave envelope, string mediaTools, bool openFf8Title = false)
    {
        return RunCombined(options, PrepareCombined(options, envelope, openFf8Title), mediaTools);
    }

    internal static PreparedCrossover PrepareCombined(LaunchOptions options, CombinedSessionSave envelope, bool openFf8Title = false)
    {
        envelope.Validate();
        envelope = CrossoverSaveAdapter.NormalizeMappings(envelope);
        if (openFf8Title)
        {
            if (envelope.ActiveGame != SessionGame.Ff7 || envelope.Ff8Payload is { Length: > 0 })
            {
                throw new InvalidDataException("Opening the FFVIII title from FFVII requires a standalone FFVII continuation.");
            }
            Ff7Installation source = Ff7Installation.Discover(options.Ff7GameDirectory ?? throw new InvalidOperationException("Select a FINAL FANTASY VII installation before loading this world."), options.Ff7ResourceLanguage);
            using Ff7Session restored = Ff7Session.Restore(source, envelope.Ff7!);
            // The first FFVIII save or departure supplies the FFVIII payload for this in-memory continuation.
            return new PreparedCrossover(envelope with { ActiveGame = SessionGame.Ff8, Ff8Payload = null, Ff8PayloadFormat = null }, GameWorld.CreateColdProcess(options).State);
        }
        GameplaySaveComponentDocument document = CrossoverSaveAdapter.ReadFf8ForResume(envelope);
        BattleDifficulty difficulty = document.Progression?.Rules.Preferences.Difficulty ?? BattleDifficulty.Normal;
        using GameResourceHost selected = GameResourceHost.OpenForPlayerLoad(options, difficulty);
        GameState ff8 = GameplaySaveSessionLoader.Restore(document, options.GameDirectory, modelOverrides: selected);
        bool extendedRosterEnabled = envelope.ActiveGame == SessionGame.Ff7 ? document.Characters.ExtendedRosterEnabled : ff8.CharacterVitals?.ExtendedRosterEnabled ?? document.Characters.ExtendedRosterEnabled;
        envelope = CrossoverSaveAdapter.RemoveDisabledExtendedRosterBindings(envelope, extendedRosterEnabled);
        if (ff8.Scene != SceneKind.Movie || ff8.EventState is not null)
        {
            GameSession candidateSession = new(ff8);
            using MovieClock clock = new(candidateSession, options.GameDirectory, options.MediaToolsDirectory, selected.ResolveGameFile);
            using GameWorld candidate = new(candidateSession, options.GameDirectory, clock, selected.Resources, readSceneMods: () => selected.SceneMods, modelOverrides: selected, readGameplayPolicy: () => selected.GameplayPolicy, applyEncounterMods: selected.ApplyEncounterMods);
            candidate.EnsureField();
        }
        Ff7Installation installation = Ff7Installation.Discover(options.Ff7GameDirectory ?? throw new InvalidOperationException("Select a FINAL FANTASY VII installation before loading this world."), options.Ff7ResourceLanguage);
        if (envelope.Ff7 is not null && !CrossoverSaveAdapter.HasSettledFf7GameOver(envelope))
        {
            using Ff7Session restored = Ff7Session.Restore(installation, envelope.Ff7);
        }
        using GameAssets? assets = envelope.Mappings.Length > 0 ? new GameAssets(options.GameDirectory, resources: selected.Resources, modelOverrides: selected) : null;
        _ = Ff7AppearanceSelection.Create(envelope.Mappings, installation, assets);
        return new PreparedCrossover(envelope, ff8);
    }

    private static int RunCombined(LaunchOptions options, PreparedCrossover prepared, string mediaTools)
    {
        GameState ff8 = prepared.Ff8;
        CombinedSessionSave envelope = CrossoverSaveAdapter.ConsumeActiveFf8AtbOverride(prepared.Envelope);
        using RecreateGame game = new(options with { Ff7Debug = false, InitialState = ff8, MediaToolsDirectory = mediaTools }, new GameSession(ff8), playerSession: true, initialCrossover: envelope);
        game.RunWithErrorCapture();
        return 0;
    }
}
