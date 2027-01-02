using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using Albeoris.Games.FF8.TextEncoding;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

/// <summary>Transfers persisted original save owners and supplies cold defaults for process-only state.</summary>
public static partial class NativePcSaveConverter
{
    private const int Main = NativePcSaveData.MainOffset;
    private const int Event = NativePcSaveData.EventBankOffset;
    private const int World = Main + 4624;

    public static GameState Import(byte[] file, GameAssets assets)
    {
        return Import(file, assets, null);
    }

    public static GameState Import(byte[] file, GameAssets assets, string? sourceKernelSha256)
    {
        ArgumentNullException.ThrowIfNull(assets);
        GameSession session = GameSession.CreateColdProcess(assets.ReadColdProcessNativeBattleMemory());
        session.StartNewGame();
        GameState defaults = session.State with
        {
            CharacterVitals = assets.ReadNewGameCharacterVitals(),
            CharacterAppearance = assets.ReadNewGameCharacterAppearance(),
            Economy = assets.ReadNewGameEconomy(),
            InputConfiguration = assets.ReadNewGameInputConfiguration(),
            ShopHistory = assets.ReadNewGameShopHistory(),
            WeaponRecipes = assets.ReadNewGameWeaponRecipes(),
            ShotAvailability = assets.ReadNewGameShotAvailability(),
            LimitProgress = assets.ReadNewGameLimitProgress(),
            PocketStation = assets.ReadNewGamePocketStation(),
            KnownMagic = assets.ReadNewGameKnownMagic(),
            ScannedModels = assets.ReadNewGameScannedModels(),
            SavedBattleFlags = assets.ReadNewGameSavedBattleFlags(),
            GlobalRandom = assets.ReadNewGameGlobalRandom(),
            SeeD = session.State.SeeD! with { SalaryTable = assets.ReadNativeSalaryTable() }
        };
        NativeGuardianForceAbilityResource? identity = sourceKernelSha256 is null ? null : NativeGuardianForceAbilityResource.Read(assets.Resources);
        byte[]? sourceScene = identity is null ? null : assets.Resources.Read(new ResourceKey("battle/scene.out"));
        return Import(file, defaults, id => assets.LoadField(id).Name, assets.Resources.Source.Language, sourceKernelSha256, identity, sourceScene);
    }

    public static GameState Import(byte[] file, GameState defaults, Func<int, string> resolveFieldName, string language)
    {
        return Import(file, defaults, resolveFieldName, language, null, null);
    }

