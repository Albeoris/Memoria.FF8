using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleDiablos325State([property: JsonRequired] uint Pause5180, [property: JsonRequired] uint Action5184, [property: JsonRequired] uint? Caster5188, [property: JsonRequired] uint PacketCursor51D0, [property: JsonRequired] int CenterZ51D4, [property: JsonRequired] int CenterX51D8, [property: JsonRequired] int FarZ51DC, [property: JsonRequired] int MidZ51E0, [property: JsonRequired] uint Control51E4, [property: JsonRequired] uint Flash51E8, [property: JsonRequired] uint PreviousFlash51EC, [property: JsonRequired] byte Mode51F0, [property: JsonRequired] uint ParticleCursor51F4, [property: JsonRequired] uint ModelBuffer5208)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleDiablos325Trail? Trail { get; init; }

    [JsonIgnore]
    internal ImmutableArray<NativeBattleDiablos325Recipient> Recipients { get; init; } = [];

    public static NativeBattleDiablos325State FromColdProcess() => new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    public void Validate()
    {
        if (Action5184 is not (0 or 0x1D99A78) || Caster5188 is uint address && address != 0 && !NativeBattleGraphicsModelAddress.TryDecodeOriginalCell(address, out _) || ModelBuffer5208 != 0 && ModelBuffer5208 != NativeBattleEffectNodeMemory.ArenaAddress || !Cursor(PacketCursor51D0) || !Cursor(ParticleCursor51F4))
        {
            throw new InvalidDataException("Native Diablos module pointers leave their original action, actor or effect arena owners.");
        }

        Trail?.Validate();

        static bool Cursor(uint address) => address == 0 || address >= NativeBattleEffectNodeMemory.ArenaAddress && (ulong)address - NativeBattleEffectNodeMemory.ArenaAddress <= NativeBattleEffectArena.Length;
    }
}

internal sealed record NativeBattleDiablos325Recipient(BattleModelOwner Owner, BattleContactOccurrence Occurrence, short? Maximum = null, short? Minimum = null);

public sealed record NativeBattleDiablos325Frame(NativeBattleEffectMemory Memory, NativeBattleOriginalEffectState Effect)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeCrtRandomState? Random { get; init; }

    internal uint WorkspaceAddress(uint offset)
    {
        NativeBattleDiablos325State state = NativeBattleDiablos325Entry.RequireState(Memory);
        return checked(state.ModelBuffer5208 + (Effect.Binding.Diablos325Resources?.RelocateWorkspaceOffset(offset) ?? offset));
    }
}

public sealed partial record NativeBattleEffectMemory
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleDiablos325State? Diablos325
    {
        get => effectState.Diablos325;
        init => effectState = effectState with { Diablos325 = value };
    }
}
