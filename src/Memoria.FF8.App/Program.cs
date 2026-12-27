using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;
using System.Text;

namespace Memoria.FF8;

internal static partial class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (OperatingSystem.IsLinux())
        {
            foreach (string variable in new[] { "SDL_VIDEO_WAYLAND_WMCLASS", "SDL_VIDEO_X11_WMCLASS" })
            {
                if (Environment.GetEnvironmentVariable(variable) is null)
                {
                    Environment.SetEnvironmentVariable(variable, "org.memoria.ff8");
                }
            }
        }
        Console.OutputEncoding = new UTF8Encoding(false);
        using IDisposable? output = WorldProcessHandoff.RedirectOutput(args);
        int result = Run(args);
        WorldProcessHandoff.RecordExit(result);
        return result;
    }

    private static int Run(string[] args)
    {
#if MEMORIA_VULKAN
        if (OperatingSystem.IsMacOS())
        {
            Environment.SetEnvironmentVariable("SDL_VULKAN_LIBRARY", Path.Combine(AppContext.BaseDirectory, "libMoltenVK.dylib"));
        }
#endif
        Console.SetError(new ConsoleErrorWriter(Console.Error, !Console.IsErrorRedirected));
        bool interactiveStartup = false;
        try
        {
            if (args is [FieldEditorWire.SaveCatalogSwitch, ..])
            {
                return FieldEditorSaveCatalog.Run(args[1..]);
            }
            using IDisposable? storage = args is ["--probe-steam-achievements", ..] or ["--version"] ? null : MaintenanceStorageLease.OpenGame();
            if (EngineUpdateStartup.StartRecoveryIfNeeded(ApplicationInstallation.DataDirectory))
            {
                Console.Error.WriteLine("Recovering the interrupted engine update in the launcher. Start the game again when recovery finishes.");
                return 0;
            }
            if (args.Length == 2 && args[0] == "--world-handoff")
            {
                using WorldProcessHandoff transfer = WorldProcessHandoff.Connect(args[1]);
                LaunchOptions destination = transfer.Specification.Options;
                if (Directory.Exists(destination.GameDirectory))
                {
                    Directory.SetCurrentDirectory(destination.GameDirectory);
                }
                SystemFontCatalog.PrepareAsync().GetAwaiter().GetResult();
                Memoria.FF7.Runtime.CombinedSessionSave envelope;
                using (FileStream save = File.OpenRead(destination.CrossoverStatePath!))
                {
                    envelope = Memoria.FF7.Runtime.CombinedSessionCodec.Read(save);
                }
                if (envelope.ActiveGame == Memoria.FF7.Runtime.SessionGame.Ff9)
                {
                    return Ff9Command.PlayTransferred(destination, envelope);
                }
                if (!transfer.Specification.OpenFf8Title && envelope.ActiveGame == Memoria.FF7.Runtime.SessionGame.Ff7 && !envelope.HasWorld(Memoria.FF7.Runtime.SessionGame.Ff8))
                {
                    return RunFf7(destination with { Ff7Debug = true });
                }
                return RunCombined(destination, envelope, destination.MediaToolsDirectory ?? MediaToolsInstallation.ResolveDirectory(null), transfer.Specification.OpenFf8Title);
            }
            if (args.Length > 0 && args[0] == "--probe-steam-achievements")
            {
                return SteamAchievementProbe.Run(args[1..]);
            }
            if (args.Length > 0 && args[0] is "--import-save" or "--export-save")
            {
                return SaveTransferCommand.Run(args[1..], import: args[0] == "--import-save");
            }
            if (args is ["--export-autoplay-snapshot", ..])
            {
                if (args is not [_, var sourceManifest, var destination, var maximum] || !long.TryParse(maximum, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long maxBytes) || maxBytes <= 0)
                {
                    throw new ArgumentException("Usage: --export-autoplay-snapshot <manifest> <output> <max-bytes>");
                }
                AutoPlayCheckpointStore.ExportIndexedSnapshot(sourceManifest, destination, maxBytes);
                return 0;
            }
            if (args is ["--auto-play", "--ff9", ..])
            {
                return Ff9Command.Play(args[2..], headless: true);
            }
            SystemFontCatalog.PrepareAsync().GetAwaiter().GetResult();
            if (args is ["--ff9", ..])
            {
                return Ff9Command.Play(args[1..], headless: false);
            }
            if (args.Length > 0 && args[0] == "--auto-play")
            {
                return AutoPlayCommand.Run(args[1..]);
            }
            if (args.Length > 0 && args[0] == "--triple-triad")
            {
                return TripleTriadPractice.Run(args[1..]);
            }
            if (args.Length > 0 && args[0] == "--menu-preview")
            {
                return MenuPreview.Run(args[1..]);
            }
            if (args.Length > 0 && args[0] == "--battle-preview")
            {
                return BattlePreview.Run(args[1..]);
            }
            if (args.Length > 0 && args[0] == "--headless-play")
            {
                return HeadlessPlayer.Run(args[1..]);
            }
            if (args.Length > 0 && args[0] == "--headless-control")
            {
                return HeadlessControlHost.Run(args[1..]);
            }
            FieldEditorStartup? editor = FieldEditorStartup.Parse(ref args);
            LaunchOptions options = PlayerStateLoader.Parse(args, deferStateLoad: editor is not null);
            interactiveStartup = editor is null && !options.IsAchievementToolSession;
            if (editor is not null)
            {
                options = options with { FieldEditorSessionDirectory = editor.Directory, FieldEditorFreshEntry = editor.FreshEntry, FieldEditorTargetField = editor.FieldId, Ff7GameDirectory = null };
                if (options.ModLocations is { } installed)
                {
                    string temporaryMods = Path.Combine(editor.Directory, "mods");
                    options = options with { ModLocations = installed with { Primary = temporaryMods, Preferences = temporaryMods, LegacyDefault = temporaryMods } };
                }
            }
            GraphicsHostReadiness.RequireBackend(options.RequestedGraphicsBackend);
            if (editor is null && options.Ff7Debug)
            {
                return RunFf7(options);
            }
            if (RecompLauncherEnvironment.IsActive && editor is null)
            {
                GameInstallationCheck.RequireFf8(options, "Final Fantasy VIII could not start.");
            }
            if (!Directory.Exists(options.GameDirectory))
            {
                throw new DirectoryNotFoundException($"Installed game directory not found: {options.GameDirectory}. Pass --game-dir or set MEMORIA_FF8_GAME_DIR or FF8_GAME_DIRECTORY.");
            }
            Directory.SetCurrentDirectory(options.GameDirectory);
            if (editor is not null)
            {
                using FieldEditorBridge bridge = new(editor);
                bridge.ReportLoadStage(FieldEditorLoadStage.PreparingSession);
                options = options with { MediaToolsDirectory = MediaToolsInstallation.ResolveDirectory(options.MediaToolsDirectory) };
                GameSession preview;
                try
                {
                    preview = FieldEditorStartup.CreateSession(options, editor.TestState, out var startupScene, isAuthoringPreview: editor.IsAuthoringPreview);
                    bridge.StartupScene = startupScene;
                }
                catch (FieldEditorSaveException exception)
                {
                    Console.WriteLine(FieldEditorWire.EncodeSaveFailure(editor.PipeName, exception));
                    throw;
                }
                using var viewport = new RecreateGame(options, preview, fieldEditor: bridge);
                viewport.RunWithErrorCapture();
                return 0;
            }
            if (options.CrossoverStatePath is string crossoverPath)
            {
                options = options with { StatePath = crossoverPath, InitialState = PlayerStateLoader.LoadConfigured(crossoverPath, options) };
            }
            GameSession session = options.StatePath is null && options.InitialState.Scene == SceneKind.Title ? GameWorld.CreateColdProcess(options) : new GameSession(options.InitialState);
            if (options.ValidateOnly)
            {
                Console.WriteLine($"Memoria - Final Fantasy VIII | {session.State.Scene} | {session.State.FieldId}:{session.State.FieldName} | cwd={Environment.CurrentDirectory}");
                return 0;
            }
            options = options with { MediaToolsDirectory = ResolveStartupMediaTools(options) };
            using IDisposable? backgroundWindow = DiagnosticBackgroundWindow.FromEnvironment(options);
            using var game = new RecreateGame(options, session, playerSession: true);
            game.RunWithErrorCapture();
            return 0;
        }
        catch (GameSetupException exception)
        {
            return ReportSetupProblem(exception.Message, interactiveStartup, PortableMessageBox.ShowSetupProblem, Environment.GetEnvironmentVariable("MEMORIA_FF8_HOST_FAILURE_FILE"), Console.Error);
        }
        catch (Exception exception)
        {
            if (!exception.Data.Contains("Memoria.ErrorIncidentCaptured") && (Environment.GetEnvironmentVariable("MEMORIA_FF8_HOST_FAILURE_FILE") is null || !GraphicsHostReadiness.IsInitializationFailure(exception)))
            {
                try
                {
                    Memoria.FF8.Platform.ErrorIncident.Capture(exception, "game startup", environment: new { Renderer = GraphicsHostReadiness.Backend }, saveUnavailableReason: "The game did not reach a supported save boundary.").Persist();
                }
                catch (Exception captureFailure)
                {
                    Console.Error.WriteLine("Local error capture failed: " + captureFailure.Message);
                }
            }
            string? failurePath = Environment.GetEnvironmentVariable("MEMORIA_FF8_HOST_FAILURE_FILE");
            if (failurePath is not null)
            {
                string temporary = failurePath + ".tmp";
                File.WriteAllText(temporary, System.Text.Json.JsonSerializer.Serialize(new { schemaVersion = 1, processId = Environment.ProcessId, backend = GraphicsHostReadiness.Backend, graphicsInitialization = GraphicsHostReadiness.IsInitializationFailure(exception), message = exception.Message }));
                File.Move(temporary, failurePath, true);
            }
            DiagnosticHostFailure.Write(exception, Environment.GetEnvironmentVariable("MEMORIA_FF8_OUTPUT_DIRECTORY"), Console.Error);
            return 1;
        }
    }

    private static string ResolveStartupMediaTools(LaunchOptions options)
    {
        string directory = MediaToolsInstallation.ResolveDirectoryAsync(options.MediaToolsDirectory, Console.Error.WriteLine).GetAwaiter().GetResult();
        if (options.Ff7Debug && options.IsAchievementToolSession)
        {
            return directory;
        }
        string destination = MediaToolsInstallation.ResolveDirectory(options.MediaToolsDirectory);
        return MediaToolsInstallation.PrepareForStartup(directory, message => PortableMessageBox.Confirm(message, "Memoria — optional FFmpeg installation"), Console.Error.WriteLine, destination);
    }

    internal static int ReportSetupProblem(string message, bool interactive, Func<string, bool> show, string? failurePath, TextWriter error)
    {
        error.WriteLine(message);
        try
        {
            if (!interactive || !show(message))
            {
                return 1;
            }
            if (failurePath is not null)
            {
                var receipt = new { schemaVersion = 1, processId = Environment.ProcessId, backend = GraphicsHostReadiness.Backend, graphicsInitialization = false, setupHandled = true, message };
                File.WriteAllText(failurePath, System.Text.Json.JsonSerializer.Serialize(receipt));
            }
            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or DllNotFoundException or EntryPointNotFoundException)
        {
            error.WriteLine(exception.Message);
            return 1;
        }
    }
}
