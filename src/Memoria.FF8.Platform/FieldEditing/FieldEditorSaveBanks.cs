using System.Diagnostics;
using System.Text.Json;

namespace Memoria.FF8.Platform.FieldEditing;

internal enum FieldEditorSaveKind
{
    Manual,
    Quick,
    LocationAutosave,
    IntervalAutosave
}

internal sealed record FieldEditorSaveEntry(string Path, FieldEditorSaveKind Kind, int Number, int? FieldId, string FieldName, DateTime? SavedAt, TimeSpan? PlayTime);

internal sealed record FieldEditorSaveBank(int Number, string? OriginalDirectory, FieldEditorSaveEntry[] Entries);

internal static class FieldEditorSaveBanks
{
    internal static async Task<FieldEditorSaveBank[]> ReadAsync(string enginePath, string gameDirectory, GraphicsBackend? graphicsBackend, CancellationToken token)
    {
        string directory = Directory.CreateTempSubdirectory("memoria-field-editor-saves-").FullName;
        Process? process = null;
        using CancellationTokenSource startup = CancellationTokenSource.CreateLinkedTokenSource(token);
        startup.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            string response = Path.Combine(directory, "banks.json");
            string executable = Path.GetFullPath(enginePath);
            ProcessStartInfo launch = new(executable)
            {
                WorkingDirectory = Path.GetDirectoryName(executable)!,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            launch.Environment["MEMORIA_FF8_HOST_DIAGNOSTICS_DIRECTORY"] = Path.Combine(directory, "diagnostics");
            launch.ArgumentList.Add(FieldEditorWire.SaveCatalogSwitch);
            launch.ArgumentList.Add(response);
            launch.ArgumentList.Add("--game-dir");
            launch.ArgumentList.Add(Path.GetFullPath(gameDirectory));
            if (graphicsBackend is { } backend)
            {
                launch.ArgumentList.Add("--graphics-backend");
                launch.ArgumentList.Add(backend.ToString());
            }
            startup.Token.ThrowIfCancellationRequested();
            process = Process.Start(launch) ?? throw new IOException("Could not start the save-bank reader.");
            Task output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, startup.Token);
            Task<string> error = process.StandardError.ReadToEndAsync(startup.Token);
            await Task.WhenAll(process.WaitForExitAsync(startup.Token), output, error).ConfigureAwait(false);
            if (process.ExitCode != 0 || !File.Exists(response))
            {
                string detail = (await error.ConfigureAwait(false)).Trim();
                throw new IOException($"Could not read the FFVIII save banks ({process.ExitCode}). {detail}");
            }
            using FileStream source = File.OpenRead(response);
            return await JsonSerializer.DeserializeAsync<FieldEditorSaveBank[]>(source, FieldEditorWire.Json, startup.Token).ConfigureAwait(false)
                ?? throw new InvalidDataException("The game host did not return a save catalog.");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The FFVIII save banks did not finish loading.");
        }
        finally
        {
            if (process is not null)
            {
                using (process)
                {
                    await FieldEditorPlayHost.StopProcessAsync(process).ConfigureAwait(false);
                }
            }
            FieldEditorPlayHost.RemoveSession(directory);
        }
    }
}
