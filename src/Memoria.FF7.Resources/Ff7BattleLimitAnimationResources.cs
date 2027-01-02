using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed class Ff7BattleLimitAnimationResources
{
    private readonly IReadOnlyList<string?> members;

    internal Ff7BattleLimitAnimationResources(IReadOnlyList<string?> members)
    {
        this.members = members;
    }

    public string? Member(ushort attackId)
    {
        int index = attackId - 0x80;
        return (uint)index < members.Count ? members[index] : null;
    }

    public BattleLimitAnimation Load(LgpArchive archive, ushort attackId)
    {
        ArgumentNullException.ThrowIfNull(archive);
        string name = Member(attackId) ?? throw new NotSupportedException($"FFVII Limit {attackId:X2} has no original animation overlay.");
        IReadOnlyList<LgpEntry> entries = archive.Find(name);
        if (entries.Count != 1)
        {
            throw new InvalidDataException($"FFVII Limit animation '{name}' resolves to {entries.Count} original members.");
        }
        return BattleLimitAnimation.Read(archive.ReadEntry(entries[0]));
    }
}
