using Albeoris.Games.FF8.FlArchives;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Albeoris.Games.FF8.Imaging.Map;
using Albeoris.Games.FF8.Imaging.Mim;
using Albeoris.Games.FF8.Msd;
using Albeoris.Games.FF8.TextEncoding;
using Memoria.FF8.Runtime;
using System.Collections.Immutable;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

/// <summary>Reads selected original assets without modifying or extracting the installed game.</summary>
public sealed partial class GameAssets : IDisposable
{
    private readonly IGameArchiveSource archiveSource;
    private readonly IResourceSource? ownedSource;
    private readonly string[] fieldNames;
    private readonly Dictionary<int, FieldSoundEffectTable?> fieldSoundEffects = [];
    private readonly IAssetOverrideSource? overrides;
    private readonly IModelOverrideSource? modelOverrides;
    private readonly ResourceService resources;
    private readonly IMusicCueResolver musicCueResolver;
    private readonly AssetTextureScope textureScope;
    private NativeVibrationBank? nativeVibrationBank;
    private readonly VibrationProfileResource vibrationProfiles;
    private NativeShopDefinitions? nativeShopDefinitions;
    private NativeWeaponShopDefinitions? nativeWeaponShopDefinitions;
    private NativeDrawPointCatalog? nativeDrawPointCatalog;
    private long nativeDrawPointGeneration = -1;
    private (long Generation, NativeEquipmentStatBonuses? Policy) equipmentStatPolicy = (-1, null);
    private (long Generation, NativeElementalDefenseTable? Policy) elementalDefensePolicy = (-1, null);
    private (long Generation, BattleFormulaRules? Rules, ImmutableDictionary<int, byte>? Items) combatStatPolicy = (-1, null, null);
    private (long Generation, NativeDevourRules? Policy) devourPolicy = (-1, null);
    private NativeEncounterTables? nativeEncounterTables;

    public GameAssets(string gameDirectory, IAssetOverrideSource? overrides = null, ResourceService? resources = null, IMusicCueResolver? musicCueResolver = null, IModelOverrideSource? modelOverrides = null)
    {
        this.musicCueResolver = musicCueResolver ?? new ClassicMusicCueResolver();
        this.overrides = overrides;
        this.modelOverrides = modelOverrides;
        GameDirectory = Path.GetFullPath(gameDirectory);
        if (resources is null)
        {
            ownedSource = GameDataSourceFactory.Open(GameDirectory);
            resources = new ResourceService(ownedSource);
        }
        this.resources = resources;
        vibrationProfiles = new VibrationProfileResource(resources);
        textureScope = new AssetTextureScope(resources);
        archiveSource = resources.GetSource<IGameArchiveSource>() ?? throw new NotSupportedException("The game resource source does not support archive enumeration.");
        try
        {
            fieldNames = System.Text.Encoding.ASCII.GetString(Read("field/mapdata", "maplist")).Replace("\r", "").Split('\n');
        }
        catch
        {
            ownedSource?.Dispose();
            throw;
        }
    }

