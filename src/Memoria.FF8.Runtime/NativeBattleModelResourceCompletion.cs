using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleModelCpuResourceRow(ImmutableDictionary<int, NativeBattleModelCpuReference?> Fields)
{
    public int? PrivateLength4 { get; init; }
    public int? SharedLength8 { get; init; }
    [SnapshotOwnership(SnapshotLifetime.BattleResource, SnapshotAuthority.Derived, SnapshotReconstruction.NativeModelLoadOperations)]
    public ImmutableDictionary<int, int> Lengths { get; init; } = ImmutableDictionary<int, int>.Empty;
    public byte? LinkedPhysicalIndex36 { get; init; }
    public static NativeBattleModelCpuResourceRow Unknown() => new(ImmutableDictionary<int, NativeBattleModelCpuReference?>.Empty);
    public NativeBattleModelCpuReference Require(int field) => Fields.TryGetValue(field, out NativeBattleModelCpuReference? value) && value is not null ? value : throw new NotSupportedException($"Native resource row DWORD{field} has no observed CPU-bank reference.");
    public NativeBattleModelCpuResourceRow Set(int field, NativeBattleModelCpuReference? value) => this with { Fields = Fields.SetItem(field, value) };
}
public sealed record NativeBattleModelAnimationCopy(int? DestinationOffset, ImmutableArray<byte> Bytes, int HeaderPointerField)
{
    private readonly NativeBattleModelResourceSegment content = new(0, Bytes, 0, Bytes.Length);

    public ImmutableArray<byte> Bytes
    {
        get => content.SourceOffset == 0 && content.Length == content.Source.Length ? content.Source : ImmutableCollectionsMarshal.AsImmutableArray(content.Data.ToArray());
        init => content = new(0, value, 0, value.Length);
    }

    internal int Length => content.Length;
    internal ReadOnlyMemory<byte> Data => content.Data;

    internal void Validate()
    {
        if (content.Source.IsDefault || content.SourceOffset < 0 || content.Length < 0 || content.SourceOffset > content.Source.Length - content.Length || HeaderPointerField is not (8 or 24))
        {
            throw new InvalidDataException("Native auxiliary animation section exceeds its immutable resource owner.");
        }
    }

    internal byte[] Read(int offset, int length)
    {
        Validate();
        if (offset < 0 || length < 0 || offset > content.Length - length)
        {
            throw new InvalidDataException("Native auxiliary animation read exceeds its retained resource section.");
        }
        return content.Data.Span.Slice(offset, length).ToArray();
    }

    internal NativeBattleModelAnimationCopy(int? destinationOffset, ImmutableArray<byte> source, int sourceOffset, int length, int headerPointerField) : this(destinationOffset, [], headerPointerField)
    {
        content = new(0, source, sourceOffset, length);
    }
}
public sealed record NativeBattleModelCpuResources(NativeBattleModelCpuBanks Cpu, ImmutableArray<NativeBattleModelCpuResourceRow> Rows)
{
    public const uint EnemyAddress = 0x1939018;
    // The authenticated Classic image maps this entire range in the PE's zero-filled virtual tail.
    private static readonly NativeBattleModelCpuBank ColdClassicEnemyGuestMemory = NativeBattleModelCpuBank.Unknown(int.MaxValue)
        .WriteGuest(0, new byte[checked((int)(NativeBattlePartyCpuLayout.Classic.BaseAddress - EnemyAddress))]);
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableDictionary<int, NativeBattleModelCpuBank>? EnemyResources { get; init; }
    // The guest publication retains vacated bytes the bounded model owners cannot address.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleModelCpuBank? EnemyGuestMemory { get; init; }
    public int NextEnemyResourceId { get; init; }

    public NativeBattleModelCpuBank GetResourceBank(NativeBattleModelCpuReference reference)
    {
        if (NativeBattlePresentationCpuBanks.IsExtension(reference.Bank))
        {
            if (!reference.IsPresentationResource || reference.EffectiveLayout != Cpu.EffectiveLayout)
            {
                throw new InvalidDataException("Hosted model section requires its authenticated resource-only CPU bank.");
            }
            return Cpu.GetBank(reference.Bank);
        }
        return reference.EnemyResourceId is int id
            ? EnemyResources is { } resources && resources.TryGetValue(id, out NativeBattleModelCpuBank? bank) ? bank : throw new InvalidDataException("Enemy section requires its retained resource owner.")
            : reference.Bank < 3 ? Cpu.GetBank(reference.Bank) : throw new InvalidDataException("Shared guest sections have no immutable resource publication.");
    }

