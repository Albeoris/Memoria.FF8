using Memoria.FF8.Mods;

namespace Memoria.FF8.GameUi;

/// <summary>Downloads off the game thread. The owning title publishes the selection on its next update.</summary>
internal class LanguageAcquisition : IDisposable
{
    internal GameLanguageOffer Offer { get; }
    internal ModRuntime Mods { get; }
    internal CancellationTokenSource Cancellation { get; } = new();
    internal Task<string?> Package { get; }

    internal LanguageAcquisition(GameLanguageOffer offer, bool update, IProgress<LanguageAcquisitionProgress> progress, string directory, ModRuntime mods, IModLibraryService library)
    {
        Offer = offer;
        Mods = mods;
        try
        {
            Package = offer.RequiresAcquisition || update
                ? offer.AcquireAsync(directory, mods, library, update, Cancellation.Token, progress)
                : Task.FromResult(offer.InstalledPackage?.Id);
        }
        catch
        {
            Cancellation.Dispose();
            throw;
        }
    }

    internal static bool IsFailure(Exception exception)
    {
        return exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or HttpRequestException or System.Text.Json.JsonException;
    }

    public void Dispose()
    {
        Cancellation.Dispose();
        if (!Package.IsCompletedSuccessfully)
        {
            _ = Package.ContinueWith(task => _ = task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }
}
