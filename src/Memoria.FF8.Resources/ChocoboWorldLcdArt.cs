namespace Memoria.FF8.Resources;

/// <summary>Memoria's standalone LCD art. Each mask row starts at the top and uses the low bit for the first column.</summary>
public static class ChocoboWorldLcdArt
{
    public const int ActorWidth = 10;

    public static ReadOnlySpan<ushort> Boko => [0x020, 0x070, 0x278, 0x1de, 0x1fc, 0x1f0, 0x3f8, 0x3fc, 0x1fc, 0x150, 0x198];
    public static ReadOnlySpan<ushort> Opponent => [0x010, 0x030, 0x0fa, 0x1fc, 0x2f2, 0x3fe, 0x39e, 0x3fe, 0x0fc, 0x186];
    public static ReadOnlySpan<ushort> Moomba => [0x104, 0x18C, 0x1FE, 0x0B5, 0x141, 0x0FE, 0x255, 0x1AE, 0x0D8, 0x144];
    public static ReadOnlySpan<ushort> Cactuar => [0x028, 0x01C, 0x014, 0x036, 0x035, 0x0D4, 0x03C, 0x01C, 0x094, 0x06A];

    // Keep the frame addresses shared with the package override contract.
    public static ReadOnlySpan<int> BokoFrameIds => [55, 61, 53, 57];
    public static ReadOnlySpan<int> EnemyFrameIds => [191, 179, 197, 198, 188];

    public static ReadOnlySpan<byte> WalkLift => [0, 1];
    public static ReadOnlySpan<byte> BattleMotion => [2, 3, 4];
    public static ReadOnlySpan<byte> SceneMotion => [0, 1, 2];
    public static ReadOnlySpan<uint> Trail => [0x22222222, 0, 0x08080808];
}
