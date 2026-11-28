namespace Memoria.FF8.Runtime;

internal readonly record struct NativeBattleQuezacotlWorkspaceLayout(int RibbonTasks, int RibbonEnvelope, int ParticleTasks, int ParticleRows, int ParticleCache, int PathTasks, int PathRows, int PathCache, int FirstDrawBank, int SecondDrawBank)
{
    private static readonly NativeBattleQuezacotlWorkspaceLayout Classic = new(0x3BA5C, 0x3C25C, 0x3C27C, 0x3C9FC, 0x3F1FC, 0x3F200, 0x40200, 0x43A00, 0x15E50, 0x2E50);
    private static readonly NativeBattleQuezacotlWorkspaceLayout Remastered = new(0x43A5C, 0x4425C, 0x4427C, 0xFC9FC, 0xFF1FC, 0xFF200, 0x48200, 0x4BA00, 0xA0000, 0x80000);

    internal static NativeBattleQuezacotlWorkspaceLayout Resolve(NativeBattleEffectArena arena) =>
        arena.LogicalLength == NativeBattleEffectArena.RemasteredLength ? Remastered : Classic;
}