    public int? EnemyCursor { get; init; }
    public byte? EnemyLinkedSlots { get; init; }
    public int? LastModel142Row { get; init; }
    public NativeBattleModelCpuBank Palettes { get; init; } = NativeBattleModelCpuBank.Unknown();
    [System.Text.Json.Serialization.JsonIgnore]
    public ImmutableDictionary<BattlePartyModelOwner, NativeBattleModelCpuBank>? PresentationPalettes { get; init; }
    public NativeBattleModelCpuBank AnimationFrames { get; init; } = NativeBattleModelCpuBank.Unknown();
    public ImmutableDictionary<int, int?> AnimationPointers { get; init; } = ImmutableDictionary<int, int?>.Empty;
    public ImmutableDictionary<int, NativeBattleModelAnimationCopy> AnimationSources { get; init; } = ImmutableDictionary<int, NativeBattleModelAnimationCopy>.Empty;
    [System.Text.Json.Serialization.JsonIgnore]
    public ImmutableDictionary<(BattlePartyModelOwner Owner, int Field), NativeBattleModelAnimationCopy> OwnedAnimationSources { get; init; } = ImmutableDictionary<(BattlePartyModelOwner, int), NativeBattleModelAnimationCopy>.Empty;
    public ushort? ScratchMaximum { get; init; }

    internal NativeBattleModelCpuResources BindPartyOwner(BattlePartyModelOwner owner, NativeBattleModelSlot? slot)
    {
        NativeBattleModelCpuBanks cpu = Cpu.BindPartyOwner(owner, slot);
        if (ReferenceEquals(cpu, Cpu))
        {
            return this;
        }
        return this with
        {
            Cpu = cpu,
            PresentationPalettes = PresentationPalettes?.RemoveRange(PresentationPalettes.Keys.Where(candidate => !cpu.PartyBankOwners.ContainsKey(candidate))),
            OwnedAnimationSources = OwnedAnimationSources.RemoveRange(OwnedAnimationSources.Keys.Where(key => !cpu.PartyBankOwners.ContainsKey(key.Owner)))
        };
    }

    internal NativeBattleModelCpuResources BindAnimation(BattlePartyModelOwner owner, NativeBattleModelSlot? slot, NativeBattleModelAnimationCopy animation)
    {
        animation.Validate();
        _ = Cpu.PartyBankIndex(owner);
        if (slot is { Side: not BattleSide.Allies })
        {
            throw new InvalidDataException("Party animation uses an original party header.");
        }
        return this with
        {
            OwnedAnimationSources = OwnedAnimationSources.SetItem((owner, animation.HeaderPointerField), animation),
            AnimationSources = slot is { } original ? AnimationSources.SetItem(original.Offset * 32 + animation.HeaderPointerField, animation) : AnimationSources
        };
    }

    internal byte[] ReadAnimationSection(BattlePartyModelOwner owner, int field, int offset, int length)
    {
        _ = Cpu.PartyBankIndex(owner);
        if (!OwnedAnimationSources.TryGetValue((owner, field), out NativeBattleModelAnimationCopy? source) || source.Length == 0)
        {
            throw new NotSupportedException("The bound model has no active auxiliary animation section.");
        }
        return source.Read(offset, length);
    }

