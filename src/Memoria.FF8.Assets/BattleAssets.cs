using Albeoris.Games.FF8.TextEncoding;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;
using Memoria.FF8.Assets.Remastered;

namespace Memoria.FF8.Assets;

/// <summary>Original battle.fs resource ownership, scene.out formations and cached DAT/X models.</summary>
public sealed partial class BattleAssets : IDisposable
{
    private readonly IFlArchive archive;
    private readonly IResourceSource? ownedSource;
    private readonly Dictionary<string, IFlArchiveEntry> entries;
    private readonly Dictionary<string, BattleModel> models = new(StringComparer.OrdinalIgnoreCase);
    private readonly BattleResourceResidency<BattleStage> stages;
    private readonly BattleResourceResidency<BattleModel> enemyModels;
    private readonly Dictionary<string, byte[]> resourceBytes = new(StringComparer.OrdinalIgnoreCase);
    private readonly object modelResourceGate = new();
    private bool modelResourcesDisposed;
    private readonly byte[] encounters;
    private readonly BattlePlayerStatReader playerStats;
    private readonly Albeoris.Games.FF8.KernelBin.KernelData battleKernel;
    private readonly ResourceService resources;
    private readonly AssetTextureScope textureScope;
    private readonly IModelOverrideSource? modelOverrides;
    private NativeBattleEffectTextureSource? effectTextureSource;

    public INativeBattleEffectTextureSource EffectTextureSource => effectTextureSource ??= new(resources);
    internal NativeBattleEffectTextureSource CreateEncounterEffectTextureSource(object contentRetentionScope) => new(resources, contentRetentionScope);
    public long TextureGeneration => resources.Generation;

    public BattleAssets(string gameDirectory, ResourceService? resources = null, IModelOverrideSource? modelOverrides = null)
    {
        if (resources is null)
        {
            ownedSource = GameDataSourceFactory.Open(gameDirectory);
            resources = new ResourceService(ownedSource);
        }
        this.resources = resources;
        this.modelOverrides = modelOverrides;
        textureScope = new AssetTextureScope(resources);
        stages = new(LoadStageResource, stage => modelOverrides?.Apply($"battle/a0stg{stage.Id:000}.x", stage) ?? stage);
        enemyModels = new(LoadEnemyResource, model => modelOverrides?.Apply("battle/" + model.Name.ToLowerInvariant(), model) ?? model, retiredCapacity: 4);
        IFlArchive? openedArchive = null;
        try
        {
            IGameArchiveSource archiveSource = resources.GetSource<IGameArchiveSource>() ?? throw new NotSupportedException("The battle resource source does not support archive enumeration.");
            openedArchive = archiveSource.OpenArchive("battle");
            archive = openedArchive;
            entries = archive.Entries.ToDictionary(entry => entry.RelativePath.Replace('\\', '/').Split('/')[^1], StringComparer.OrdinalIgnoreCase);
            byte[] kernel = resources.Read(new ResourceKey("main/kernel.bin"));
            string kernelLanguage = resources.TextLanguage(new("main/kernel.bin"));
            WeaponDefinitions = BattleKernelReader.Weapons(kernel, kernelLanguage);
            byte[] initialContent = resources.Read(new ResourceKey("main/init.out"));
            NativeInitialData.Validate(initialContent);
            string GuardianName(int id)
            {
                ReadOnlySpan<byte> name = initialContent.AsSpan(id * 68, 12);
                int end = name.IndexOf((byte)0);
                return NativeTextEncoding.Create(resources.Source.Language).GetString(end < 0 ? name : name[..end]);
            }
            BattleActionCatalog actionCatalog = BattleActionKernelReader.ReadCatalogue(kernel, kernelLanguage, NativeActionFormulaResources.Read(resources), CombatFormulaResources.ReadExtensions(resources));
            ActionDefinitions = actionCatalog.Actions.Select(action => action.Ability == Memoria.FF8.Runtime.BattleAbility.GuardianForce ? action with { DisplayName = GuardianName(action.Id) } : action).ToArray();
            NativeActions = actionCatalog.NativeActions;
            NativePrimaryDamageLimit = NativeActionFormulaResources.ReadPrimaryDamageLimit(resources);
            FormulaRules = CombatFormulaResources.ReadRules(resources);
            NativeDamageStages = NativeActionFormulaResources.ReadDamageStages(resources);
            NativeDamagePreparation = NativeDamagePreparationResources.Read(resources);
            NativeWeaponDamage = NativeActionFormulaResources.ReadWeaponDamage(resources);
            NativeCommandVariants = NativeBattleCommandVariantResources.Read(resources);
            NativeKernelRecords = actionCatalog.Records;
            playerStats = new BattlePlayerStatReader(kernel);
            battleKernel = Albeoris.Games.FF8.KernelBin.KernelData.ReadFromArray(kernel, NativeTextEncoding.Create(kernelLanguage));
            encounters = Read("scene.out");
            if (encounters.Length != 1024 * 128)
            {
                throw new InvalidDataException("scene.out does not contain the original 1024 formations.");
            }
        }
        catch
        {
            try
            {
                openedArchive?.Dispose();
            }
            finally
            {
                ownedSource?.Dispose();
            }
            throw;
        }
    }