    public string GameDirectory { get; }
    public ResourceService Resources => resources;
    public MusicCueResource ResolveMusicCue(MusicCue cue)
    {
        MusicCueResource resource = musicCueResolver.Resolve(cue);
        resource.Validate();
        if (resource.Cue != cue)
        {
            throw new InvalidDataException("The music resource resolver returned a different logical cue.");
        }
        return resource;
    }
    public string? NativeExecutableHash => resources.GetSource<IGameRuntimeSource>()?.NativeExecutableHash;
    public NativeEncounterTables ReadNativeEncounterTables() => nativeEncounterTables ??= NativeEncounterTables.Read(ReadNativeMemory());
    public NativeDrawPointCatalog ReadNativeDrawPointCatalog()
    {
        long generation = resources.Generation;
        if (nativeDrawPointCatalog is not null && nativeDrawPointGeneration == generation)
        {
            return nativeDrawPointCatalog;
        }
        NativeDrawPointCatalog selected = NativeDrawPointCatalogReader.Read(resources);
        nativeDrawPointCatalog = selected;
        nativeDrawPointGeneration = generation;
        return selected;
    }
    public NativeVibrationBank ReadNativeVibrationBank() => nativeVibrationBank ??= NativeVibrationBankReader.ReadTable(ReadResource(new ResourceKey("tables/vibration")), NativeExecutableHash);
    public static ResourceKey VibrationProfilesKey => VibrationProfileResource.Key;
    public VibrationProfileCatalog ReadVibrationProfiles() => vibrationProfiles.Read();
    public NativeShakeTables ReadNativeShakeTables()
    {
        return new NativeShakeTables(ReadResource(new ResourceKey("tables/field-random")), ReadResource(new ResourceKey("tables/cosine")));
    }
    public static ResourceKey GuardianForceRecoveryKey { get; } = new("gameplay/gf-field-recovery");
    public static ResourceKey StatJunctionLevelCapKey { get; } = new("gameplay/stat-junction-level-cap");
    public static ResourceKey JunctionFullStockKey { get; } = new("gameplay/junction-full-stock");
    public static ResourceKey FieldMagicRequirementKey { get; } = new("gameplay/field-magic-requirement");
    public static ResourceKey StatusDisplayPolicyKey { get; } = new("gameplay/status-display-policy");
    public static ResourceKey LevelUpBonusSuppressionKey { get; } = new("gameplay/level-up-bonus-suppression");
    public static ResourceKey EquipmentStatBonusesKey { get; } = new("gameplay/equipment-stat-bonuses");
    public static ResourceKey FieldRevivalDivisorsKey { get; } = new("gameplay/field-revival-divisors");
    public static ResourceKey HealingStatKey { get; } = new("gameplay/healing-stat");
    public static ResourceKey ElementalDefenseKey { get; } = new("gameplay/elemental-defense");
    public static ResourceKey DevourRulesKey { get; } = new("gameplay/devour");

    public NativeDevourRules? ReadNativeDevourRules()
    {
        long generation = resources.Generation;
        if (devourPolicy.Generation != generation)
        {
            NativeDevourRules? selected = resources.ReadOptionalEncoded(DevourRulesKey) is { } bytes
                ? System.Text.Json.JsonSerializer.Deserialize<NativeDevourRules>(bytes) ?? throw new InvalidDataException("The selected Devour rules are invalid.")
                : null;
            selected?.Validate();
            devourPolicy = (generation, selected);
        }
        return devourPolicy.Policy;
    }

    public NativeStatDefinitions SelectStatPolicies(NativeStatDefinitions definitions)
    {
        byte statusDisplay = ReadStatusDisplayPolicy();
        long generation = resources.Generation;
        if (equipmentStatPolicy.Generation != generation)
        {
            NativeEquipmentStatBonuses? equipment = resources.ReadOptionalEncoded(EquipmentStatBonusesKey) is { } equipmentBytes
                ? System.Text.Json.JsonSerializer.Deserialize<NativeEquipmentStatBonuses>(equipmentBytes) ?? throw new InvalidDataException("The selected equipment stat policy is invalid.")
                : null;
            equipment?.Validate();
            equipmentStatPolicy = (generation, equipment);
        }
        if (elementalDefensePolicy.Generation != generation)
        {
            NativeElementalDefenseTable? elemental = resources.ReadOptionalEncoded(ElementalDefenseKey) is { } elementalBytes
                ? System.Text.Json.JsonSerializer.Deserialize<NativeElementalDefenseTable>(elementalBytes) ?? throw new InvalidDataException("The selected elemental defense policy is invalid.")
                : null;
            elemental?.Validate();
            elementalDefensePolicy = (generation, elemental);
        }
        (int magicRevivalDivisor, int itemRevivalDivisor) = resources.ReadOptionalEncoded(FieldRevivalDivisorsKey) switch
        {
            null => (8, 8),
            [>= 1 and <= 16, >= 1 and <= 16] and var bytes => (bytes[0], bytes[1]),
            _ => throw new InvalidDataException("The selected field revival HP divisors are invalid.")
        };
        NativeHealingStatRule? healingStat = resources.ReadOptionalEncoded(HealingStatKey) is { } healingBytes
            ? System.Text.Json.JsonSerializer.Deserialize<NativeHealingStatRule>(healingBytes) ?? throw new InvalidDataException("The selected healing statistic policy is invalid.")
            : null;
        healingStat?.Validate();
        (bool rest, bool walking) = resources.ReadOptionalEncoded(GuardianForceRecoveryKey) switch
        {
            null => (true, true),
            [<= 1, <= 1] and var flags => (flags[0] != 0, flags[1] != 0),
            _ => throw new InvalidDataException("Guardian Force field recovery requires two boolean values.")
        };
        if (combatStatPolicy.Generation != generation)
        {
            BattleFormulaRules? rules = CombatFormulaResources.ReadRules(resources);
            ImmutableDictionary<int, byte>? items = rules?.Revival?.Items == true ? BattleActionKernelReader.ReadRevivalItems(Read("main", "kernel.bin")) : null;
            combatStatPolicy = (generation, rules, items);
        }
        return definitions with
        {
            EvasionRule = combatStatPolicy.Rules?.Evasion,
            Revival = combatStatPolicy.Rules?.Revival,
            RevivalItems = combatStatPolicy.Items,
            SuppressGuardianRestRecovery = !rest,
            SuppressGuardianWalkingRecovery = !walking,
            FieldMagicRevivalDivisor = magicRevivalDivisor,
            FieldItemRevivalDivisor = itemRevivalDivisor,
            HealingStat = healingStat,
            EquipmentStatBonuses = equipmentStatPolicy.Policy,
            ElementalDefense = elementalDefensePolicy.Policy,
            JunctionFullStockAt = ReadJunctionFullStockThreshold(),
            CapStatJunctionStockAtLevel = resources.ReadOptionalEncoded(StatJunctionLevelCapKey) switch
            {
                null => false,
                [1] => true,
                _ => throw new InvalidDataException("The selected stat junction level cap is invalid.")
            },
            RequireFieldMagicForSpell = resources.ReadOptionalEncoded(FieldMagicRequirementKey) switch
            {
                null => false,
                [1] => true,
                _ => throw new InvalidDataException("The selected field Magic requirement is invalid.")
            },
            InclusiveLowHitPointThreshold = (statusDisplay & 1) != 0,
            HideCurseInJunctionDefense = (statusDisplay & 2) != 0,
            SuppressedLevelUpBonusFlags = resources.ReadOptionalEncoded(LevelUpBonusSuppressionKey) switch
            {
                null => 0u,
                [<= 31] and var bytes => (uint)bytes[0] << 7,
                _ => throw new InvalidDataException("The selected level-up ability bonus policy is invalid.")
            }
        };
    }