    internal byte[] ReadAnimationHeader(int header, int offset, int length)
    {
        RequireAnimationSourceOwners();
        if (AnimationSources.TryGetValue(header, out NativeBattleModelAnimationCopy? source))
        {
            if (source.Length == 0)
            {
                throw new NotSupportedException("Native auxiliary animation header has an explicitly absent section.");
            }
            return source.Read(offset, length);
        }
        if (offset < 0 || length < 0 || !AnimationPointers.TryGetValue(header, out int? pointer) || pointer is not int start)
        {
            throw new NotSupportedException("Native auxiliary animation header has no observed section owner.");
        }
        return AnimationFrames.ReadGuest(checked(start + offset), length);
    }
    public static NativeBattleModelCpuResources Unknown() => new(NativeBattleModelCpuBanks.Unknown(), Enumerable.Range(0, NativeBattleModelResourceRowAddress.NativeRowCount).Select(_ => NativeBattleModelCpuResourceRow.Unknown()).ToImmutableArray());
    public static NativeBattleModelCpuResources FromColdProcess(string executableHash = NativeFieldRuntimeProfile.FF8EnExecutableHash)
    {
        ImmutableDictionary<int, NativeBattleModelCpuReference?> pointers = new[] { 8, 12, 16, 20, 24, 28, 32, 40, 44, 48 }.ToImmutableDictionary(offset => offset, _ => (NativeBattleModelCpuReference?)null);
        NativeBattlePartyCpuLayout layout = NativeBattlePartyCpuLayout.ForImage(executableHash);
        return Unknown() with
        {
            EnemyResources = ImmutableDictionary<int, NativeBattleModelCpuBank>.Empty,
            EnemyGuestMemory = layout == NativeBattlePartyCpuLayout.Classic ? ColdClassicEnemyGuestMemory : null,
            Cpu = NativeBattleModelCpuBanks.Unknown(layout),
            Palettes = NativeBattleModelCpuBank.Unknown().Write(0, new byte[0xC00]),
            Rows = Enumerable.Range(0, NativeBattleModelResourceRowAddress.NativeRowCount).Select(_ => new NativeBattleModelCpuResourceRow(pointers)).ToImmutableArray()
        };
    }

    public NativeBattleModelCpuResources WithPresentationRoster(BattleModelRoster roster, NativeBattleModelAliases aliases)
    {
        ArgumentNullException.ThrowIfNull(roster);
        Validate();
        NativeBattleModelCpuBanks cpu = Cpu.WithPresentationRoster(roster, aliases);
        int capacity = NativeBattleModelResourceRowAddress.CapacityForRoster(roster);
        if (Rows.Length >= capacity)
        {
            return ReferenceEquals(cpu, Cpu) ? this : this with { Cpu = cpu };
        }

        ImmutableArray<NativeBattleModelCpuResourceRow>.Builder rows = ImmutableArray.CreateBuilder<NativeBattleModelCpuResourceRow>(capacity);
        rows.AddRange(Rows);
        while (rows.Count < capacity)
        {
            rows.Add(NativeBattleModelCpuResourceRow.Unknown());
        }
        return this with { Cpu = cpu, Rows = rows.MoveToImmutable() };
    }

    internal static bool HasResourceRowExtent(NativeBattleModelCpuBanks cpu, ImmutableArray<NativeBattleModelCpuResourceRow> rows)
    {
        return !rows.IsDefault && rows.Length >= NativeBattleModelResourceRowAddress.NativeRowCount;
    }

    /// <summary>Invalidated resource rows retain physical bytes, but no derived extent belongs to the next load.</summary>
    public NativeBattleModelCpuResources InvalidateResourceExtents()
    {
        return this with { Rows = Rows.Select(row => row with { Lengths = ImmutableDictionary<int, int>.Empty }).ToImmutableArray(), EnemyResources = ImmutableDictionary<int, NativeBattleModelCpuBank>.Empty };
    }

