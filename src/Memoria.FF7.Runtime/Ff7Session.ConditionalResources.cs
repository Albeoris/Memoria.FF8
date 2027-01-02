using System.Buffers.Binary;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    private Ff7ResourceContext? selectedContext;
    private Ff7Installation? selectedResources;
    private Ff7ResourceContext? fieldResourceContext;
    private Ff7Installation? fieldResources;
    private Ff7Installation? displayedModelResources;
    private Ff7FieldModelResources[]? displayedModels;

    /// <summary>The current resource selection is local to this session, including navigation forks.</summary>
    public Ff7Installation CurrentResources
    {
        get
        {
            if (!installation.HasConditionalReplacements || Machine is null)
            {
                return installation;
            }
            if (World is { } world)
            {
                short progress = unchecked((short)(world.ReadPersistentByte(0) | world.ReadPersistentByte(1) << 8));
                return SelectResources(CreateResourceContext(world.EntrySelector, progress, Progress));
            }
            return SelectResources(CreateResourceContext(MapId, Machine.Variables.ReadWord(FieldBank.Persistent0Word, 0), Progress));
        }
    }

    internal static Ff7ResourceContext CreateResourceContext(int fieldId, short progress, Ff7Progress party)
    {
        int weaponOffset = EquipmentLayout(Ff7EquipmentSlot.Weapon).CharacterOffset;
        int Weapon(int recordId)
        {
            foreach (Ff7CharacterState character in party.Characters)
            {
                if (character.Id == recordId)
                {
                    return character.NativeRecord[weaponOffset];
                }
            }
            return byte.MaxValue;
        }
        return new(fieldId, progress, Weapon(0), Weapon(1), Weapon(3), Weapon(8));
    }

    private Ff7Installation SelectResources(Ff7ResourceContext context)
    {
        if (selectedContext != context)
        {
            selectedResources = (selectedResources ?? installation).ForContext(context);
            selectedContext = context;
        }
        return selectedResources!;
    }

    private Ff7ResourceContext? RestoredFieldContext(int map, Ff7SessionSave save)
    {
        if (!installation.HasConditionalReplacements)
        {
            return null;
        }
        if (save.FieldResourceContext is not { } context)
        {
            return CreateResourceContext(map, BinaryPrimitives.ReadInt16LittleEndian(save.Vm.PersistentVariables), Progress);
        }
        if (context.FieldId != map || context.PPV is < short.MinValue or > short.MaxValue || (uint)context.CloudWeapon > byte.MaxValue || (uint)context.BarretWeapon > byte.MaxValue || (uint)context.AerisWeapon > byte.MaxValue || (uint)context.CidWeapon > byte.MaxValue)
        {
            throw new InvalidDataException("FFVII saved field resource context is invalid for this map.");
        }
        return context;
    }

    // Keep the loaded script and its animation clocks stable. A new weapon can select different visible models in the same field.
    private IReadOnlyList<Ff7FieldModelResources> DisplayedModels()
    {
        if (!installation.HasConditionalReplacements || World is not null || fieldResources is null)
        {
            return models;
        }
        Ff7Installation current = CurrentResources;
        if (ReferenceEquals(current, fieldResources))
        {
            return models;
        }
        if (!ReferenceEquals(current, displayedModelResources))
        {
            using LgpArchive selectedFields = current.OpenArchive(Ff7ResourceRole.FieldArchive);
            displayedModels = LoadModels(current, selectedFields, Field);
            displayedModelResources = current;
        }
        return displayedModels!;
    }

    private Ff7FieldModelResources[] LoadModels(Ff7Installation selected, LgpArchive selectedFields, Ff7FieldResources field)
    {
        using LgpArchive? overrides = ReferenceEquals(selected, installation) ? null : selected.OpenArchive(Ff7ResourceRole.CharacterArchive);
        Ff7FieldModelLoader loader = overrides is null ? fieldModels : new(overrides);
        return field.Models.Models.Select(model => loader.Load(model, executable, selectedFields, selected.AdvancedBlinking)).ToArray();
    }
}
