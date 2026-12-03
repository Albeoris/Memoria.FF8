using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeEquipmentAffinityTests
{
    public static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP original-resource equipment affinities: MEMORIA_FF7_GAME_DIR is not configured.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7CharacterState cloud = original.Progress.Characters.Single(character => character.Id == 0);
        byte[] record = cloud.NativeRecord.ToArray();
        record[28] = 3;
        record[29] = 22;
        record[30] = 10;
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        Ff7CharacterState equipped = cloud with { NativeRecord = record };

        PutMateria(record, 0, 29);
        PutMateria(record, 1, 50);
        PutMateria(record, 2, 60);
        PutMateria(record, 3, 30);
        PutMateria(record, 8, 29, 9_999);
        PutMateria(record, 9, 49);
        PutMateria(record, 10, 86);
        PutMateria(record, 11, 30);
        PutMateria(record, 12, 29);
        PutMateria(record, 13, 52);

        byte[] before = record.ToArray();
        Ff7EquipmentEffects effects = Ff7NativeEquipmentEffects.Read(equipped, kernel);
        Check(effects.AttackElements == 0x0402 && effects.AttackStatuses == 8, "Linked Ice and Poison must add their effects to the weapon regardless of support socket orientation.");
        Check(effects.HalfElements == 1 && effects.NullElements == 0 && effects.AbsorbElements == 1, "Fire Armlet and the rank-one Elemental pair must both contribute Fire; an unsocketed pair must contribute nothing.");
        Check(effects.ImmuneStatuses == 0x000018CC && effects.AccessorySpecialEffect is null, "Added Effect Hades and Star Pendant must combine their original immunity masks.");
        Check(record.AsSpan().SequenceEqual(before), "Reading native equipment effects must not mutate character records.");

        record[30] = 19;
        PutMateria(record, 8, 29, 10_000);
        effects = Ff7NativeEquipmentEffects.Read(equipped, kernel);
        Check(effects.HalfElements == 0 && effects.NullElements == 1 && effects.AbsorbElements == 1, "The exact Elemental threshold must move the pair to Fire nullification while the Fire Armlet retains absorption.");
        record[29] = 25;
        PutMateria(record, 8, 29, 40_000);
        effects = Ff7NativeEquipmentEffects.Read(equipped, kernel);
        Check(effects.HalfElements == 7 && effects.NullElements == 1 && effects.AbsorbElements == 1, "The third rank must contribute Fire absorption while the Dragon Armlet and Fire Ring retain their own contributions.");
        PutMateria(record, 8, 29, 0xFFFFFF);
        Check(Ff7NativeEquipmentEffects.Read(equipped, kernel).AbsorbElements == 1, "Master Elemental must keep its rank-three defensive effect.");

        PutMateria(record, 1, 53);
        effects = Ff7NativeEquipmentEffects.Read(equipped, kernel);
        Check(effects.AttackElements == 0x8400, "A partner carrying the original hidden element must preserve that element bit.");
        PutMateria(record, 1, 30);
        Check(Ff7NativeEquipmentEffects.Read(equipped, kernel).AttackElements == 0x0400, "Two support materia must not form a linked effect.");

        CheckAccessory(equipped, kernel, 16, 0, 0x100, 0x100);
        CheckAccessory(equipped, kernel, 24, 1, 0x800000, 0x800000);
        CheckAccessory(equipped, kernel, 25, 2, 0x200000, 0x200000);
        CheckAccessory(equipped, kernel, 28, 3, 0x40000, 0x40000);
        CheckAccessory(equipped, kernel, 26, 6, 0x30000, 0);
        CheckAccessory(equipped, kernel, 30, 4, 0, 0);
        CheckAccessory(equipped, kernel, 31, 5, 0, 0);
        Check(Ff7NativeEquipmentEffects.IsAccessorySpecialSupported(4) && Ff7NativeEquipmentEffects.IsAccessorySpecialSupported(5) && !Ff7NativeEquipmentEffects.IsAccessorySpecialSupported(7), "The original Steal and Manipulate accessories must be admitted without accepting unknown selectors.");
        CheckIndependentPassives(original.Progress, kernel);
        CheckWalkingAccessories(installation, original.Progress, kernel);
        CheckCoverSelection();
        Console.WriteLine("PASS original-resource equipment affinities, linked materia, and accessory status projection");
    }

    private static void CheckIndependentPassives(Ff7Progress source, IReadOnlyList<KernelSection> kernel)
    {
        Ff7CharacterState cloud = source.Characters.Single(character => character.Id == 0);
        byte[] record = cloud.NativeRecord.ToArray();
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        cloud = cloud with { NativeRecord = record };
        PutMateria(record, 0, 5);
        PutMateria(record, 1, 16, 2_000);
        Ff7EquipmentEffects baseRanks = Ff7NativeEquipmentEffects.Read(cloud, kernel);
        Check(baseRanks.ExperienceBonusPercent == 50 && baseRanks.CoverChancePercent == 40 && baseRanks.GilBonusPercent == 0, "Original EXP Plus and Cover must use their equipped rank values without a native link.");
        PutMateria(record, 2, 5);
        PutMateria(record, 3, 16, 25_000);
        Ff7EquipmentEffects stacked = Ff7NativeEquipmentEffects.Read(cloud, kernel);
        Check(stacked.ExperienceBonusPercent == 100 && stacked.CoverChancePercent == 100, "Stacked EXP Plus must cap at double rewards and Cover must retain its guaranteed chance.");
        PutMateria(record, 2, byte.MaxValue);
        PutMateria(record, 3, byte.MaxValue);

        Ff7CharacterState knockedOut = source.Characters.Single(character => character.Id == 1);
        byte[] knockedOutRecord = knockedOut.NativeRecord.ToArray();
        knockedOutRecord.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(knockedOutRecord.AsSpan(44), 0);
        PutMateria(knockedOutRecord, 0, 6);
        knockedOut = knockedOut with { HitPoints = 0, NativeRecord = knockedOutRecord };
        Check(Ff7NativeEquipmentEffects.Read(knockedOut, kernel).GilBonusPercent == 100, "Installed Gil Plus must hit the party's original double-Gil cap at its first rank.");

        Ff7Progress progress = source with
        {
            Party = [0, 1, 255],
            AvailableCharacters = (ushort)(source.AvailableCharacters | 7),
            Characters = source.Characters.Select(character => character.Id switch { 0 => cloud, 1 => knockedOut, _ => character }).ToArray()
        };
        SceneEnemyReward reward = new(10, ReadOnlyMemory<byte>.Empty, 17, 11, 0, [], ReadOnlyMemory<byte>.Empty);
        SceneFormation formation = new(300, 0, -1, 0, 0, 0, 0, [], [new(10, Vector3.Zero, 0, 0, 0)], [reward], ReadOnlyMemory<byte>.Empty);
        Ff7Progress result = Ff7DebugVictory.Apply(progress, formation, kernel, 1, 1);
        Ff7BattleReward receipt = result.CompletedBattles.Single().Reward;
        Check(receipt.Gil == 22 && receipt.Experience == 17 && result.Gil == progress.Gil + 22, "A knocked-out active holder must still double party Gil while the common reward retains unboosted EXP.");
        Check(result.Characters.Single(character => character.Id == 0).Experience == cloud.Experience + 25 && result.Characters.Single(character => character.Id == 1).Experience == knockedOut.Experience, "EXP Plus must round a personal active award down and leave KO awards empty.");
        Check(result.Characters.Single(character => character.Id == 2).Experience == progress.Characters.Single(character => character.Id == 2).Experience + 8, "Reserve characters must get half of the original shared EXP.");
        Check(ReferenceEquals(result, Ff7DebugVictory.Apply(result, formation, kernel, 1, 1)), "Reissuing the same reward receipt must not grant rewards twice.");
        Ff7Progress guestResult = Ff7DebugVictory.Apply(progress, formation, kernel, 1, 2, guestStoryCharacters: [0, 1]);
        Check(guestResult.CompletedBattles.Single().Reward.Gil == 11 && ReferenceEquals(guestResult.Characters[0], cloud), "A dormant FFVII record must supply neither a Gil boost nor an origin experience award.");
    }

    private static void CheckCoverSelection()
    {
        byte[] randomTable = new byte[3988];
        randomTable[0xE1C] = 51;
        randomTable[0xE1D] = 0;
        randomTable[0xE1E] = 255;
        Ff7BattleRng random = new(randomTable, new(new byte[8]));
        int selected = Ff7NativeCover.SelectTarget(4, 0, [new(0, 100, 0), new(1, 20, 0), new(2, 100, 0)], random);
        Check(selected == 2 && random.Capture().Indices[0] == 3, "Cover must roll each eligible candidate, then choose among the successes using a separate native random byte.");
        random = new(randomTable, new(new byte[8]));
        selected = Ff7NativeCover.SelectTarget(1, 0, [new(0, 100, 0), new(1, 100, 0), new(2, 100, 4)], random);
        Check(selected == 0 && random.Capture().Indices[0] == 0, "Cover must skip its source, its original target, and an incapacitated candidate without draining battle randomness.");
    }

    private static void CheckWalkingAccessories(Ff7Installation installation, Ff7Progress source, IReadOnlyList<KernelSection> kernel)
    {
        Ff7CharacterState[] members = source.Characters.Select(character =>
        {
            byte[] record = character.NativeRecord.ToArray();
            record[30] = 0x1B;
            ushort hp = (ushort)(character.Id == 1 ? 0 : 11);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(44), hp);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(56), 15);
            return character with { HitPoints = hp, NativeRecord = record };
        }).ToArray();
        Ff7Progress party = source with { Party = [0, 1, 255], Characters = members };
        Check(Ff7NativeEquipmentEffects.Read(members[0], kernel).RestoresHitPointsWhileWalking, "Cat's Bell must appear in the shared equipment profile.");
        Ff7Progress ordinary = Ff7NativePartyRecovery.ApplyWalkingAccessories(party, null);
        Check(ordinary.Characters[0].HitPoints == 14 && ordinary.Characters[1].HitPoints == 2 && ordinary.Characters[2].HitPoints == 11, "Walking must add three HP, clear the low bit below the cap and skip reserve members.");
        Ff7Progress mixed = Ff7NativePartyRecovery.ApplyWalkingAccessories(ordinary, [1]);
        Check(mixed.Characters[0].HitPoints == 15 && mixed.Characters[1].HitPoints == 2 && BinaryPrimitives.ReadUInt16LittleEndian(mixed.Characters[0].NativeRecord.AsSpan(44)) == 15, "Walking recovery must reach an odd HP cap and preserve a guest's dormant equipment and HP.");

        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_MENU_TEST_SAVE");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }
        using Stream file = File.OpenRead(path);
        Ff7SessionSave saved = CombinedSessionCodec.Read(file).Ff7 ?? throw new InvalidDataException("The selected fixture has no FFVII field state.");
        Ff7SessionSave field = saved with { Progress = saved.Progress with { Party = [0, 1, 255], Characters = members, RandomEncountersEnabled = false } };
        foreach (var (x, y) in new[] { (0, -1), (1, 0), (0, 1), (-1, 0) })
        {
            using Ff7Session run = Ff7Session.Restore(installation, field);
            for (int tick = 0; tick < 30 && run.FieldGeneration == saved.FieldGeneration; tick++)
            {
                byte phase = run.Progress.Encounters.MovementCounter;
                run.MovePlayer(x, y, true);
                run.AdvanceTick();
                if (run.Progress.Encounters.MovementCounter < phase)
                {
                    Check(run.Progress.Characters[0].HitPoints == 14 && run.Progress.Characters[1].HitPoints == 2, "A completed field step must apply the accessory even with random encounters disabled.");
                    return;
                }
                Check(run.Progress.Characters[0].HitPoints == 11, "A partial step applied a walking accessory prematurely.");
            }
        }
        throw new InvalidOperationException("The selected field fixture did not permit a complete walking step.");
    }

    private static void PutMateria(byte[] character, int slot, byte id, uint abilityPoints = 0)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(character.AsSpan(64 + slot * 4), abilityPoints << 8 | id);
    }

    private static void CheckAccessory(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel, byte accessory, byte effect, uint initial, uint permanent)
    {
        character.NativeRecord[30] = accessory;
        Ff7EquipmentEffects projection = Ff7NativeEquipmentEffects.Read(character, kernel);
        Check(projection.AccessorySpecialEffect == effect && projection.InitialStatuses == initial && projection.PermanentStatuses == permanent, "The original accessory selector, initial status, and permanent status do not match.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
