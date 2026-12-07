using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF8.Mods;

namespace Memoria.FF8;

internal static class SaveTransferCommand
{
    public static int Run(string[] args, bool import)
    {
        Options options = Parse(args, import);
        if (!File.Exists(options.SourcePath))
        {
            throw new FileNotFoundException("Save source not found.", options.SourcePath);
        }
        if (!import)
        {
            OriginalSavePublication.ValidateDestination(options.OutputPath);
            OriginalSavePublication.Recover(Path.GetDirectoryName(options.OutputPath)!);
        }
        if (File.Exists(options.OutputPath) || Directory.Exists(options.OutputPath))
        {
            throw new IOException($"Save output already exists: {options.OutputPath}. Choose a new filename; the original will be preserved.");
        }
        if (import)
        {
            if (!Directory.Exists(options.GameDirectory))
            {
                throw new DirectoryNotFoundException("Import requires an installed game directory. Pass --game-dir or set MEMORIA_FF8_GAME_DIR or FF8_GAME_DIRECTORY.");
            }
            using GameResourceHost host = new(options.GameDirectory!, watch: false, modsDirectory: options.ModsDirectory, modelSourceDirectory: options.ModelSourceDirectory);
            if (host.Mods.View.Outcome is ModUpdateOutcome.Failed or ModUpdateOutcome.Blocked or ModUpdateOutcome.ReviewRequired)
            {
                throw new InvalidDataException("Save import requires a successfully prepared mod resource selection: " + string.Join(" ", host.Mods.Diagnostics.Select(diagnostic => diagnostic.Message)));
            }
            using GameAssets assets = new(options.GameDirectory!, resources: host.Resources, modelOverrides: host);
            GameSession session = new(NativePcSaveConverter.Import(File.ReadAllBytes(options.SourcePath), assets, options.SourceKernelSha256));
            using GameWorld world = new(session, options.GameDirectory!, resources: host.Resources, validateWorldPresentation: false, resolveGameFile: host.ResolveGameFile, sharedAssets: assets, readSceneMods: () => host.SceneMods, modelOverrides: host, readGameplayPolicy: () => host.GameplayPolicy);
            world.EnsureField();
            WriteNewOutput(options.OutputPath, temporary => world.WriteGameplaySave(temporary));
            Console.WriteLine($"Imported original PC save to {options.OutputPath} | {session.State.Scene} | {session.State.FieldId}:{session.State.FieldName}");
        }
        else
        {
            CrossoverSaveAdapter.EnsureOriginalExportAllowed(options.SourcePath);
            GameState state = PlayerStateLoader.Load(options.SourcePath, options.GameDirectory);
            PlayerSaveStore.ValidateOriginalBattleRoster(state);
            OriginalChocoboWorldExport chocobo = OriginalChocoboWorldExport.Prepare(state, options.OutputPath, options.GameDirectory);
            if (chocobo.Losses.Count != 0 && !options.AllowChocoboConversion)
            {
                throw new NotSupportedException(string.Join(" ", chocobo.Losses.Select(loss => loss.Text)) + " Pass --allow-chocobo-conversion to publish this copy.");
            }
            if (chocobo.Companion is not null && string.Equals(options.SourcePath, Path.Combine(Path.GetDirectoryName(options.OutputPath)!, OriginalChocoboWorldExport.CompanionFileName), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("The Classic companion destination overlaps the source save. Choose a different destination directory.");
            }
            state = chocobo.Project(state, options.OutputPath);
            byte[] original;
            if (options.GameDirectory is { } gameDirectory)
            {
                if (!Directory.Exists(gameDirectory))
                {
                    throw new DirectoryNotFoundException("Export requires the selected installed game directory.");
                }
                using GameAssets assets = new(gameDirectory);
                original = NativePcSaveConverter.Export(state, assets.ReadNewGameCharacterVitals(), options.AllowGuardianForceLoss, OriginalSaveExportPlace.Read(state, gameDirectory), options.AllowBattleLoadoutLoss);
            }
            else
            {
                original = NativePcSaveConverter.Export(state);
            }
            WriteNewOutput(options.OutputPath, temporary => File.WriteAllBytes(temporary, original), chocobo);
            Console.WriteLine($"Exported original PC save to {options.OutputPath}");
        }
        return 0;
    }

    internal static Options Parse(string[] args, bool import)
    {
        if (args.Length == 0 || string.IsNullOrWhiteSpace(args[0]) || args[0].StartsWith("--", StringComparison.Ordinal))
        {
            throw new ArgumentException("Save transfer requires a source file followed by --output <new-file>.");
        }
        string source = Path.GetFullPath(args[0]);
        string? output = null;
        string? gameDirectory = null;
        string? modsDirectory = null;
        string? modelSourceDirectory = null;
        string? sourceKernelSha256 = null;
        bool allowGuardianForceLoss = false;
        bool allowBattleLoadoutLoss = false;
        bool allowChocoboConversion = false;
        for (int index = 1; index < args.Length; index++)
        {
            string argument = args[index];
            if (argument == "--allow-loadout-loss" && !import)
            {
                if (allowBattleLoadoutLoss)
                {
                    throw new ArgumentException("Specify --allow-loadout-loss only once.");
                }
                allowBattleLoadoutLoss = true;
                continue;
            }
            if (argument == "--allow-gf-loss" && !import)
            {
                if (allowGuardianForceLoss)
                {
                    throw new ArgumentException("Specify --allow-gf-loss only once.");
                }
                allowGuardianForceLoss = true;
                continue;
            }
            if (argument == "--allow-chocobo-conversion" && !import)
            {
                if (allowChocoboConversion)
                {
                    throw new ArgumentException("Specify --allow-chocobo-conversion only once.");
                }
                allowChocoboConversion = true;
                continue;
            }
            if (argument is not ("--output" or "--game-dir") && (!import || argument is not ("--mods-dir" or "--model-source-dir" or "--source-kernel-sha256")))
            {
                throw new ArgumentException($"Unknown save transfer argument: {argument}");
            }
            if (++index >= args.Length || string.IsNullOrWhiteSpace(args[index]) || args[index].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Missing value for {argument}.");
            }
            if (argument == "--source-kernel-sha256")
            {
                if (sourceKernelSha256 is not null || args[index].Length != 64 || !args[index].All(Uri.IsHexDigit))
                {
                    throw new ArgumentException("Specify --source-kernel-sha256 once with a 64-digit SHA-256 digest.");
                }
                sourceKernelSha256 = args[index];
                continue;
            }
            string value = Path.GetFullPath(args[index]);
            if (argument == "--output")
            {
                if (output is not null)
                {
                    throw new ArgumentException("Specify --output only once.");
                }
                output = value;
            }
            else if (argument == "--game-dir")
            {
                if (gameDirectory is not null)
                {
                    throw new ArgumentException("Specify --game-dir only once.");
                }
                gameDirectory = value;
            }
            else if (argument == "--model-source-dir")
            {
                if (modelSourceDirectory is not null)
                {
                    throw new ArgumentException("Specify --model-source-dir only once.");
                }
                modelSourceDirectory = value;
            }
            else
            {
                if (modsDirectory is not null)
                {
                    throw new ArgumentException("Specify --mods-dir only once.");
                }
                modsDirectory = value;
            }
        }
        if (output is null)
        {
            throw new ArgumentException("Save transfer requires --output <new-file>.");
        }
        if (string.Equals(source, output, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Save source and output must be different files. The original will be preserved.");
        }
        if (import && gameDirectory is null && !string.IsNullOrWhiteSpace(LaunchOptions.ConfiguredGameDirectory))
        {
            gameDirectory = Path.GetFullPath(LaunchOptions.ConfiguredGameDirectory);
        }
        if (allowGuardianForceLoss && gameDirectory is null)
        {
            throw new ArgumentException("Export with --allow-gf-loss requires --game-dir to declare the original GF definitions.");
        }
        if (allowBattleLoadoutLoss && gameDirectory is null)
        {
            throw new ArgumentException("Export with --allow-loadout-loss requires --game-dir. This explicitly omits custom weapons and Limit assignments from the exported copy; the Memoria source is preserved.");
        }
        return new(source, output, gameDirectory, modsDirectory, modelSourceDirectory, allowGuardianForceLoss, allowBattleLoadoutLoss, allowChocoboConversion, sourceKernelSha256);
    }

    private static void WriteNewOutput(string output, Action<string> write, OriginalChocoboWorldExport? reviewedChocobo = null)
    {
        string directory = Path.GetDirectoryName(output)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, "." + Path.GetFileName(output) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            write(temporary);
            if (reviewedChocobo is not null)
            {
                OriginalSavePublication.Publish(temporary, output, overwrite: false, refreshPreview: true, reviewed: reviewedChocobo);
            }
            else
            {
                File.Move(temporary, output, overwrite: false);
            }
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    internal sealed record Options(string SourcePath, string OutputPath, string? GameDirectory, string? ModsDirectory, string? ModelSourceDirectory = null, bool AllowGuardianForceLoss = false, bool AllowBattleLoadoutLoss = false, bool AllowChocoboConversion = false, string? SourceKernelSha256 = null);
}