    internal static GameState Import(byte[] file, GameState defaults, Func<int, string> resolveFieldName, string language, string? sourceKernelSha256, NativeGuardianForceAbilityResource? identity, byte[]? sourceScene = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(resolveFieldName);
        NativePcSaveData original = NativePcSaveCodec.Decode(file);
        NativeCharacterVitals characterDefaults = defaults.CharacterVitals ?? throw new InvalidDataException("Original save import requires installed kernel character definitions.");
        NativeFfNxSaveImport.Resolved? translated = null;
        if (sourceKernelSha256 is not null)
        {
            if (sourceKernelSha256.Length != 64 || !sourceKernelSha256.All(Uri.IsHexDigit))
            {
                throw new ArgumentException("The source kernel fingerprint must be a SHA-256 digest.", nameof(sourceKernelSha256));
            }
            if (identity is null || characterDefaults.MenuDefinitions.RemovedAbilities.IsDefault || !sourceKernelSha256.Equals(identity.SourceMap.SourceKernelSha256, StringComparison.OrdinalIgnoreCase) || characterDefaults.KernelSha256 != identity.KernelSha256 || characterDefaults.InitOutSha256 != identity.InitializationSha256)
            {
                throw new NotSupportedException("The declared native save source does not match the reviewed GF ability map for the active profile.");
            }
            translated = NativeFfNxSaveImport.Read(original.Block, identity);
        }
        else if (!characterDefaults.MenuDefinitions.RemovedAbilities.IsDefault || NativeFfNxSaveImport.HasExtensionMarker(original.Block))
        {
            throw new NotSupportedException("Importing this native save requires the matching reviewed profile and an explicit source kernel fingerprint. Use --import-save with --source-kernel-sha256.");
        }
        byte[] block = translated?.Block ?? original.Block;
        bool relocatedScanHistory = translated is not null && sourceScene is not null && HasRelocatedScanHistory(sourceScene);
        FF8Encoding encoding = NativeTextEncoding.Create(language);
        Dictionary<int, string> names = [];
        foreach ((int subject, int offset) in new[] { (0, 408), (1, 420), (2, 432), (GameNames.BokoSubject, 444), (GameNames.GrieverSubject, Main + 2732) }.Concat(Enumerable.Range(0, 16).Select(gf => (16 + gf, Main + gf * 68))))
        {
            int count = Array.IndexOf(block, (byte)0, offset, 12) is int end && end >= offset ? end - offset : 12;
            string name = encoding.GetString(block, offset, count);
            if (GameNames.IsValidDraft(name) && !string.IsNullOrWhiteSpace(name))
            {
                names[subject] = name;
            }
        }
        original = original with { Names = names };
        byte B(int offset) => block[Main + offset];
        ushort W(int offset) => ReadWord(block, Main + offset);
        uint D(int offset) => ReadDWord(block, Main + offset);
        byte E(int address) => block[Event + address];
        ushort EW(int address) => ReadWord(block, Event + address);
        uint ED(int address) => ReadDWord(block, Event + address);
        ushort module = W(3312) == 2 ? (ushort)2 : (ushort)1;
        NativeCharacterVitals vitals = ReadCharacters(block, characterDefaults.WithoutAdditionalGuardianForces(), translated?.Learned).RestoreAdditionalGuardianForces(characterDefaults, []);
        NativeEconomy economy = defaults.Economy ?? throw new InvalidDataException("Original save import requires initialized inventory definitions.");
        if (translated?.Items is { } extendedItems && extendedItems.Length != economy.Items.Length)
        {
            throw new NotSupportedException("The active profile cannot represent the FFNx inventory capacity without losing item slots.");
        }
        NativeItemStock[] items = translated?.Items ?? Enumerable.Range(0, economy.Items.Length).Select(slot => slot < NativeEconomy.ItemSlotCount ? new NativeItemStock(B(2804 + 2 * slot), B(2805 + 2 * slot)) : new NativeItemStock(0, 0)).ToArray();
        economy = economy with { Items = items, ItemOrder = block.AsSpan(Main + 2772, 32).ToArray(), Gil = D(2748), PastGil = D(2752), EventBankGil72 = ED(72), EventBankPastGil76 = ED(76) };
        if (translated?.Items is null && items.Length == NativeEconomy.ExtendedItemSlotCount)
        {
            economy = economy.NormalizeExtendedInventory();
        }
        NativeCharacterAppearance? appearance = defaults.CharacterAppearance is { } dress ? dress with { Records = Enumerable.Range(0, 8).Select(row => new NativeCharacterDress(B(1088 + 152 * row + 91))).ToArray() } : null;
        uint pcOptions = D(2708);
        uint supportedExperienceOption = unchecked((byte)(pcOptions >> 8)) == 1 ? 0x100u : 0u;
        NativeInputConfiguration? configuration = defaults.InputConfiguration is { } input ? input with { Options = (input.Options & 0x00FF00FE) | supportedExperienceOption | (pcOptions & 0xFF000001), NativeBattleSpeedByte = B(2704), BattleMessageSpeed = B(2705), FieldMessageSpeedByte = B(2706), SoundVolume = B(2707) < 20 ? (byte)100 : B(2707) } : null;
        NativeCardInventory cards = NativeCardInventory.CreateNewGame() with
        {
            Cards = block.AsSpan(Main + 4752, 110).ToArray(),
            ObtainedRareCards = block.AsSpan(Main + 4862, 5).ToArray(),
            CollectionFlags = B(4867),
            TripleTriadStatistics = new TripleTriadStatistics(W(4868), W(4870), W(4872)),
            TripleTriadRandomState = D(4876)
        };
        NativeSeeDState seed = (defaults.SeeD ?? NativeSeeDState.CreateNewGame()) with { RankPoints = EW(16), KillBaseline18 = EW(18), SalaryMovementCounter = ED(8), SalaryDisplayCountdown184 = EW(184), PreviousRank186 = EW(186), TestLevel = B(3299), SalaryUiEnabled = (ED(104) & 16) == 0 };
        NativeWorldControlState controls = NativeWorldControlState.CreateNewGame() with { EventFlags103 = E(103), EventFlags104 = ED(104), MusicKeep207 = E(207), Menu209 = E(209) };
        NativeExamTimerState timer = (defaults.ExamTimer ?? NativeExamTimerState.FromColdProcess()).SetRemaining(unchecked((int)D(3204))) with { Event182Mask4 = (E(182) & 4) != 0, Event183Mask1 = (E(183) & 1) != 0, SaveGlobalMask4 = (B(3282) & 4) != 0 };
        NativeFieldFadeState fade = defaults.FieldFade ?? NativeFieldFadeState.FromColdProcess();
        NativeFadeWords savedFade = NativeFadeWords.Zero();
        for (int index = 0; index < 12; index++)
        {
            savedFade = savedFade.With(index, unchecked((short)EW(216 + 2 * index)));
        }
        int fieldId = module == 1 ? W(3314) : EW(84);
        if (fieldId < 72)
        {
            throw new InvalidDataException("Original save has no ordinary field location or previous field.");
        }
        GameState result = defaults with
        {
            OriginalSave = original,
            NativeSaveInteroperability = NativeSaveInteroperability.Capture(original),
            GameplaySceneFacts = GameplaySaveSceneFacts.FromOriginalSave(original, fieldId, module == 1 ? SceneKind.Field : SceneKind.WorldMap),
            GameplayFieldLocation = module == 1 ? new GameplaySaveFieldLocation((ushort)fieldId, W(3316), Enumerable.Range(0, 3).Select(slot => (NativeFieldLocationPose?)original.ReadFieldPartyPosition(slot)).ToArray()) { IsNativeImport = true } : null,
            GameplayPreferences = new GameplayPreferences { AtbMode = defaults.GameplayPreferences.AtbMode, GunbladeMode = defaults.GameplayPreferences.GunbladeMode },
            BattleLoadouts = null,
            RefinedCardIds = [],
            Scene = module == 1 ? SceneKind.Field : SceneKind.WorldMap,
            FieldId = fieldId,
            FieldName = resolveFieldName(fieldId),
            PreviousFieldId = module == 1 ? W(3316) : EW(84),
            WorldConfiguration = NativeWorldConfiguration.FromOriginalSave(E(86), fieldId, Convert.ToHexString(SHA256.HashData(original.Block))),
            FieldLoadContext = module == 1 ? NativeFieldLoadContext.FromOriginalSave(fieldId) : null,
            FieldArrival = module == 1 ? new FieldTransition(fieldId, unchecked((short)W(3318)), unchecked((short)W(3324)), W(3330), B(3336)) : null,
            X = module == 1 ? unchecked((short)W(3318)) : 0,
            Y = module == 1 ? unchecked((short)W(3324)) : 0,
            EventState = null,
            DepartingFieldState = null,
            World = null,
            Battle = null,
            NativeFieldLocation = null,
            FieldRequestPacket = null,
            CharacterVitals = vitals,
            CharacterAppearance = appearance,
            Economy = economy,
            InputConfiguration = configuration,
            CardInventory = cards,
            SeeD = seed,
            WorldControls = controls,
            DiscProcess = NativeDiscProcessState.CreateNewGame().Assign(E(204)),
            WorldEntryMemory = NativeWorldEntryMemory.CreateNewGame() with { Bytes = block.AsSpan(Event + 256, 12).ToArray().ToImmutableArray() },
            EventRandom = (defaults.EventRandom ?? NativeEventRandomState.FromColdProcess()) with { DrawPoints = new NativeDrawPointMemory(block.AsSpan(Event + 116, 64).ToArray().ToImmutableArray(), EW(180)) },
            FieldFade = fade with { Saved = savedFade },
            ExamTimer = timer,
            Playtime = new NativePlaytimeState(D(3200), 0, 0),
            ShopHistory = defaults.ShopHistory is { } shops ? shops with { Bytes = block.AsSpan(Main + 2304, 400).ToArray().ToImmutableArray() } : null,
            WeaponRecipes = defaults.WeaponRecipes is { } recipes ? recipes with { Bits = D(2728), ObtainedWeaponsBits = 0, MagazineRecipeBits = 0 } : null,
            ShotAvailability = defaults.ShotAvailability is { } shot ? shot with { Flags770 = B(2760) } : null,
            LimitProgress = defaults.LimitProgress is { } limits ? limits with { BlueMagicFlags = W(2756), DuelFlags = W(2758), SpecialMagicFlags = B(2761), AngeloFlags = B(2762), PetPalsFlags = B(2763), TrainingSelection = B(2747), TrainingCounters = block.AsSpan(Main + 2764, 8).ToArray().ToImmutableArray(), Options978 = W(3280) } : null,
            PocketStation = defaults.PocketStation is { } pocket ? pocket with { Raw = block.AsSpan(Main + 4880, 64).ToArray().ToImmutableArray(), ChocoboName = block.AsSpan(444, 12).ToArray().ToImmutableArray() } : null,
            KnownMagic = defaults.KnownMagic is { } magic ? magic with { Words = Enumerable.Range(0, 2).Select(index => D(3252 + index * 4)).ToImmutableArray() } : null,
            ScannedModels = defaults.ScannedModels is null ? null : ReadScanHistory(block, relocatedScanHistory),
            SavedBattleFlags = defaults.SavedBattleFlags is { } flags ? flags with { Value = B(3282), KnownMask = null, FieldWrite = null, WitchFieldWrite = null } : null,
            BattleStatistics = new NativeBattleStatistics(D(3212), W(3216), W(3218)),
            FullBattlePlaythrough = true,
            RandomEncounters = new RandomEncounterSessionState(true, NativeRandomEncounterState.FromColdProcess() with { FieldIndex = B(3339), FieldOffset = B(3340) }, null),
            BattleVariables = new NativeBattleVariableState(Enumerable.Range(0, 8).Select(index => D(3220 + index * 4)).ToImmutableArray()),
            GlobalRandom = new NativeGlobalRandomState(D(4876)),
            SavedWorld = ReadWorldExact(block, defaults.SavedWorld ?? NativeSavedWorldState.CreateNewGame(), module == 2),
            WorldArrival = module == 2 ? new WorldTransition(62, block[World + 105], -1) : null
        };
        if (module == 2 && result.SavedWorld?.FootReturn is { } footReturn)
        {
            result = result with { WorldArrival = new WorldTransition(62, footReturn.EntityType105, -1) };
        }
        IReadOnlyList<NativeEventMemoryRegion> rootRegions = NativeEventMemoryOwnership.RootRegions(result);
        IReadOnlyList<NativeEventMemoryRegion> sceneRegions = NativeEventMemoryOwnership.SceneRegions((NativeEventSceneMemoryOwners)((1 << 13) - 1));
        Dictionary<int, NativeMemoryValue> cells = [];
        for (int address = 0; address < 1536; address++)
        {
            if (address is >= 1024 and < 1408 || (relocatedScanHistory && address is >= RelocatedScanHistoryOffset and < RelocatedScanHistoryEnd) || rootRegions.Any(region => region.Contains(address, 1)) || sceneRegions.Any(region => region.Contains(address, 1)))
            {
                continue;
            }
            cells[address] = new NativeMemoryValue(1, NativeScalarValue.Exact(E(address)));
        }
        result = result with { EventMemory = new NativeEventMemory(NativeEventMemory.CurrentVersion, cells) };
        _ = new GameSession(result);
        return result;
    }