    public void Validate()
    {
        Cpu.Validate();
        if (NextEnemyResourceId < 0 || EnemyResources is { } resources && resources.Any(item => item.Key < 0 || item.Key >= NextEnemyResourceId || item.Value is null || item.Value.Capacity < 0 || item.Value.HasResourceStorage))
        {
            throw new InvalidDataException("Enemy resources require bounded immutable owners and monotonic identities.");
        }
        if (EnemyResources is { } owners)
        {
            foreach (NativeBattleModelCpuBank owner in owners.Values)
            {
                _ = owner.Read(0, 0);
            }
        }
        if (Palettes.Capacity != NativeBattleModelCpuBank.Length || AnimationFrames.Capacity != NativeBattleModelCpuBank.Length || Palettes.HasResourceStorage || AnimationFrames.HasResourceStorage)
        {
            throw new InvalidDataException("Native palette and legacy diagnostic animation storage requires its fixed physical capacity.");
        }
        if (Cpu.Banks.IsDefault || Cpu.Banks.Length != 3 || !HasResourceRowExtent(Cpu, Rows) || Rows.Any(row => row is null) || AnimationPointers.Any(item => item.Key < 0 || item.Key >= 96 || item.Value is < 0 || item.Value >= AnimationFrames.Capacity))
        {
            throw new InvalidDataException("Model CPU resources require three native banks and the resource row extent authorized by their roster.");
        }
        if (PresentationPalettes is { } palettes)
        {
            if (Cpu.PresentationRoster is null)
            {
                throw new InvalidDataException("Hosted saved palette slots require their presentation roster.");
            }
            foreach ((BattlePartyModelOwner owner, NativeBattleModelCpuBank bank) in palettes)
            {
                _ = Cpu.PartyBankIndex(owner);
                if (bank is null || bank.Capacity != NativeBattleModelCpuBank.Length || bank.HasResourceStorage)
                {
                    throw new InvalidDataException("Hosted saved palettes require the original sparse palette-bank layout.");
                }
                _ = bank.Read(0, 0);
            }
        }
        RequireAnimationSourceOwners();
        foreach ((int header, NativeBattleModelAnimationCopy source) in AnimationSources)
        {
            if (header is < 0 or >= 96 || header % 32 != source.HeaderPointerField)
            {
                throw new InvalidDataException("Native auxiliary animation source requires its body or linked header field.");
            }
            source.Validate();
        }
        foreach (((BattlePartyModelOwner owner, int field), NativeBattleModelAnimationCopy source) in OwnedAnimationSources)
        {
            _ = Cpu.PartyBankIndex(owner);
            if (field != source.HeaderPointerField)
            {
                throw new InvalidDataException("Owned auxiliary animation differs from its bound header field.");
            }
            source.Validate();
        }
        foreach (NativeBattleModelCpuBank bank in Cpu.Banks.Append(Palettes).Append(AnimationFrames))
        {
            _ = bank.Read(0, 0);
        }
        if (EnemyCursor is < 0 || EnemyLinkedSlots > 7 || (LastModel142Row is int lastRow && (uint)lastRow >= (uint)Rows.Length) || Rows.Any(row => row.PrivateLength4 < 0 || row.SharedLength8 < 0 || row.Lengths.Any(item => item.Value < 0) || row.Fields.Any(field => field.Value is { } reference && !HasValidRowReference(reference))))
        {
            throw new InvalidDataException("Native model resource row points outside its known logical bank.");
        }
    }

    private bool HasValidRowReference(NativeBattleModelCpuReference reference)
    {
        if (!new NativeBattleResourcePointer(reference, null).HasValidOwner())
        {
            return false;
        }
        if (reference.Bank < 3 || reference.IsPresentationResource)
        {
            return reference.EffectiveLayout == Cpu.EffectiveLayout && reference.Offset <= Cpu.GetBank(reference.Bank).ResourceCapacity;
        }
        return true;
    }

    private void RequireAnimationSourceOwners()
    {
        if (AnimationSources is null || AnimationSources.Any(item => item.Value is null))
        {
            throw new InvalidDataException("Native auxiliary animation sources require an explicit map and section owners.");
        }
    }

    public NativeBattleModelCpuResources SavePalettes507400(NativeBattleModelTextureLoad load)
    {
        return this with { Palettes = CopySavedPalettes(load, Palettes, out _) };
    }

    public NativeBattleModelCpuResources SavePalettes507400(NativeBattleModelTextureLoad load, BattleModelOwner owner)
    {
        if (owner is not BattlePartyModelOwner party)
        {
            return this;
        }
        _ = Cpu.PartyBankIndex(party);
        NativeBattleModelCpuBank prior = PresentationPalettes?.GetValueOrDefault(party) ?? Palettes;
        NativeBattleModelCpuBank updated = CopySavedPalettes(load, prior, out bool copied);
        return !copied ? this : this with { PresentationPalettes = (PresentationPalettes ?? ImmutableDictionary<BattlePartyModelOwner, NativeBattleModelCpuBank>.Empty).SetItem(party, updated) };
    }

    public byte[] ReadPartyStatusPalette(BattleModelOwner owner)
    {
        if (owner is not BattlePartyModelOwner party)
        {
            throw new InvalidDataException("Saved party palettes require a bound party owner.");
        }
        int bank = Cpu.PartyBankIndex(party);
        int textureSlot = NativeBattlePresentationCpuBanks.IsExtension(bank) ? 0 : bank;
        return (PresentationPalettes?.GetValueOrDefault(party) ?? Palettes).Read(textureSlot * 1024, 1024);
    }

