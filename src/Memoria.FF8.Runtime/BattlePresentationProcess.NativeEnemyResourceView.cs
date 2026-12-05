namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private NativeBattleModelCpuResources? enemyResourceViewCpu;
    private NativeBattleFileStaging? enemyResourceViewStaging;
    private long enemyResourceViewStagingVersion;
    private readonly Dictionary<int, NativeBattleEnemyResourceSections> enemyResourceSections = [];
    private readonly Dictionary<NativeBattleGraphicsResource, Dictionary<int, NativeBattleGraphicsResource>> enemyResourceViews = new(ReferenceEqualityComparer.Instance);
    private Dictionary<NativeBattleGraphicsResource, Dictionary<int, NativeBattleGraphicsResource>>? sharedEnemyResourceViews;

    private NativeBattleGraphicsResource ResolveNativeEnemyResource(int row, NativeBattleGraphicsResource original)
    {
        NativeBattleModelCpuResources cpu = NativeModelCpuResources ?? throw new NotSupportedException("Native enemy resource view requires its retained CPU rows.");
        NativeBattleFileStaging staging = NativeFileStaging ?? throw new NotSupportedException("Native enemy resource view requires its physical shared heap.");
        if (!ReferenceEquals(cpu, enemyResourceViewCpu))
        {
            enemyResourceViews.Clear();
            sharedEnemyResourceViews?.Clear();
            enemyResourceViewCpu = cpu;
        }
        if (enemyResourceViews.TryGetValue(original, out Dictionary<int, NativeBattleGraphicsResource>? owned) && owned.TryGetValue(row, out NativeBattleGraphicsResource? resident))
        {
            return resident;
        }

        Dictionary<NativeBattleGraphicsResource, Dictionary<int, NativeBattleGraphicsResource>> views = enemyResourceViews;
        if (NativeBattleEnemyResourceView.UsesSharedStaging(cpu.Rows[row]))
        {
            if (staging.Transaction is not null)
            {
                // A shared section may change within this transaction, even if its record is unchanged.
                return ReadCurrent();
            }
            views = sharedEnemyResourceViews ??= new(ReferenceEqualityComparer.Instance);
            long stagingVersion = staging.IsSnapshot ? 0 : staging.StorageVersion;
            if (!ReferenceEquals(staging, enemyResourceViewStaging) || stagingVersion != enemyResourceViewStagingVersion)
            {
                views.Clear();
                enemyResourceViewStaging = staging;
                enemyResourceViewStagingVersion = stagingVersion;
            }
        }
        if (!views.TryGetValue(original, out Dictionary<int, NativeBattleGraphicsResource>? rows))
        {
            rows = [];
            views.Add(original, rows);
        }
        if (!rows.TryGetValue(row, out NativeBattleGraphicsResource? resource))
        {
            resource = ReadCurrent();
            rows.Add(row, resource);
        }
        return resource;

        NativeBattleGraphicsResource ReadCurrent()
        {
            if (!enemyResourceSections.TryGetValue(row, out NativeBattleEnemyResourceSections? sections))
            {
                sections = new();
                enemyResourceSections.Add(row, sections);
            }
            return NativeBattleEnemyResourceView.Resolve(cpu, staging, row, original, sections);
        }
    }
}
