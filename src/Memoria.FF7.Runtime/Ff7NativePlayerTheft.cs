using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

internal enum Ff7PlayerTheftOutcome
{
    NothingToSteal,
    Failed,
    Stolen
}

internal readonly record struct Ff7PlayerTheftResult(Ff7PlayerTheftOutcome Outcome, ushort? Item = null);

internal static class Ff7NativePlayerTheft
{
    public static bool HasInventoryItem(IReadOnlyList<SceneItemSlot> items)
    {
        foreach (SceneItemSlot slot in items)
        {
            if ((slot.Rate & 0xC0) == 0x80)
            {
                return slot.ItemId is >= 0 and < 320;
            }
        }
        return false;
    }

    public static Ff7PlayerTheftResult Resolve(IReadOnlyList<SceneItemSlot> items, bool alreadyStolen, int sourceLevel, int targetLevel, bool sneakGlove, Func<byte> nextByte)
    {
        if (Select(items, 0, guaranteed: true, nextByte) == ushort.MaxValue || alreadyStolen)
        {
            return new(Ff7PlayerTheftOutcome.NothingToSteal);
        }

        int levelTerm = sourceLevel + 40 - targetLevel;
        if (sneakGlove)
        {
            levelTerm = Math.Max(100, levelTerm);
        }
        int factor = levelTerm * 512 / 100;
        ushort selected = Select(items, factor, guaranteed: false, nextByte);
        return selected == ushort.MaxValue ? new(Ff7PlayerTheftOutcome.Failed) : new(Ff7PlayerTheftOutcome.Stolen, selected);
    }

    private static ushort Select(IReadOnlyList<SceneItemSlot> items, int factor, bool guaranteed, Func<byte> nextByte)
    {
        foreach (SceneItemSlot slot in items)
        {
            if ((slot.Rate & 0xC0) != 0x80)
            {
                continue;
            }
            int threshold = guaranteed ? 256 : (slot.Rate & 0x3F) * factor / 256;
            if ((nextByte() & 0x3F) <= threshold)
            {
                return unchecked((ushort)slot.ItemId);
            }
        }
        return ushort.MaxValue;
    }
}