    private static NativeCharacterVitals ReadCharacters(byte[] block, NativeCharacterVitals defaults, NativeGuardianForceLearnedBank[]? translatedLearned)
    {
        NativeCharacterVital[] characters = new NativeCharacterVital[8];
        for (int index = 0; index < characters.Length; index++)
        {
            int start = Main + 1088 + index * 152;
            ReadOnlySpan<byte> row = block.AsSpan(start, 152);
            ushort hp = ReadWord(block, start);
            NativeCharacterJunction junction = new(ReadWord(block, start + 88), ReadDWord(block, start + 80), ReadDWord(block, start + 84), row.Slice(92, 20).ToArray());
            NativeMagicStock[] inventory = Enumerable.Range(0, 32).Select(slot => new NativeMagicStock(block[start + 16 + slot * 2], block[start + 17 + slot * 2])).ToArray();
            characters[index] = new NativeCharacterVital(row[8], new NativeHpWord(hp, hp), ReadWord(block, start + 150), junction, ReadDWord(block, start + 4), ReadWord(block, start + 2), row[9], row.Slice(10, 6).ToArray(), inventory, ReadWord(block, start + 148), ReadWord(block, start + 144)) { NativeByte90 = row[90], DeathCount = ReadWord(block, start + 146), GuardianForceCompatibility = Enumerable.Range(0, 16).Select(gf => ReadWord(block, start + 112 + gf * 2)).ToArray() };
        }
        NativeGuardianForceVital[] guardianForces = new NativeGuardianForceVital[16];
        for (int index = 0; index < guardianForces.Length; index++)
        {
            int start = Main + index * 68;
            ReadOnlySpan<byte> row = block.AsSpan(start, 68);
            NativeGuardianForceLearnedBank learned = translatedLearned?[index] ?? new NativeGuardianForceLearnedBank(BinaryPrimitives.ReadUInt64LittleEndian(row[20..]), BinaryPrimitives.ReadUInt64LittleEndian(row[28..]));
            guardianForces[index] = new NativeGuardianForceVital(ReadDWord(block, start + 12), row[17], ReadWord(block, start + 18), learned, null, row.Slice(36, 21).ToArray().ToImmutableArray(), row[64], (uint)(row[65] | row[66] << 8 | row[67] << 16)) { NativeOpaqueBytes = new(row[16], row[57], row[58], row[59]), KillCount = ReadWord(block, start + 60), DeathCount = ReadWord(block, start + 62) };
        }
        bool LearnedBonus(int ability)
        {
            return guardianForces.Any(gf => (gf.Flags & 1) != 0 && gf.HasLearnedAbility(ability));
        }
        bool hpBonus = LearnedBonus(65);
        bool[] statBonus = [LearnedBonus(66), LearnedBonus(67), LearnedBonus(68), LearnedBonus(69), false, false];
        for (int index = 0; index < characters.Length; index++)
        {
            NativeCharacterVital character = characters[index];
            characters[index] = character.WithBonusSources(NativeStatBonusSources.FromLegacy(character.HitPointBonus, character.StatBonuses, hpBonus, statBonus));
        }
        NativeCharacterVitals vitals = defaults with { LevelBasedStatBonuses = false, Records = characters, GuardianForces = guardianForces, CombatParty = block.AsSpan(Main + 2724, 3).ToArray(), DreamWeapons = block.AsSpan(Main + 2744, 3).ToArray(), DreamEnabled = (block[Main + 3282] & 1) != 0, JunctionPartyBackup = block.AsSpan(Event + 188, 6).ToArray() };
        return vitals.InitializeOriginalPartyPassives().RebuildParty();
    }

    private static ushort ReadWord(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset));
    private static uint ReadDWord(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
    private static void WriteWord(byte[] bytes, int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), value);
    private static void WriteDWord(byte[] bytes, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
}
