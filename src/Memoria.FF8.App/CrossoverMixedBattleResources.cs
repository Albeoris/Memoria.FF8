using Memoria.FF8.Assets;
using Memoria.FF8.Resources;

namespace Memoria.FF8;

/// <summary>Original resource readers shared by mixed encounters under the same FFVIII profile.</summary>
internal sealed class CrossoverMixedBattleResources : IDisposable
{
    private readonly IResourceSource? originalReader;
    private int leases;
    private bool retired;

    private GameAssets Game { get; }
    private string Directory { get; }
    private IModelOverrideSource? ModelOverrides { get; }

    public CrossoverMixedBattleResources(string directory, Func<IResourceSource>? openOriginalReader, IModelOverrideSource? modelOverrides)
    {
        Directory = directory;
        ModelOverrides = modelOverrides;
        originalReader = openOriginalReader?.Invoke();
        try
        {
            Game = new(directory, resources: originalReader is null ? null : new ResourceService(originalReader), modelOverrides: modelOverrides);
        }
        catch
        {
            originalReader?.Dispose();
            throw;
        }
    }

    public Lease Acquire()
    {
        ObjectDisposedException.ThrowIf(retired, this);
        leases++;
        return new(this);
    }

    public void Dispose()
    {
        if (retired)
        {
            return;
        }
        retired = true;
        if (leases == 0)
        {
            ReleaseReaders();
        }
    }

    private void ReleaseLease()
    {
        leases--;
        if (retired && leases == 0)
        {
            ReleaseReaders();
        }
    }

    private void ReleaseReaders()
    {
        Game.Dispose();
        originalReader?.Dispose();
    }

    internal sealed class Lease(CrossoverMixedBattleResources resources) : IDisposable
    {
        private CrossoverMixedBattleResources? owner = resources;
        private BattleAssets? battle;

        public GameAssets Game => (owner ?? throw new ObjectDisposedException(nameof(Lease))).Game;
        public IModelOverrideSource? ModelOverrides => (owner ?? throw new ObjectDisposedException(nameof(Lease))).ModelOverrides;

        public BattleAssets Battle
        {
            get
            {
                CrossoverMixedBattleResources current = owner ?? throw new ObjectDisposedException(nameof(Lease));
                return battle ??= current.Game.Resources.GetSource<ClassicGameDataSource>() is { } classic ? new(current.Directory, new(classic), current.ModelOverrides) : new(current.Directory, modelOverrides: current.ModelOverrides);
            }
        }

        public void Dispose()
        {
            CrossoverMixedBattleResources? previous = owner;
            owner = null;
            try
            {
                battle?.Dispose();
            }
            finally
            {
                battle = null;
                previous?.ReleaseLease();
            }
        }
    }
}
