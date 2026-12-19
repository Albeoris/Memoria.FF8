using System.Buffers.Binary;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class ConditionalResourceTests
{
    private static readonly PcTextureImage Marker = new(1, 1, new uint[] { 0xFFAABBCC });
    private static readonly Ff7MenuPortrait Portrait = new(1, 1, Marker.Argb);

    public static void Run()
    {
        CharacterRecords();
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed conditional resources. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation original = Ff7Installation.Discover(directory);
        using Ff7Session initial = Ff7Session.NewGame(original);
        Ff7SessionSave source = initial.Capture();
        Check(source.FieldResourceContext is null, "An unmodified session saved unnecessary resource state.");
        byte[] persistent = source.Vm.PersistentVariables.ToArray();
        BinaryPrimitives.WriteInt16LittleEndian(persistent, 300);
        Ff7SessionSave fixture = source with
        {
            Process = source.Process with { PlayerLocked = false, MenuDisabled = false, Movie = null },
            Vm = source.Vm with { PersistentVariables = persistent },
            Progress = source.Progress with { Inventory = [new(129, 1)] }
        };
        string markerPath = original.GetRequired(Ff7ResourceRole.Kernel).Path;
        string fieldTexture = TexturePath("char", initial.Models.First(model => model.HrcName.Equals("aaaa.hrc", StringComparison.OrdinalIgnoreCase)));
        Ff7WorldCharacterDescriptor cloud = Ff7PcExecutableData.LoadWorldCharacterDescriptor(original, 0);
        using Ff7WorldResources world = Ff7WorldResources.Load(original);
        string worldTexture = TexturePath("world", cloud.Load(world));
        bool FieldVariant(Ff7ResourceContext context) => context.FieldId == initial.MapId && context.PPV is 300 or 301 && context.CloudWeapon == 1;
        Ff7Installation conditional = original.WithConditionalReplacements(
        [
            new(fieldTexture, () => markerPath, FieldVariant),
            new("battle/ENEMY166_T00_00.dds", () => markerPath, FieldVariant),
            new("menu/tifa_00.dds", () => markerPath, FieldVariant),
            new(worldTexture, () => markerPath, context => context.FieldId == 1 && context.PPV == 300 && context.CloudWeapon == 1)
        ], decodePortrait: _ => Portrait, decodeTexture: _ => Marker);
        FieldModels(conditional, fixture);
        WorldModels(conditional, fixture, cloud);
        FieldScript(original, initial);
        Console.WriteLine("PASS FFVII conditional field, world and battle resources, equipment and cold continuation.");
    }

    private static void CharacterRecords()
    {
        static Ff7CharacterState Character(int id, byte weapon)
        {
            byte[] record = new byte[132];
            record[28] = weapon;
            return new(id, string.Empty, 1, 0, 1, 1, record);
        }
        Ff7Progress progress = new()
        {
            InitialKernelData = [],
            Characters = [Character(8, 118), Character(1, 16), Character(3, 47), Character(0, 2)],
            Party = [0, 255, 255],
            Inventory = [],
            Materia = []
        };
        Check(Ff7Session.CreateResourceContext(128, -1, progress) == new Ff7ResourceContext(128, -1, 2, 16, 47, 118), "Conditions must use the original weapon bytes by character record, including non-party members.");
    }

    private static void FieldModels(Ff7Installation installation, Ff7SessionSave fixture)
    {
        using Ff7Session session = Ff7Session.Restore(installation, fixture);
        using Ff7Session other = Ff7Session.Restore(installation, fixture);
        Check(!HasMarker(session.Models), "An unequipped weapon selected its alternate field model.");
        Check(session.TryEquipMenuItem(0, Ff7EquipmentSlot.Weapon, 129), "The field equipment transaction failed.");
        IReadOnlyList<Ff7FieldModelResources> selected = session.Models;
        Check(HasMarker(selected) && !HasMarker(other.Models), "The field model did not refresh in just the affected session.");
        Check(ReferenceEquals(session.CurrentResources.GetMenuPortrait(2), Portrait), "The selected menu portrait did not refresh.");
        using LgpArchive equipped = session.ForkBattleArchive();
        session.Machine.Variables.WriteWord(FieldBank.Persistent0Word, 0, 301);
        Check(ReferenceEquals(selected, session.Models), "A story update with the same matches reloaded the field model.");
        Ff7SessionSave save = session.Capture();
        Check(save.FieldResourceContext is { PPV: 300, CloudWeapon: 0 }, "A live model update replaced the script's field entry context.");
        using MemoryStream stream = new();
        CombinedSessionCodec.Write(stream, new() { ActiveGame = SessionGame.Ff7, Ff7 = save });
        stream.Position = 0;
        using Ff7Session restored = Ff7Session.Restore(installation, CombinedSessionCodec.Read(stream).Ff7!);
        Check(HasMarker(restored.Models) && restored.Capture().FieldResourceContext == save.FieldResourceContext, "Cold restore lost the current field model or the original script context.");
        session.Machine.Variables.WriteWord(FieldBank.Persistent0Word, 0, 302);
        Check(!HasMarker(session.Models), "A story update failed to remove the alternate field model.");
        Check(!ReferenceEquals(session.CurrentResources.GetMenuPortrait(2), Portrait), "A story update retained the alternate menu portrait.");
        using LgpArchive current = session.ForkBattleArchive();
        string texture = Ff7BattleTextureName.ArchiveMember("ENEMY166_T00")!;
        PcTexture Read(LgpArchive archive) => archive.ReadTexture(archive.Find(texture).Single(), "battle/ENEMY166_T00");
        Check(ReferenceEquals(Read(equipped).GetExternalImage(), Marker) && Read(current).GetExternalImage() is null, "Battle archive readers lost or leaked a selected texture.");
    }

    private static void WorldModels(Ff7Installation installation, Ff7SessionSave fixture, Ff7WorldCharacterDescriptor cloud)
    {
        byte[] persistent = fixture.Vm.PersistentVariables.ToArray();
        using Ff7WorldRuntime original = new(installation, persistent, 1, persistent.AsSpan(256 + 9, 3).ToArray());
        original.Advance();
        Ff7WorldProcess idle = original.Process with { MainState = 1, FadeRate = 0, FadeAlpha = 0, FadeDisplayedAlpha = 0, MovementEnabled = true, ControlLock = 0 };
        using Ff7Session session = Ff7Session.Restore(installation, fixture with { World = idle });
        Check(!HasMarker([cloud.Load(session.World!.ModelResources)]), "World models selected a variant before equipping it.");
        Check(session.TryEquipMenuItem(0, Ff7EquipmentSlot.Weapon, 129), "The world equipment transaction failed.");
        Check(HasMarker([cloud.Load(session.World.ModelResources)]), "An equipment change did not refresh the world model.");
        using Ff7Session restored = Ff7Session.Restore(installation, session.Capture());
        Check(HasMarker([cloud.Load(restored.World!.ModelResources)]), "The first world model after cold restore used stale equipment.");
        restored.World.WriteGlobalPersistentByte(0, 0);
        Check(!HasMarker([cloud.Load(restored.World.ModelResources)]), "World selection used the suspended field's story progress.");
    }

    private static void FieldScript(Ff7Installation original, Ff7Session initial)
    {
        string path = Path.GetTempFileName();
        try
        {
            byte[] section = initial.Field.Container.GetSection(PcFieldSectionKind.ScriptAndText).ToArray();
            "variant\0"u8.CopyTo(section.AsSpan(16, 8));
            File.WriteAllBytes(path, section);
            Ff7Installation installation = original.WithConditionalReplacements(
            [
                new($"flevel/{initial.Field.Name}.chunk.1", () => path, context => context.FieldId == initial.MapId && context.PPV < 300)
            ]);
            using Ff7Session session = Ff7Session.NewGame(installation);
            Check(session.Field.Scripts.Creator == "variant", "New Game ignored the conditional script section.");
            session.Machine.Variables.WriteWord(FieldBank.Persistent0Word, 0, 300);
            Check(ReferenceEquals(session.CurrentResources, installation), "The current selection did not leave the original script's story range.");
            Ff7SessionSave save = session.Capture();
            using Ff7Session restored = Ff7Session.Restore(installation, save);
            Check(restored.Field.Scripts.Creator == "variant" && ReferenceEquals(restored.CurrentResources, installation), "Saving across a story change replaced the loaded script during restore.");
            restored.AdvanceTick();
            try
            {
                using Ff7Session invalid = Ff7Session.Restore(installation, save with { FieldResourceContext = save.FieldResourceContext!.Value with { FieldId = initial.MapId + 1 } });
                throw new InvalidOperationException("The saved script context admitted a different field.");
            }
            catch (InvalidDataException)
            {
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string TexturePath(string archive, Ff7FieldModelResources model)
    {
        string name = model.Geometry.SelectMany(part => part.Descriptor.Textures).First();
        return $"{archive}/{Path.GetFileNameWithoutExtension(name)}_00.dds";
    }

    private static bool HasMarker(IReadOnlyList<Ff7FieldModelResources> models)
    {
        return models.SelectMany(model => model.Geometry).SelectMany(part => part.Textures).Any(texture => ReferenceEquals(texture.GetExternalImage(), Marker));
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