    public IReadOnlyList<BattleWeaponDefinition> WeaponDefinitions { get; }
    public IReadOnlyList<Memoria.FF8.Runtime.BattleActionDefinition> ActionDefinitions { get; }
    public IReadOnlyList<BattleNativeAction> NativeActions { get; }
    public IReadOnlyList<BattleNativeKernelRecord> NativeKernelRecords { get; }
    public int? NativePrimaryDamageLimit { get; }
    public BattleFormulaRules? FormulaRules { get; }
    public NativeBattleDamageStages? NativeDamageStages { get; }
    public NativeBattleDamagePreparation? NativeDamagePreparation { get; }
    public NativeBattleWeaponDamageRules? NativeWeaponDamage { get; }
    public NativeBattleCommandVariant[]? NativeCommandVariants { get; }
    public string?[] ReadNativeGlobalBattleMessages() => battleKernel.MiscTexts.ToArray();
    public BattlePlayerStats ReadPlayerStats(Memoria.FF8.Runtime.NativeCharacterVitals vitals, int row, int? weaponId = null) => playerStats.Read(vitals, row, weaponId);

    public Memoria.FF8.Runtime.BattleDrawSpell[] ReadEnemyDrawSpells(int modelId, int level)
    {
        byte[] bytes = Read($"c0m{modelId:000}.dat");
        int sections = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes);
        if (sections is not (2 or 11))
        {
            throw new NotSupportedException("Enemy Draw requires an original information section.");
        }
        int information = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(sections == 11 ? 28 : 4));
        if (information < 0 || information > bytes.Length - 284)
        {
            throw new InvalidDataException("Enemy Draw records exceed the original information section.");
        }
        // Native48C7A0/48FD20 read four BYTE spell/resistance pairs at info+260+8*levelBand.
        int band = EnemyLevelBand(bytes, information, level);
        List<Memoria.FF8.Runtime.BattleDrawSpell> spells = [];
        for (int slot = 0; slot < 4; slot++)
        {
            int offset = information + 260 + band * 8 + slot * 2;
            int id = bytes[offset];
            if (id is > 0 and < 64)
            {
                spells.Add(new Memoria.FF8.Runtime.BattleDrawSpell(id, bytes[offset + 1]));
            }
        }
        return spells.ToArray();
    }

    public int FormationCount => encounters.Length / 128;
    public string EncounterSourceHash => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(encounters));
    public string FormationSourceHash(int encounterId)
    {
        if ((uint)encounterId >= 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(encounterId));
        }
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(encounters.AsSpan(encounterId * 128, 128)));
    }
    public IReadOnlyList<int> EnemyModelIds => entries.Keys.Where(name => name.StartsWith("c0m", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)).Select(name => int.Parse(name.AsSpan(3, 3))).Order().ToArray();
    public IReadOnlyList<int> StageIds => entries.Keys.Where(name => name.StartsWith("a0stg", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".x", StringComparison.OrdinalIgnoreCase)).Select(name => int.Parse(name.AsSpan(5, 3))).Order().ToArray();
    public IReadOnlyList<int> PlayerCharacterIds => entries.Keys.Where(name => name.Length == 10 && name[0] == 'd' && name[2] == 'c').Select(name => Convert.ToInt32(name[1].ToString(), 16)).Distinct().Order().ToArray();
    public IReadOnlyList<int> WeaponModelIds(int characterId) => entries.Keys.Where(name => entries[name].Size > 0 && name.StartsWith($"d{characterId:X}w", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)).Select(name => int.Parse(name.AsSpan(3, 3))).Order().ToArray();
    public IReadOnlyList<string> PlayerModelNames(int characterId) => entries.Keys.Where(name => name.StartsWith($"d{characterId:X}c", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    public BattleEncounter LoadEncounter(int encounterId)
    {
        if ((uint)encounterId >= 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(encounterId));
        }
        return BattleFormationReader.Read(encounterId, encounters.AsSpan(encounterId * 128, 128));
    }

    public BattleStage LoadStage(int stageId)
    {
        lock (modelResourceGate)
        {
            ObjectDisposedException.ThrowIf(modelResourcesDisposed, this);
            return stages.LoadUnscoped(stageId);
        }
    }

    /// <summary>Acquires live arena materials; two retired arenas remain warm for nearby reentry.</summary>
    public BattleResourceLease<BattleStage> AcquireStage(int stageId)
    {
        lock (modelResourceGate)
        {
            ObjectDisposedException.ThrowIf(modelResourcesDisposed, this);
            return stages.Acquire(stageId, (read, release) => new BattleResourceLease<BattleStage>(() =>
            {
                lock (modelResourceGate)
                {
                    return read();
                }
            }, () =>
            {
                lock (modelResourceGate)
                {
                    release();
                }
            }));
        }
    }

    private (BattleStage Stage, IDisposable Ownership) LoadStageResource(int stageId)
    {
        string name = $"a0stg{stageId:000}.x";
        AssetTextureScope scope = new(resources);
        try
        {
            BattleStage stage = BattleResourceReader.ReadStage(stageId, Read(name));
            ResourceKey owner = new($"battle/{name}");
            stage = stage with { NativePages = RegisterStagePages(owner, stage, scope), Textures = RegisterBattleTextures(owner, stage.Textures, stage.TextureSourceAddresses, stage.TextureRegions, registrationScope: scope) };
            return (stage, new AssetOwnership(scope, () => resourceBytes.Remove(name)));
        }
        catch
        {
            scope.Dispose();
            resourceBytes.Remove(name);
            throw;
        }
    }

    private sealed class AssetOwnership(AssetTextureScope scope, Action releaseBytes) : IDisposable
    {
        public void Dispose()
        {
            scope.Dispose();
            releaseBytes();
        }
    }

    public string ReadEnemyName(int modelId)
    {
        byte[] bytes = Read($"c0m{modelId:000}.dat");
        using BinaryReader reader = new(new MemoryStream(bytes, false));
        int sections = reader.ReadInt32();
        if (sections is not (2 or 11))
        {
            throw new NotSupportedException("Enemy information requires the original monster directory.");
        }
        reader.BaseStream.Position = sections == 11 ? 28 : 4;
        int offset = reader.ReadInt32();
        if (offset < 0 || offset > bytes.Length - 24)
        {
            throw new InvalidDataException("Original enemy name lies outside its information section.");
        }
        return DecodeEnemyName(bytes.AsSpan(offset, 24), EnemyLanguage(modelId));
    }

    private string EnemyLanguage(int modelId) => resources.TextLanguage(new($"battle/c0m{modelId:000}.dat"));

    private static string DecodeEnemyName(ReadOnlySpan<byte> name, string language)
    {
        int end = name.IndexOf((byte)0);
        if (end < 0)
        {
            throw new InvalidDataException("Original enemy name has no terminator.");
        }
        return NativeTextEncoding.Create(language).GetString(name[..end]);
    }

    public int ReadEnemyAbilityPoints(int modelId)
    {
        byte[] bytes = Read($"c0m{modelId:000}.dat");
        int sections = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes);
        if (sections is not (2 or 11))
        {
            throw new NotSupportedException("Enemy AP requires the original information section.");
        }
        int information = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(sections == 11 ? 28 : 4));
        if (information < 0 || information > bytes.Length - 336)
        {
            throw new InvalidDataException("Enemy AP exceeds the original information section.");
        }
        // Native494AF0 LABEL37 accumulates this BYTE into the reward AP WORD.
        return bytes[information + 335];
    }
    public BattleEnemyNativeStats ReadEnemyNativeStats(int modelId) => BattleEnemyNativeStats.ReadMonster(Read($"c0m{modelId:000}.dat"));
    public BattleEnemyRewardDefinition ReadEnemyRewards(int modelId) => BattleEnemyRewards.Read(Read($"c0m{modelId:000}.dat"));

    public BattleModel LoadEnemy(int modelId)
    {
        return WithPlayerModelResources(() => enemyModels.LoadUnscoped(modelId));
    }

    /// <summary>Acquires live enemy materials; four retired models remain warm for nearby reentry.</summary>
    public BattleResourceLease<BattleModel> AcquireEnemy(int modelId)
    {
        return WithPlayerModelResources(() => enemyModels.Acquire(modelId, (read, release) => new BattleResourceLease<BattleModel>(() =>
        {
            lock (modelResourceGate)
            {
                return read();
            }
        }, () =>
        {
            lock (modelResourceGate)
            {
                release();
            }
        })));
    }

    private (BattleModel Model, IDisposable Ownership) LoadEnemyResource(int modelId)
    {
        string name = $"c0m{modelId:000}.dat";
        AssetTextureScope scope = new(resources);
        try
        {
            byte[] content = Read(name);
            BattleModel model;
            if (modelId == 127)
            {
                if (System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(content) != 2)
                {
                    throw new InvalidDataException("Native507F80 requires the original two-section companion resource.");
                }
                _ = NativeBattleDatDirectory.Section(content, 0);
                _ = NativeBattleDatDirectory.Section(content, 1);
                using BattleResourceLease<BattleModel> shared = AcquireEnemy(126);
                //507F80 retains model142's skeleton, animations, sequences and camera.
                model = shared.Value with { Name = name, Meshes = [], Textures = [], TextureRegions = [], TextureSourceAddresses = [], NativeControlMeshes = [], NativeRenderGeometry = [], NativeGeometryBytes = null, EditableOverride = null, NativeTextureAnimations = [], NativeBodyTexturePack = null, NativeWeaponTexturePack = null };
            }
            else
            {
                model = resources.GetSource<IBattleModelSource>()?.ReadModel(new ResourceKey("battle/" + name), content) ?? BattleResourceReader.ReadModel(name, content);
            }
            model = model with { Textures = RegisterBattleTextures(new ResourceKey("battle/" + name), model.Textures, model.TextureSourceAddresses, model.TextureRegions, model.TextureSourceDescriptor, model.TextureRegions.Count > 0 && HasBattleModelRowZeroEyeMotion(model.NativeTextureAnimations.GetValueOrDefault().AsSpan(), model.TextureRegions[0]), scope) };
            return (model, new AssetOwnership(scope, () => resourceBytes.Remove(name)));
        }
        catch
        {
            scope.Dispose();
            resourceBytes.Remove(name);
            throw;
        }
    }

    public BattleModel LoadPlayer(int characterId, int costume = 0)
    {
        string path = ModelAssetDiscoveryBindings.ResolvePartyFile(GameDataResources.ReadNativeMemory(resources), characterId, false, costume);
        return LoadModel(Path.GetFileName(path));
    }

    public BattleModel? ResolveWeaponModel(int characterId, int savedWeaponId, BattleModel body)
    {
        BattleModel? model = ResolvePlayerRenderWeapon(characterId, savedWeaponId, body);
        // The original reduced loader for Zell and Kiros creates no second render header.
        return WeaponOwner(savedWeaponId) is 1 or 9 ? null : model;
    }

    public BattleModel? ResolvePlayerRenderWeapon(int characterId, int savedWeaponId, BattleModel body)
    {
        int sourceCharacter = WeaponOwner(savedWeaponId);
        if (sourceCharacter == 7)
        {
            return null;
        }
        BattleModel sourceBody = sourceCharacter == characterId ? body : LoadPlayer(sourceCharacter);
        BattleModel weaponModel = LoadWeapon(ResolvePlayerWeaponName(sourceCharacter, savedWeaponId), sourceBody);
        return sourceCharacter != characterId && weaponModel.NativeWeaponUsesBodySkeleton == true ? RebindSharedWeapon(savedWeaponId, sourceCharacter, sourceBody, characterId, body, weaponModel) : weaponModel;
    }

    public BattleSequenceSet LoadPlayerSequences(int characterId, int? savedWeaponId, BattleModel character)
    {
        return LoadPlayerSequenceOwner(characterId, savedWeaponId, character).Sequences ?? throw new NotSupportedException($"Character {characterId} has no original battle sequence section.");
    }

    private BattleModel LoadPlayerSequenceOwner(int characterId, int? savedWeaponId, BattleModel character)
    {
        if (savedWeaponId is int weapon && WeaponOwner(weapon) is int source && source != characterId)
        {
            BattleModel sourceBody = LoadPlayer(source);
            BattleModel owner = LoadPlayerSequenceOwner(source, weapon, sourceBody);
            return owner.NativeWeaponUsesBodySkeleton == true ? RebindSharedWeapon(weapon, source, sourceBody, characterId, character, owner) : owner;
        }
        if (character.Sequences is not null)
        {
            return character;
        }
        return LoadWeapon(ResolvePlayerWeaponName(characterId, savedWeaponId), character);
    }

    private string ResolvePlayerWeaponName(int characterId, int? savedWeaponId)
    {
        if (savedWeaponId is int selected)
        {
            if ((uint)selected >= WeaponDefinitions.Count || WeaponDefinitions[selected].CharacterId != characterId)
            {
                throw new NotSupportedException($"Weapon {selected} does not belong to character {characterId}.");
            }
            string path = ModelAssetDiscoveryBindings.ResolvePartyFile(GameDataResources.ReadNativeMemory(resources), characterId, true, WeaponDefinitions[selected].Tier);
            return Path.GetFileName(path);
        }
        foreach (BattleWeaponDefinition definition in WeaponDefinitions.Where(weapon => weapon.CharacterId == characterId))
        {
            string name;
            try
            {
                name = Path.GetFileName(ModelAssetDiscoveryBindings.ResolvePartyFile(GameDataResources.ReadNativeMemory(resources), characterId, true, definition.Tier));
            }
            catch (NotSupportedException)
            {
                continue;
            }
            if (entries.TryGetValue(name, out IFlArchiveEntry? entry) && entry.Size > 0)
            {
                return name;
            }
        }
        throw new NotSupportedException($"Character {characterId} has no valid native weapon sequence owner.");
    }

    public BattleModel LoadWeapon(int characterId, int weaponModelId, BattleModel character)
    {
        string name = $"d{characterId:X}w{weaponModelId:000}.dat";
        return LoadWeapon(name, character);
    }

    private BattleModel LoadWeapon(string name, BattleModel character)
    {
        return WithPlayerModelResources(() => ReadWeaponModel(name, character));
    }

    private BattleModel ReadWeaponModel(string name, BattleModel character)
    {
        string key = $"{name}|{character.Name}";
        if (!models.TryGetValue(key, out BattleModel? model))
        {
            byte[] content = Read(name);
            model = resources.GetSource<IBattleModelSource>()?.ReadWeapon(new ResourceKey("battle/" + name), content, character) ?? BattleResourceReader.ReadWeapon(name, content, character);
            model = model with { Textures = RegisterBattleTextures(new ResourceKey("battle/" + name), model.Textures, model.TextureSourceAddresses, model.TextureRegions, model.TextureSourceDescriptor) };
            models.Add(key, model);
        }
        return modelOverrides?.Apply("battle/" + name.ToLowerInvariant(), model) ?? model;
    }

    public BattleModel LoadModel(string name)
    {
        if (name.Length == 10 && name.StartsWith("c0m", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) && int.TryParse(name.AsSpan(3, 3), out int enemy))
        {
            return LoadEnemy(enemy);
        }
        return WithPlayerModelResources(() => ReadBattleModel(name));
    }

    private BattleModel ReadBattleModel(string name)
    {
        if (!models.TryGetValue(name, out BattleModel? model))
        {
            byte[] content = Read(name);
            model = resources.GetSource<IBattleModelSource>()?.ReadModel(new ResourceKey("battle/" + name), content) ?? BattleResourceReader.ReadModel(name, content);
            model = model with { Textures = RegisterBattleTextures(new ResourceKey("battle/" + name), model.Textures, model.TextureSourceAddresses, model.TextureRegions, model.TextureSourceDescriptor, model.TextureRegions.Count > 0 && HasBattleModelRowZeroEyeMotion(model.NativeTextureAnimations.GetValueOrDefault().AsSpan(), model.TextureRegions[0])) };
            models.Add(name, model);
        }
        return modelOverrides?.Apply("battle/" + name.ToLowerInvariant(), model) ?? model;
    }

    private IReadOnlyList<Albeoris.Games.FF8.Imaging.PixelImage> RegisterBattleTextures(ResourceKey owner, IReadOnlyList<Albeoris.Games.FF8.Imaging.PixelImage> images, IReadOnlyList<TextureSourceAddress> addresses, IReadOnlyList<TextureSourceRegion>? regions = null, ResourceSourceDescriptor? sourceDescriptor = null, bool modelRowZeroEyeMotion = false, AssetTextureScope? registrationScope = null)
    {
        AssetHandle<TextureValue>[] handles = images.Select((image, index) =>
        {
            TextureSourceRegion? region = regions is not null && index < regions.Count ? regions[index] : null;
            TextureSourceAddress? sheet = region is not null && region.CanvasWidth == image.Width && region.CanvasHeight == image.Height ? BattleModelSheetAddress(owner, region, images.Count, modelRowZeroEyeMotion, index < addresses.Count ? addresses[index].ModelSheetReference : null) : null;
            return (registrationScope ?? textureScope).Register(new TextureKey(owner, $"texture/{index}"), image, "classic-battle", region, nativeAlias: index < addresses.Count ? addresses[index] : null, nativeSheet: sheet, sourceDescriptor: sourceDescriptor)!;
        }).ToArray();
        return new ResourceTextureList(handles);
    }

    private byte[] Read(string name)
    {
        lock (modelResourceGate)
        {
            ObjectDisposedException.ThrowIf(modelResourcesDisposed, this);
            if (resourceBytes.TryGetValue(name, out byte[]? cached))
            {
                return cached;
            }
            ResourceKey key = new("battle/" + name);
            byte[] bytes = resources.Read(key);
            if (resources.GetSource<RemasteredGameDataSource>() is { } remastered)
            {
                bytes = remastered.SelectBattleModelBytes(key, bytes);
            }
            resourceBytes.Add(name, bytes);
            return bytes;
        }
    }

    public T WithPlayerModelResources<T>(Func<T> read)
    {
        lock (modelResourceGate)
        {
            ObjectDisposedException.ThrowIf(modelResourcesDisposed, this);
            return read();
        }
    }

    public void Dispose()
    {
        lock (modelResourceGate)
        {
            if (modelResourcesDisposed)
            {
                return;
            }
            modelResourcesDisposed = true;
            stages.Dispose();
            enemyModels.Dispose();
            effectTextureSource?.Dispose();
            textureScope.Dispose();
            archive.Dispose();
            ownedSource?.Dispose();
        }
    }
}