    private static NativeBattleModelCpuBank CopySavedPalettes(NativeBattleModelTextureLoad load, NativeBattleModelCpuBank palettes, out bool copied)
    {
        copied = false;
        foreach (int offset in load.TimOffsets)
        {
            ReadOnlySpan<byte> source = load.Source.Data.AsSpan();
            short x = BinaryPrimitives.ReadInt16LittleEndian(source.Slice(offset + 12));
            short y = BinaryPrimitives.ReadInt16LittleEndian(source.Slice(offset + 14));
            int slot = y - 224;
            if (x < 256 && slot is >= 0 and < 6)
            {
                if (offset > source.Length - 20 - 512)
                {
                    throw new InvalidDataException("Native507400 saved palette copy leaves its actual TIM source.");
                }
                palettes = palettes.Write(slot * 512, source.Slice(offset + 20, 512));
                copied = true;
            }
        }
        return palettes;
    }
}
public sealed record NativeBattleModelResourceCompletion(NativeBattleModelCpuBanks Cpu, ImmutableArray<NativeBattleModelCpuResourceRow> Rows, int ActiveBodyRow, int? ActiveLinkedRow, NativeBattleModelAnimationCopy? AnimationCopy, int? ScratchCandidate);

/// <summary>Resource-only5077B0/5079B0/507BF0/507E20 completion. This does not initialize a model or consume RNG.</summary>
public static class NativeBattleModelResourceCopies
{
    internal static void RequireInactiveTransition(NativeBattleModelCpuResources previous, NativeBattleModelResourceCompletion completed, NativeBattleGraphicsState graphics)
    {
        HashSet<int> promoted = previous.Cpu.Banks.Select((bank, index) => (bank, index)).Where(item => !item.bank.HasResourceStorage && completed.Cpu.Banks[item.index].HasResourceStorage).Select(item => item.index).ToHashSet();
        RequireInactiveBanks(previous, promoted, graphics);
    }

    internal static void RequirePlannedTransition(NativeBattleModelCpuResources previous, BattlePartyModelOwner owner, NativeBattleGraphicsState graphics)
    {
        if (!CanUseResourceStorage(previous, owner, graphics))
        {
            throw new NotSupportedException("Promoting a guest model bank to logical resources requires an unloaded model and no active resource consumers.");
        }
    }

    internal static bool CanUseResourceStorage(NativeBattleModelCpuResources previous, BattlePartyModelOwner owner, NativeBattleGraphicsState graphics)
    {
        int selected = previous.Cpu.PartyBankIndex(owner);
        return CanPromoteBanks(previous, previous.Cpu.GetBank(selected).HasResourceStorage ? [] : [selected], graphics);
    }

    private static void RequireInactiveBanks(NativeBattleModelCpuResources previous, HashSet<int> promoted, NativeBattleGraphicsState graphics)
    {
        if (!CanPromoteBanks(previous, promoted, graphics))
        {
            throw new NotSupportedException("Promoting a guest model bank to logical resources requires an unloaded model and no active resource consumers.");
        }
    }

    private static bool CanPromoteBanks(NativeBattleModelCpuResources previous, HashSet<int> promoted, NativeBattleGraphicsState graphics)
    {
        if (promoted.Count == 0)
        {
            return true;
        }
        return graphics.OriginalEffect is null && graphics.Effects.PublishedCount == 0 && graphics.ModuleEffects.PublishedCount == 0 && !graphics.ActorModels.Entries.Any(UsesLoadedBank);

        bool UsesLoadedBank(BattleModelEntry<BattleModelOwner> entry)
        {
            NativeBattleGraphicsModel model = entry.State;
            return (model.Flags0 & 2) != 0 && (entry.Owner is BattlePartyModelOwner party && previous.Cpu.PartyBankOwners.TryGetValue(party, out int bank) && promoted.Contains(bank) || model.ActiveStagedResourceRow100 is not null || model.LinkedStagedResourceRow is not null || UsesRow(model.ActiveResourceRow100) || UsesRow(model.OriginalResourceRow104) || UsesRow(model.TextureResourceIndex) || UsesRow(model.LinkedTextureResourceIndex));
        }

        bool UsesRow(int? index)
        {
            return index is int row && previous.Rows[row].Fields.Values.Any(reference => reference is not null && promoted.Contains(reference.Bank));
        }
    }