    private byte ReadStatusDisplayPolicy()
    {
        return resources.ReadOptionalEncoded(StatusDisplayPolicyKey) switch
        {
            null => 0,
            [<= 7] and var bytes => bytes[0],
            _ => throw new InvalidDataException("The selected status display policy is invalid.")
        };
    }

    public int? ReadJunctionFullStockThreshold()
    {
        return resources.ReadOptionalEncoded(JunctionFullStockKey) switch
        {
            null => null,
            [>= 1 and <= 100] and var bytes => bytes[0],
            _ => throw new InvalidDataException("The selected junction full-stock threshold must be between 1 and 100.")
        };
    }

    public NativeCharacterVitals ReadNewGameCharacterVitals()
    {
        if (NativeRuntimeProfile is null)
        {
            throw UnsupportedRuntime("Native character initialization requires the proved installed executable.");
        }
        NativeCharacterVitals vitals = NativeCharacterInitialization.Read(Read("main", "init.out"), Read("main", "kernel.bin"), NativeGuardianForceAbilityResource.Read(resources));
        return vitals with { Definitions = SelectStatPolicies(vitals.Definitions), SpellIdentities = NativeStockIdentityResources.Read(resources)?.Spells };
    }

    public NativeBattleExperienceDefinition ReadNativeBattleExperienceDefinition()
    {
        if (NativeRuntimeProfile is not { IsVerified: true })
        {
            throw UnsupportedRuntime("Battle experience requires the authenticated original executable.");
        }
        return NativeBattleExperienceDefinitionReader.Read(Read("main", "kernel.bin"));
    }
    public NativeEconomy ReadNewGameEconomy()
    {
        if (NativeRuntimeProfile is not { IsVerified: true })
        {
            throw UnsupportedRuntime("Native economy initialization requires the authenticated original executable.");
        }
        return NativeEconomyInitialization.Read(Read("main", "init.out"), Read("main", "kernel.bin")) with { ItemIdentities = NativeStockIdentityResources.Read(resources)?.Items };
    }

