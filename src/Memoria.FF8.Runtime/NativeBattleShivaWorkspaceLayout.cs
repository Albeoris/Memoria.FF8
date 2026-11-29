namespace Memoria.FF8.Runtime;

internal readonly record struct NativeBattleShivaWorkspaceLayout(int FirstDrawBank, int SecondDrawBank, int FirstParticles, int SecondParticles, int Shards, int ProjectedVertices, int FinalFragmentsA, int FinalFragmentsB)
{
    internal static readonly NativeBattleShivaWorkspaceLayout Classic = new(0x10000, 0x18000, 0x2C000, 0x2D000, 0x2E000, 0x33000, 0x20000, 0x24000);
    private static readonly NativeBattleShivaWorkspaceLayout Remastered = new(0x40000, 0x60000, 0xCC000, 0xCD000, 0xCE000, 0xD3000, 0xC0000, 0xC4000);

    internal static NativeBattleShivaWorkspaceLayout Resolve(NativeBattleEffectArena? arena) => arena?.LogicalLength == NativeBattleEffectArena.RemasteredLength ? Remastered : Classic;
}