    public static NativeBattleModelResourceCompletion Complete(NativeBattleModelResourceBind bind, NativeBattleModelCpuBanks cpu, ImmutableArray<NativeBattleModelCpuResourceRow> rows, int bodyRow, int? linkedRow)
    {
        if (!NativeBattleModelCpuResources.HasResourceRowExtent(cpu, rows) || (uint)bodyRow >= (uint)rows.Length || cpu.Banks.IsDefault || cpu.Banks.Length != 3 || (linkedRow is int linkedAlias && (uint)linkedAlias >= (uint)rows.Length))
        {
            throw new InvalidDataException("Model resource completion requires body and linked aliases within its actual resource row extent.");
        }
        cpu.Validate();
        NativeBattleModelLoadTask task = bind.Task;
        NativeBattleModelDatSource source = bind.PreparedDat;
        if (task.Owner is not BattlePartyModelOwner party)
        {
            throw new InvalidDataException("Party resource completion requires its party owner.");
        }
        _ = bind.PartyPlan?.Part(task);
        int actorBank = cpu.PartyBankIndex(party);
        int bank = actorBank;
        NativeBattleModelCpuResourceRow body = rows[bodyRow];
        int origin;
        int firstSection;
        int endSection;
        int? scratch = null;
        NativeBattleModelAnimationCopy? animation = null;
        if (task.Callback is 0x5077B0 or 0x5079B0)
        {
            origin = 0;
            firstSection = 0;
            bool special = task.Callback == 0x5079B0;
            endSection = special ? 7 : 5;
            body = body with { Lengths = ImmutableDictionary<int, int>.Empty };
            body = Section(body, 12, 0);
            body = Section(body, 16, 1);
            body = Section(body, 20, 2);
            body = Section(body, 48, 3, source.Section(3) == source.Section(4));
            body = Section(body, 44, 4).Set(8, At(endSection));
            if (special)
            {
                body = Section(body, 24, 5);
                body = Section(body, 40, 6);
            }
            int animationSection = source.PartyEntryAnimationSection;
            int start = source.Section(animationSection);
            int end = source.Section(animationSection + 1);
            animation = new(task.OriginalSlot is { } bodySlot ? bodySlot.Offset * 0x3020 + 0x20 : null, source.Bytes, start, end - start, 8);
            scratch = ReadScratchCandidate(source);
            rows = rows.SetItem(bodyRow, body);
        }
        else if (task.Callback == 0x507BF0)
        {
            int row = linkedRow ?? throw new NotSupportedException("Native507BF0 requires its selected type2 resource-row alias.");
            NativeBattleModelCpuReference tail = body.Require(8);
            ValidateTail(tail);
            bank = tail.Bank;
            origin = tail.Offset;
            firstSection = 0;
            endSection = 5;
            NativeBattleModelCpuResourceRow linked = rows[row] with { Lengths = ImmutableDictionary<int, int>.Empty };
            linked = Section(linked, 12, 0);
            linked = Section(linked, 16, 1);
            linked = Section(linked, 20, 2);
            // The linked DAT supplies no sequence pointer. Newly allocated hosted rows have no cold-process
            // DWORD44, but animation bank rebinding still copies that empty field along with the mesh.
            if (row >= NativeBattleModelResourceRowAddress.NativeRowCount && !linked.Fields.ContainsKey(44))
            {
                linked = linked.Set(44, null);
            }
            body = Section(body, 24, 3);
            body = Section(body, 40, 4) with { LinkedPhysicalIndex36 = task.OriginalSlot?.Offset };
            rows = rows.SetItem(row, linked).SetItem(bodyRow, body);
            int animationSection = source.PartyEntryAnimationSection;
            int start = source.Section(animationSection);
            int end = source.Section(animationSection + 1);
            animation = new(task.OriginalSlot is { } linkedSlot ? linkedSlot.Offset * 0x3020 + 0x2020 : null, source.Bytes, start, end - start, 24);
            scratch = ReadScratchCandidate(source);
        }
        else if (task.Callback == 0x507E20)
        {
            NativeBattleModelCpuReference tail = body.Require(8);
            ValidateTail(tail);
            bank = tail.Bank;
            origin = tail.Offset;
            firstSection = 0;
            endSection = 3;
            body = Section(body, 24, 1);
            body = Section(body, 40, 2) with { LinkedPhysicalIndex36 = task.OriginalSlot?.Offset };
            rows = rows.SetItem(bodyRow, body);
        }
        else
        {
            throw new NotSupportedException("Native resource completion requires its original lower-level copy callback.");
        }
        int first = source.Section(firstSection);
        int length = source.Section(endSection) - first;
        NativeBattleModelCpuBank selected = cpu.GetBank(bank);
        if (bind.PartyPlan is { } plan)
        {
            plan.RequireSource(task, source, false);
            if (plan.Layout != cpu.EffectiveLayout || bank != actorBank || origin != (task.Callback is 0x507BF0 or 0x507E20 ? plan.Body.CopiedLength : 0))
            {
                throw new InvalidDataException("Party load completion left its planned bank, layout or body-tail placement.");
            }
            if (plan.UseResourceStorage)
            {
                selected = selected.PromoteResourceStorage();
            }
        }
        NativeBattleModelCpuBank changed = selected.BindPartyResource(origin, source.Bytes, first, length);
        if (task.Callback == 0x507E20)
        {
            NativeBattleModelCpuReference geometry = body.Require(16);
            if (geometry.Bank != bank)
            {
                throw new NotSupportedException("Native507E20 relative geometry patch requires the body's actual shared CPU bank.");
            }
            int directoryEntry = checked(geometry.Offset + 4 * (task.SharedWeaponBodyObjectIndex + 1));
            _ = changed.Read(directoryEntry, 4);
            byte[] relative = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(relative, checked(origin - geometry.Offset + 8));
            changed = changed.Write(directoryEntry, relative);
            body = body with { Lengths = body.Lengths.SetItem(16, checked(origin + length - geometry.Offset)) };
            rows = rows.SetItem(bodyRow, body);
        }
        for (int index = 0; index < rows.Length; index++)
        {
            NativeBattleModelCpuResourceRow current = rows[index];
            foreach ((int field, NativeBattleModelCpuReference? reference) in current.Fields)
            {
                if (reference is not null && reference.Bank == bank && reference.ResourceOnly != changed.HasResourceStorage)
                {
                    current = current.Set(field, reference with { ResourceOnly = changed.HasResourceStorage });
                }
            }
            rows = rows.SetItem(index, current);
        }
        cpu = cpu.WithBank(bank, changed);
        return new(cpu, rows, bodyRow, task.Callback == 0x507BF0 ? linkedRow : null, animation, scratch);

        void ValidateTail(NativeBattleModelCpuReference tail)
        {
            if (cpu.PresentationRoster is not null && (tail.Bank != actorBank || tail.EffectiveLayout != cpu.EffectiveLayout ||
                !new NativeBattleResourcePointer(tail, null).HasValidOwner()))
            {
                throw new InvalidDataException("Hosted party resource tail does not belong to the actor's CPU bank.");
            }
        }

        NativeBattleModelCpuReference At(int section) => new(bank, checked(origin + source.Section(section) - source.Section(0))) { Layout = cpu.Layout, ResourceOnly = NativeBattlePresentationCpuBanks.IsExtension(bank) };
        NativeBattleModelCpuResourceRow Section(NativeBattleModelCpuResourceRow row, int field, int section, bool absent = false)
        {
            row = row.Set(field, absent ? null : At(section));
            return row with { Lengths = absent ? row.Lengths.Remove(field) : row.Lengths.SetItem(field, source.Section(section + 1) - source.Section(section)) };
        }
    }

    /// <summary>507010 compares its signed DWORD candidate before publishing the low WORD.</summary>
    public static ushort UpdateScratchMaximum(ushort maximum, int candidate) => maximum < candidate ? unchecked((ushort)candidate) : maximum;

    public static int ReadScratchCandidate(NativeBattleModelDatSource source)
    {
        int position = source.Section(2) - 4;
        if (position < 0 || position > source.Bytes.Length - 4)
        {
            throw new InvalidDataException("Native507010 scratch candidate leaves its copied resource.");
        }
        return BinaryPrimitives.ReadInt32LittleEndian(source.Bytes.AsSpan().Slice(position));
    }
}