    public NativeShopHistory ReadNewGameShopHistory()
    {
        if (NativeRuntimeProfile is not { IsVerified: true })
        {
            throw UnsupportedRuntime("Native shop initialization requires the authenticated original executable.");
        }
        return NativeShopDefinitionReader.ReadNewGameHistory(Read("main", "init.out"));
    }

    public NativeShopDefinitions ReadNativeShopDefinitions()
    {
        if (nativeShopDefinitions is not null)
        {
            return nativeShopDefinitions;
        }
        return nativeShopDefinitions = NativeShopDefinitionReader.Read(ReadNativeMemory(), Read("menu", "shop.bin"), Read("menu", "price.bin"), Read("main", "kernel.bin"), resources.TextLanguage(new("main/kernel.bin")));
    }

    public NativeWeaponRecipes ReadNewGameWeaponRecipes()
    {
        if (NativeRuntimeProfile is not { IsVerified: true })
        {
            throw UnsupportedRuntime("Native known-weapon initialization requires the authenticated original executable.");
        }
        return NativeWeaponShopDefinitionReader.ReadNewGameRecipes(Read("main", "init.out"));
    }

    public NativeWeaponShopDefinitions ReadNativeWeaponShopDefinitions()
    {
        if (nativeWeaponShopDefinitions is not null)
        {
            return nativeWeaponShopDefinitions;
        }
        return nativeWeaponShopDefinitions = NativeWeaponShopDefinitionReader.Read(ReadNativeMemory(), Read("main", "kernel.bin"), Read("menu", "mwepon.bin"), Read("menu", "mwepon.msg"), resources.TextLanguage(new("main/kernel.bin")), Read("menu", "mitem.bin"));
    }

    public NativeShotAvailabilityState ReadNewGameShotAvailability()
    {
        if (NativeRuntimeProfile is not { IsVerified: true })
        {
            throw UnsupportedRuntime("Native shot availability initialization requires the authenticated original executable.");
        }
        return NativeShotAvailabilityInitialization.Read(Read("main", "init.out"), Read("main", "kernel.bin"));
    }

    public NativeLimitProgress ReadNewGameLimitProgress()
    {
        if (NativeRuntimeProfile is not { IsVerified: true })
        {
            throw UnsupportedRuntime("Native Limit initialization requires the authenticated original executable.");
        }
        return NativeLimitProgressInitialization.Read(Read("main", "init.out"));
    }

    public NativePocketStationState ReadNewGamePocketStation()
    {
        if (NativeRuntimeProfile is not { IsVerified: true })
        {
            throw UnsupportedRuntime("PocketStation initialization requires the authenticated original executable.");
        }
        return NativePocketStationInitialization.Read(Read("main", "init.out"));
    }

    public NativeSavedBattleFlags ReadNewGameSavedBattleFlags()
    {
        if (NativeRuntimeProfile is not { IsVerified: true })
        {
            throw UnsupportedRuntime("Saved battle flag initialization requires the authenticated original executable.");
        }
        //56D9F0/47E410 clear1CFDC58..1CFEFF8.56DA10's init.out payload ends1CFE7A4, before BYTE1CFE97A.
        return new NativeSavedBattleFlags(NativeInputConfiguration.OriginalInitHash, 0);
    }
    public NativeInputConfiguration ReadNewGameInputConfiguration()
    {
        if (NativeRuntimeProfile is not { IsVerified: true })
        {
            throw UnsupportedRuntime("Native input initialization requires the authenticated original executable.");
        }
        return NativeInputInitialization.Read(Read("main", "init.out"));
    }
    public NativeSalaryTable ReadNativeSalaryTable()
    {
        if (NativeRuntimeProfile is not { IsVerified: true })
        {
            throw UnsupportedRuntime("Salary lookup requires the authenticated original executable.");
        }
        return resources.ReadOptionalEncoded(NativeTableResources.Salary) is { } selected ? ReadSalaryTable(NativeExecutableHash!, selected)
            : resources.GetSource<IGameTableOverrideSource>()?.TableOverrides?.Salary ?? ReadSalaryTable(NativeExecutableHash!, ReadNativeMemory().Read(0xB8E474, 64));
    }

    internal static NativeSalaryTable ReadSalaryTable(string sourceHash, ReadOnlySpan<byte> raw)
    {
        ushort[] entries = new ushort[32];
        for (int index = 0; index < entries.Length; index++)
        {
            entries[index] = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(raw[(index * 2)..]);
        }
        NativeSalaryTable table = new(sourceHash, System.Collections.Immutable.ImmutableArray.CreateRange(entries));
        table.Validate();
        return table;
    }
    public NativeFieldRuntimeProfile? NativeRuntimeProfile => resources.GetSource<IGameRuntimeSource>()?.NativeRuntimeProfile;

