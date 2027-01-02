using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private ModCatalogSnapshot? crossoverCardCatalog;
    private CrossoverCardArtwork? crossoverCardArtwork;
    private Ff7Installation? crossoverCardInstallation;
    private Ff7KernelTextResources? crossoverCardItemNames;

    private Ff7Installation? ReadCrossoverCardInstallation()
    {
        if (options.Ff7GameDirectory is not { Length: > 0 })
        {
            return null;
        }
        ModCatalogSnapshot catalog = ActiveResourceHost.Mods.Catalog;
        if (!ReferenceEquals(crossoverCardCatalog, catalog))
        {
            crossoverCardArtwork?.Dispose();
            crossoverCardArtwork = null;
            crossoverCardItemNames = null;
            crossoverCardInstallation = null;
            crossoverCardCatalog = catalog;
        }
        if (crossoverCardInstallation is null)
        {
            try
            {
                crossoverCardInstallation = ff7Mount.Open(options, catalog);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException)
            {
                return null;
            }
        }
        return crossoverCardInstallation;
    }

    private (CrossoverCardDefinition Definition, PixelImage? Front)? ReadCrossoverCardArtwork(int projectedId)
    {
        if (!CrossoverCardKey.TryFromMatchId(projectedId, out CrossoverCardKey key))
        {
            return null;
        }
        if (InFf7)
        {
            return ff7Scene?.ReadGuestCardArtwork(projectedId);
        }
        CrossoverCardDefinition? definition = session.CardInventory?.CrossoverCards?.GetValueOrDefault(key.EnemyId)?.Definition;
        if (definition is null)
        {
            return null;
        }
        PixelImage? front = null;
        if (ReadCrossoverCardInstallation() is { } installation)
        {
            try
            {
                crossoverCardArtwork ??= new(installation);
                front = crossoverCardArtwork.Read(key);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException)
            {
                // The card definition and its ranks remain available with a missing battle archive.
            }
        }
        return (definition, front);
    }

    private string? ReadCrossoverFf7ItemName(int id)
    {
        if (ReadCrossoverCardInstallation() is { } installation && crossoverCardItemNames is null)
        {
            try
            {
                crossoverCardItemNames = Ff7KernelTextResources.Load(installation);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException)
            {
                return null;
            }
        }
        return crossoverCardItemNames?.ItemNames.GetValueOrDefault(id);
    }

    private bool RefineCrossoverCard(CrossoverCardKey key, int batches)
    {
        GameState state = session.State;
        if (gameMenus?.IsOpen != true || state.Scene is not (SceneKind.Field or SceneKind.WorldMap) || state.TripleTriadPlay is not null || session.HasActiveBattle || session.InputConfiguration?.CommandSeals.HasFlag(NativeCommandSeal.GuardianForce) == true || !GameSession.CanUseCardMod(state.CharacterVitals) || state.CardInventory is not { } cards || state.Economy is not { } economy || !CrossoverCards.TryRefine(cards, economy, crossover?.Ff7?.Progress.Inventory, key, state.GameplayPreferences.CardModOnce, batches, out NativeCardInventory nextCards, out NativeEconomy nextEconomy, out Ff7InventorySlot[]? nextFf7, NativeItemOrderAliases.From(state)))
        {
            return false;
        }
        CombinedSessionSave? combined = crossover;
        if (nextFf7 is not null)
        {
            Ff7SessionSave ff7 = combined!.Ff7!;
            combined = combined with { Ff7 = ff7 with { Progress = ff7.Progress with { Inventory = nextFf7 } } };
            combined.Validate();
        }
        session.PublishCrossoverCardRefinement(nextCards, nextEconomy);
        crossover = combined;
        if (state.Scene == SceneKind.Field && events is not null)
        {
            session.SetEventState(events.Capture());
        }
        return true;
    }
}