    public NativeCharacterAppearance ReadNewGameCharacterAppearance()
    {
        if (NativeRuntimeProfile is null)
        {
            throw UnsupportedRuntime("Native appearance initialization requires the proved installed executable.");
        }
        return NativeAppearanceInitialization.Read(Read("main", "init.out"));
    }

    private DecodedField DecodeFieldSource(int fieldId, bool loadModels = true, CancellationToken cancellationToken = default)
    {
        string name = RequireFieldResourceName(fieldId);
        string archivePath = $"field/{name}";
        byte[] mapBytes = Read(archivePath, name + ".map");
        byte[] mimBytes = Read(archivePath, name + ".mim");
        MapFile map = MapFile.Read(mapBytes);
        MimFile mim = MimFile.Read(mimBytes);
        BackgroundTile[] tiles = new BackgroundTile[map.Tiles.Count];
        ResourceKey backgroundOwner = new($"field/{name}/{name}.mim");
        IReadOnlyList<TextureSourceAddress> atlas = FieldBackgroundTileDecoder.AtlasAddresses(backgroundOwner, map.Tiles);
        DecodedBackgroundTexture[] backgroundTextures = new DecodedBackgroundTexture[tiles.Length];
        for (int index = 0; index < tiles.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MapTile tile = map.Tiles[index];
            tiles[index] = new BackgroundTile(tile.X, tile.Y, unchecked((ushort)tile.Z), tile.Parameter, tile.State, tile.PackedLayer >> 1, tile.BlendMode, ((tile.PackedTexture >> 5) & 3) != 0, (tile.PackedTexture & 0x10) != 0, FieldBackgroundTileDecoder.Decode(mim, tile)) { PackedPalette = tile.PackedPalette, NativeTexturePage = (ushort)(tile.PackedTexture | tile.Unknown << 8), IndexedSource = FieldBackgroundTileDecoder.IndexedSource(mim, tile) };
            backgroundTextures[index] = new(new TextureKey(backgroundOwner, $"tile/{index}", tile.PaletteId), FieldBackgroundTileDecoder.SourceRegion(tile), FieldBackgroundTileDecoder.Address(backgroundOwner, tile, mim) with { FieldPaletteSlot = -1 }, atlas[index]);
        }
        byte[] one = loadModels ? Read(archivePath, "chara.one") : [];
        List<NativeFieldOneModelEntry> nativeDirectory = [];
        Dictionary<string, NativeFieldModelSource> nativeMain = [];
        byte[] ReadRegistrationMain(string model)
        {
            byte[] bytes = ReadMainCharacter(model);
            nativeMain.TryAdd(model, new($"field/main_chr/{model}.mch", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), bytes.ToImmutableArray()));
            return bytes;
        }
        IReadOnlyList<FieldModel> models = loadModels ? resources.GetSource<IFieldModelSource>()?.ReadModels(new ResourceKey($"field/{name}/chara.one"), one, ReadRegistrationMain, nativeDirectory.Add) ?? FieldModelReader.Read(one, ReadRegistrationMain, nativeDirectory.Add) : [];
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<FieldCamera> cameras = FieldCamera.ReadAll(Read(archivePath, name + ".ca"));
        byte[] information = Read(archivePath, name + ".inf");
        byte[] walkmesh = Read(archivePath, name + ".id");
        byte[] program = Read(archivePath, name + ".jsm");
        byte[] messages = Read(archivePath, name + ".msd");
        byte[] encounterRates = Read(archivePath, name + ".rat");
        byte[] encounterTable = Read(archivePath, name + ".mrt");
        byte[]? movieMask = information.Length == 676 && information[14] == 1 ? Read(archivePath, name + ".msk") : null;
        string[] fieldMessages = MsdFile.Read(messages, NativeTextEncoding.CreateField(resources.TextLanguage(new($"field/{name}/{name}.msd")), name)).Texts.ToArray();
        FieldScriptResources? scriptResources = ReadFieldScriptResources(name, program, messages);
        scriptResources?.Apply(fieldMessages);
        FieldAssets result = new(fieldId, name, program, fieldMessages, tiles, cameras[0], FieldWalkmesh.Read(walkmesh), models) { Cameras = cameras, Information = information.Length == 676 ? FieldInformation.Read(information) : null, WalkmeshHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(walkmesh)), NativeExecutableHash = NativeExecutableHash, ScriptBindings = scriptResources?.Bindings, ScriptActors = scriptResources?.Actors ?? [] };
        if (loadModels && NativeRuntimeProfile is { IsVerified: true } registrationProfile && nativeDirectory.Count == models.Count)
        {
            byte[] ReadLayoutMember(string member) => member[name.Length..] switch
            {
                ".map" => mapBytes,
                ".inf" => information,
                ".id" => walkmesh,
                ".msd" => messages,
                ".rat" => encounterRates,
                ".mrt" => encounterTable,
                ".msk" when movieMask is not null => movieMask,
                _ => Read(archivePath, member)
            };
            int prefix = ReadNativeFieldAllocationPrefix(name, ReadLayoutMember);
            NativeFieldRegistrationLoaderInputs loader = ReadNativeFieldRegistrationInputs(fieldId, information, program, ReadOptionalFieldColors(() => Read(archivePath, name + ".pcb")), prefix);
            result = result with { NativeRegistration = new(fieldId, name, registrationProfile.ExecutableHash, loader.Program.Sha256, new($"field/{name}/chara.one", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(one)), one.ToImmutableArray()), nativeDirectory.ToImmutableArray(), nativeMain.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).ToImmutableArray()) { Loader = loader } };
        }
        result = result with { RandomEncounters = NativeEncounterTables.ReadField(encounterRates, encounterTable) };
        if (movieMask is not null)
        {
            //471010 admits MSK only through the original INF byte14, independently of the selected CA camera.
            result = result with { MovieMask = FieldMovieMask.Read(movieMask) };
        }
        return new(result, backgroundTextures);
    }

    private FieldAssets BindFieldTextures(DecodedField decoded, AssetTextureScope textures, CancellationToken cancellationToken = default)
    {
        FieldAssets field = decoded.Field;
        BackgroundTile[] background = new BackgroundTile[field.Background.Count];
        for (int index = 0; index < background.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BackgroundTile tile = field.Background[index];
            DecodedBackgroundTexture source = decoded.BackgroundTextures[index];
            background[index] = tile with { Texture = textures.Register(source.Key, tile.Image, "classic-field-tile", source.Region, nativeAlias: source.Alias, nativeSheet: source.Atlas) };
        }
        FieldModel[] models = new FieldModel[field.Models.Count];
        for (int index = 0; index < models.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            models[index] = RegisterFieldModelTextures(textures, field.Name, index, field.Models[index]);
        }
        return field with { Background = background, Models = models };
    }

    private FieldAssets ApplyModelOverrides(FieldAssets original)
    {
        if (modelOverrides is null)
        {
            return original;
        }
        return original with { Models = original.Models.Select((model, index) => modelOverrides.Apply($"field/{original.Name}/{index}", model)).ToArray() };
    }

    public string GetMoviePath(int index, int disk = 1)
    {
        string stem = $"disc{disk - 1:00}_{index:00}";
        IGameFileSource files = resources.GetSource<IGameFileSource>() ?? throw new NotImplementedException("The resource source has no movie file capability.");
        foreach (string suffix in new[] { "h.avi", ".bik", ".avi", "h.bik" })
        {
            try
            {
                string resolved = files.ResolveFile("movies/" + stem + suffix);
                if (File.Exists(resolved))
                {
                    return resolved;
                }
            }
            catch (FileNotFoundException)
            {
            }
            catch (DirectoryNotFoundException)
            {
            }
        }
        throw new FileNotFoundException($"Movie {stem} is absent from the game resource source.");
    }

    public FieldSoundEffectTable LoadFieldSoundEffects(int fieldId)
    {
        return LoadOptionalFieldSoundEffects(fieldId, out string memberName) ?? throw new FileNotFoundException($"Original field sound table {memberName} is unavailable.");
    }

    public FieldSoundEffectTable? LoadOptionalFieldSoundEffects(int fieldId, out string memberName)
    {
        if ((uint)fieldId >= fieldNames.Length || string.IsNullOrWhiteSpace(fieldNames[fieldId]))
        {
            throw new ArgumentOutOfRangeException(nameof(fieldId));
        }
        string name = fieldNames[fieldId];
        memberName = name + ".sfx";
        if (!fieldSoundEffects.TryGetValue(fieldId, out FieldSoundEffectTable? table))
        {
            try
            {
                table = FieldSoundEffectTable.Read(memberName, Read($"field/{name}", memberName));
            }
            catch (FileNotFoundException)
            {
                table = null;
            }
            fieldSoundEffects.Add(fieldId, table);
        }
        return table;
    }

    private byte[] ReadMainCharacter(string name)
    {
        return Read("field/main_chr", name + ".mch");
    }

    public byte[] ReadResource(ResourceKey key) => resources.Read(key);

    public byte[] ReadNativeExecutable() => GameDataResources.ReadNativeExecutable(resources);

    public IFlArchive OpenResourceArchive(string family) => archiveSource.OpenArchive(family);

    private Exception UnsupportedRuntime(string message)
    {
        _ = GameDataResources.RequireNativeRuntimeProfile(resources);
        return new NotSupportedException(message);
    }

    private IFlArchive OpenArchive(string family) => new NamedArchive(family, archiveSource.OpenArchive(family));

    private byte[] Read(IFlArchive archive, string basename) => Read(archive, basename, out _);

    private byte[] Read(IFlArchive archive, string basename, out string? provenance) => Read(archive, basename, out provenance, out _);

    private byte[] Read(IFlArchive archive, string basename, out string? provenance, out bool usedReplacement)
    {
        NamedArchive named = (NamedArchive)archive;
        IFlArchiveEntry? entry = overrides is null ? null : GameArchiveCache.FindEntry(named, basename);
        return ReadMember(named.Path, basename, entry?.RelativePath, out provenance, out usedReplacement);
    }

    private sealed class NamedArchive(string path, IFlArchive archive) : IFlArchive
    {
        public string Path { get; } = path;
        public IReadOnlyList<IFlArchiveEntry> Entries => archive.Entries;
        public IFlArchiveEntry AddEntry(string relativePath) => archive.AddEntry(relativePath);
        public void RemoveEntry(string relativePath) => archive.RemoveEntry(relativePath);
        public void Flush() => archive.Flush();
        public void Dispose() => archive.Dispose();
        public ValueTask DisposeAsync() => archive.DisposeAsync();
    }


    private byte[] Read(string archivePath, string basename) => Read(archivePath, basename, out _);

    private byte[] Read(string archivePath, string basename, out string? provenance)
    {
        string? path = overrides is null ? null : FindOriginalMemberPath(archivePath, basename);
        return ReadMember(archivePath, basename, path, out provenance, out _);
    }

    private byte[] ReadMember(string archivePath, string basename, string? originalPath, out string? provenance, out bool usedReplacement)
    {
        if (originalPath is not null && overrides?.TryRead(originalPath.Replace('\\', '/').TrimStart('/'), out byte[]? content) == true)
        {
            provenance = "explicit asset override";
            usedReplacement = true;
            return content;
        }
        return resources.Read(new ResourceKey(archivePath + "/" + basename), out provenance, out usedReplacement);
    }

    private string? FindOriginalMemberPath(string archivePath, string basename)
    {
        if (archiveSource is IGameArchiveMetadata metadata)
        {
            return metadata.FindMemberPath(archivePath, basename);
        }
        if (!archivePath.Contains('/'))
        {
            using IFlArchive archive = OpenArchive(archivePath);
            return GameArchiveCache.FindEntry(archive, basename)?.RelativePath;
        }
        string listing = FlArchive.PathEncoding.GetString(Read(archivePath[..archivePath.LastIndexOf('/')], archivePath[(archivePath.LastIndexOf('/') + 1)..] + ".fl"));
        string? path = listing.Replace("\r", string.Empty).Split('\n').SingleOrDefault(path => ActorInfoBasename(path).Equals(basename, StringComparison.OrdinalIgnoreCase));
        return path is not null && path.StartsWith(FlArchive.InternalPathPrefix, StringComparison.OrdinalIgnoreCase) ? path[FlArchive.InternalPathPrefix.Length..] : path;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        battleEffectBindingCache?.Dispose();
        disposed = true;
        ClearFieldCache();
        textureScope.Dispose();
        ownedSource?.Dispose();
    }
}
