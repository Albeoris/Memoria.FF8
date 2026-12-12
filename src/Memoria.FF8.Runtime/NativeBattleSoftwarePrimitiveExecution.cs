using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

/// <summary>One draw batch over the retained PC environment, software raster state and shared VRAM image.</summary>
public sealed class NativeBattleSoftwarePrimitiveExecution : INativeBattleLogicalExecutionContext
{
    private NativeBattleSoftwarePrimitiveState state;
    private ushort? changedTexturePage;
    private ushort? preparedClut;
    private byte[]? image;
    private bool isolateVramWrites;
    private bool imageChanged;
    private readonly Dictionary<object, byte[]> modelTextureImages = new(ReferenceEqualityComparer.Instance);
    private readonly List<NativeBattlePcTextureWindowPixels> textureSnapshots = [];
    private readonly Dictionary<NativeBattlePcTextureWindowPixels, int> textureSnapshotIndices = [];
    private readonly Dictionary<(int X, int Y, int Width, int Height), List<int>> textureSnapshotRegions = [];
    private NativeSoftwareDrawingEnvironmentState? normalEnvironment;
    private NativeSoftwareViewportInputs? normalViewportInputs;
    private NativeSoftwareNormalViewportDerived? normalViewport;
    private readonly Dictionary<NativeBattleSceneCapture, (NativeBattleEffectTextureState Owner, NativeBattleSceneCaptureSample Sample)> sceneCaptureSamples = [];
    private readonly Dictionary<(ushort Clut, int Length), (NativeBattleEffectTextureState Owner, ImmutableArray<ushort> Palette)> sceneCapturePalettes = [];
    private readonly Dictionary<ImmutableArray<ushort>, ImmutableArray<ushort>> scenePaletteContents = new(ScenePaletteContentComparer.Instance);
    private (ImmutableDictionary<string, NativeBattlePresentationTextureBank>? Banks, string? ActorId, NativeBattlePresentationTextureBank? Bank) lastModelTexture;
    private NativeBattlePcTextureWindowCache? validatedGlobalCache;

    private const int MaximumRetainedModelEntries = 256;
    private Dictionary<RetainedModelPixels, int>? retainedModelPixels;
    private RetainedModelPixels lastModelPixels;
    private int lastModelPixelIndex = -1;
    private Dictionary<RetainedTextureMode, NativeBattlePrimitiveDrawMode>? retainedTextureModes;
    private RetainedTextureMode lastTextureMode;
    private NativeBattlePrimitiveDrawMode? lastPublishedTextureMode;
    private ModelDrawInput lastModelDrawInput;
    private NativeBattlePrimitiveDrawMode? lastModelDrawResult;
    private Dictionary<ushort, NativeBattlePrimitiveDrawMode>? texturePageModes;
    private NativeBattlePrimitiveDrawMode? currentTexturePageMode;

    internal readonly record struct ModelDrawInput(
        NativeBattleModelTextureOwner Material,
        byte Opcode,
        byte Pass,
        uint PageAndClut,
        NativeBattleSoftwarePrimitiveState State,
        NativeBattleEffectTextureState Textures,
        NativeBattlePcTextureWindowCache? Cache,
        NativeBattlePrimitiveDrawMode Mode,
        ushort? ChangedPage,
        ushort? PendingClut,
        int PixelSnapshots);

    private readonly record struct RetainedModelPixels(NativeBattlePresentationTextureBank Bank, NativeBattlePcTextureWindowSelection Selection)
    {
        public bool Equals(RetainedModelPixels other)
        {
            return ReferenceEquals(Bank, other.Bank) && (ReferenceEquals(Selection, other.Selection) || Selection == other.Selection);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(RuntimeHelpers.GetHashCode(Bank), Selection.Row, Selection.Slot);
        }
    }

    private readonly record struct RetainedTextureMode(
        NativeBattlePrimitiveDrawMode Source, int TextureIndex, NativeBattlePcTextureWindowSelection Selection,
        NativeSoftwareNormalViewportDerived? Viewport, NativeSoftwareViewportInputs? ViewportInputs, NativeBattleSpriteFilterState? SpriteFilter, bool? SpriteTileCache)
    {
        public override int GetHashCode()
        {
            return HashCode.Combine(Source, TextureIndex, Selection.Row, Selection.Slot, SpriteTileCache);
        }
    }

    public NativeBattleSoftwarePrimitiveExecution(NativeBattleSoftwarePrimitiveState state, NativeBattleEffectTextureState textures, NativeSoftwarePrimitiveTable table, bool hardwareEnabled, NativeBattlePcTextureWindowCache cache)
        : this(state, textures, table, hardwareEnabled, cache, isolateVramWrites: false)
    {
    }

    public NativeBattleSoftwarePrimitiveExecution(NativeBattleSoftwarePrimitiveState state, NativeBattleEffectTextureState textures, NativeSoftwarePrimitiveTable table, bool hardwareEnabled, NativeBattlePcTextureWindowCache cache, bool isolateVramWrites)
    {
        this.isolateVramWrites = isolateVramWrites;
        textures.Validate();
        cache.Validate();
        this.state = state;
        Textures = textures;
        SoftwareTable = table;
        HardwareEnabled = hardwareEnabled;
        Cache = cache;
    }

    // Draw dispatch shares live texture registers across packets. Materialize the retained record only at a state read.
    public NativeBattleSoftwarePrimitiveState State
    {
        get
        {
            if (changedTexturePage.HasValue || preparedClut.HasValue)
            {
                NativeSoftwareTextureState texture = NativeSoftwareTexturePreparation.PublishDrawRegisters(state.Texture, changedTexturePage, preparedClut);
                if (!ReferenceEquals(texture, state.Texture))
                {
                    state = state with { Texture = texture };
                }
                changedTexturePage = null;
                preparedClut = null;
            }
            return state;
        }
    }
    public NativeBattleEffectTextureState Textures { get; private set; }
    public NativeSoftwarePrimitiveTable SoftwareTable { get; }
    public bool HardwareEnabled { get; }
    public NativeBattlePcTextureWindowCache? Cache { get; set; }
    public ImmutableArray<NativeBattlePcTextureWindowPixels> TextureSnapshots => textureSnapshots.ToImmutableArray();
    public uint LiveMode => state.Environment.Derived?.Mode ?? throw new NotSupportedException("Native primitive dispatch requires its actual published drawing environment.");
    public uint LiveDebug => state.Environment.Debug ?? throw new NotSupportedException("Native primitive debug delivery requires its retained debug DWORD.");
    public uint LiveDispatchFlags => state.DispatchFlags1CA8880 ?? throw new NotSupportedException("Native normal dispatch requires its retained texture-dispatch flags.");

    public void BeginOrdering()
    {
        lastModelTexture = default;
        validatedGlobalCache = null;
        lastModelDrawInput = default;
        lastModelDrawResult = null;
        texturePageModes?.Clear();
        currentTexturePageMode = null;
        retainedTextureModes?.Clear();
        lastTextureMode = default;
        lastPublishedTextureMode = null;
        ResetRetainedModelPixels();
        state = state with { DispatchFlags1CA8880 = 0 };
    }

    public void FlushSoftwareImage() => PublishImage();

    public void ValidateModelTextureOwner(NativeBattleLogicalCommandReference command)
    {
        if (command.ModelTextureOwner is { } owner)
        {
            if (command.SceneCapture is { Kind: NativeBattleSceneCaptureKind.ScreenSample })
            {
                throw new NotSupportedException("A model texture command cannot also sample the global screen capture.");
            }
            RequireModelTexture(owner.RequireActorId());
            NativeBattlePcTextureWindowCache global = RequireGlobalCache();
            if (!ReferenceEquals(global, validatedGlobalCache))
            {
                global.Validate();
                validatedGlobalCache = global;
            }
        }
    }

    public NativeBattlePcTextureWindowCache? GetTextureCache(NativeBattleLogicalCommandReference command)
    {
        return command.ModelTextureOwner is { } owner ? WithCacheControls(RequireModelTexture(owner.RequireActorId()).Cache, RequireGlobalCache()) : Cache;
    }

    public void SetTextureCache(NativeBattleLogicalCommandReference command, NativeBattlePcTextureWindowCache? cache)
    {
        if (command.ModelTextureOwner is not { } owner)
        {
            Cache = cache;
            return;
        }
        string actorId = owner.RequireActorId();
        NativeBattlePresentationTextureBank bank = RequireModelTexture(actorId);
        NativeBattlePcTextureWindowCache actorCache = cache ?? throw new InvalidDataException("A model texture command requires its selected actor cache.");
        PublishModelTextureCache(actorId, bank, RequireGlobalCache(), actorCache);
    }

    internal NativeBattlePcTextureWindowSelection? SelectAndSetTextureCache(NativeBattleLogicalCommandReference command, NativeBattlePrimitiveDrawMode mode, byte pass)
    {
        if (command.ModelTextureOwner is not { } owner)
        {
            if (Cache is not { } globalCache)
            {
                return null;
            }
            var chosen = NativeBattleLogicalPasses.SelectTexture(command, mode, pass, globalCache);
            Cache = chosen.Cache;
            return chosen.Selection;
        }

        string actorId = owner.RequireActorId();
        NativeBattlePresentationTextureBank bank = RequireModelTexture(actorId);
        NativeBattlePcTextureWindowCache global = RequireGlobalCache();
        var selected = NativeBattleLogicalPasses.SelectTexture(command, mode, pass, WithCacheControls(bank.Cache, global));
        PublishModelTextureCache(actorId, bank, global, selected.Cache);
        return selected.Selection;
    }

    internal bool TryRepeatModelDraw(NativeBattleLogicalCommandReference command, NativeBattlePrimitiveDrawMode mode, byte pass, byte opcode, out NativeBattleLogicalResolvedCommand resolved)
    {
        ref readonly ModelDrawInput previous = ref lastModelDrawInput;
        if (lastModelDrawResult is { } result && previous.Pass == pass &&
            HasModelDrawRegisters(previous, mode) && MatchesModelDraw(previous, command, opcode))
        {
            resolved = new(command, result, pass);
            return true;
        }
        resolved = default;
        return false;
    }

    internal bool MatchesLastModelDraw(in NativeBattleLogicalCommandReference command) => MatchesModelDraw(lastModelDrawInput, command, command.Opcode);

    private static bool MatchesModelDraw(in ModelDrawInput previous, in NativeBattleLogicalCommandReference command, byte opcode)
    {
        return previous.Opcode == opcode && command.HasModelPlacement && command.SceneCapture is null &&
            ReferenceEquals(previous.Material, command.ModelTextureOwner) && TryReadModelPageAndClut(command, opcode, out uint key) && previous.PageAndClut == key;
    }

    internal ModelDrawInput ObserveModelDraw(NativeBattleLogicalCommandReference command, NativeBattlePrimitiveDrawMode mode, byte pass, byte opcode)
    {
        if (pass > 1 || (opcode & 0xE4) != 0x24 || !HardwareEnabled || imageChanged || state.Environment.Derived?.Mode != 1 ||
            state.Environment.Debug != 0 || state.DispatchFlags1CA8880 != 0 || !command.HasModelPlacement ||
            command.ModelTextureOwner is not { Invalidated: false } material || command.SceneCapture is not null || !TryReadModelPageAndClut(command, opcode, out uint key))
        {
            return default;
        }
        return new(material, opcode, pass, key, state, Textures, Cache, mode, changedTexturePage, preparedClut, textureSnapshots.Count);
    }

    internal void RememberModelDraw(in ModelDrawInput previous, NativeBattlePrimitiveDrawMode mode, NativeBattlePrimitiveDrawMode result)
    {
        // A repeat may reuse the delivery only after the actual hardware pass performed no register, cache, or pixel update.
        if (previous.Material is not null && HasModelDrawRegisters(previous, mode))
        {
            lastModelDrawInput = previous;
            lastModelDrawResult = result;
        }
        else
        {
            lastModelDrawResult = null;
        }
    }

    private bool HasModelDrawRegisters(in ModelDrawInput input, NativeBattlePrimitiveDrawMode mode)
    {
        return ReferenceEquals(input.Mode, mode) && ReferenceEquals(input.State, state) &&
            ReferenceEquals(input.Cache, Cache) && ReferenceEquals(input.Textures, Textures) && !imageChanged &&
            input.ChangedPage == changedTexturePage && input.PendingClut == preparedClut && input.PixelSnapshots == textureSnapshots.Count;
    }

    private static bool TryReadModelPageAndClut(NativeBattleLogicalCommandReference command, byte opcode, out uint key)
    {
        ReadOnlySpan<uint> words = command.WordSpan;
        int pageWord = (opcode & 0x10) != 0 ? 5 : 4;
        if (words.Length <= pageWord)
        {
            key = 0;
            return false;
        }
        key = (words[pageWord] & 0xFFFF0000u) | words[2] >> 16;
        return true;
    }

    private void PublishModelTextureCache(string actorId, NativeBattlePresentationTextureBank bank, NativeBattlePcTextureWindowCache global, NativeBattlePcTextureWindowCache actorCache)
    {
        NativeBattlePcTextureWindowCache controls = WithCacheControls(global, actorCache);
        if (!ReferenceEquals(bank.Cache, actorCache))
        {
            Textures = Textures.WithPresentationTextureCache(actorId, actorCache);
        }
        Cache = controls;
    }

    public void BeginPass(byte pass)
    {
        if (pass == 1)
        {
            PublishImage();
            UpdateModelTextureCaches(static cache => cache.Prepare464BD0().Cache);
        }
    }

    public void EndPass(byte pass)
    {
        if (pass == 1)
        {
            UpdateModelTextureCaches(static cache => cache.Flush465930());
        }
    }

    private void UpdateModelTextureCaches(Func<NativeBattlePcTextureWindowCache, NativeBattlePcTextureWindowCache> update)
    {
        if (Textures.PresentationTextures is not { } banks)
        {
            return;
        }
        foreach ((string actorId, NativeBattlePresentationTextureBank bank) in banks.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            NativeBattlePcTextureWindowCache cache = update(bank.Cache);
            if (!ReferenceEquals(cache, bank.Cache))
            {
                Textures = Textures.WithPresentationTextureCache(actorId, cache);
            }
        }
    }

    private NativeBattlePresentationTextureBank RequireModelTexture(string actorId)
    {
        ImmutableDictionary<string, NativeBattlePresentationTextureBank>? banks = Textures.PresentationTextures;
        if (ReferenceEquals(banks, lastModelTexture.Banks) && StringComparer.Ordinal.Equals(actorId, lastModelTexture.ActorId) && lastModelTexture.Bank is { } cached)
        {
            return cached;
        }
        NativeBattlePresentationTextureBank bank = Textures.RequirePresentationTexture(actorId);
        lastModelTexture = (banks, actorId, bank);
        return bank;
    }

    private NativeBattlePcTextureWindowCache RequireGlobalCache() => Cache ?? throw new NotSupportedException("Native model texture commands require the retained global PC cache controls.");

    private static NativeBattlePcTextureWindowCache WithCacheControls(NativeBattlePcTextureWindowCache rowsOwner, NativeBattlePcTextureWindowCache controlsOwner)
    {
        return rowsOwner.ScaleU == controlsOwner.ScaleU && rowsOwner.ScaleV == controlsOwner.ScaleV && rowsOwner.SpriteTileCacheControl1CCFD90 == controlsOwner.SpriteTileCacheControl1CCFD90
            ? rowsOwner
            : rowsOwner with { ScaleU = controlsOwner.ScaleU, ScaleV = controlsOwner.ScaleV, SpriteTileCacheControl1CCFD90 = controlsOwner.SpriteTileCacheControl1CCFD90 };
    }

    public void ApplyEnvironment45B660(int buffer)
    {
        NativeSoftwareDrawingEnvironmentBuffers buffers = state.EnvironmentBuffers ?? throw new NotSupportedException("Native environment publication requires its retained pair of initialized DRAWENV records.");
        NativeSoftwareDrawingEnvironmentApplication application = buffers.Apply45B660(buffer, state.Environment);
        state = state with { EnvironmentBuffers = application.Buffers, Environment = application.Environment, SceneCapture = null };
        if (application.Invalidation is { } rectangle)
        {
            NativeBattleEffectTextureState priorTextures = Textures;
            PublishImage();
            Cache = (Cache ?? throw new NotSupportedException("Native environment publication requires its retained PC texture cache.")).Invalidate464850(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom, priorTextures);
        }
    }

    public void ExecuteSoftware(NativeBattleLogicalCommandReference command)
    {
        if (command.Opcode == 0x80)
        {
            if (SoftwareTable.Handler(command.Opcode) != 0x4670D0)
            {
                throw new NotSupportedException("Native software image transfer requires its actual shared transfer handler.");
            }
            ExecuteImageTransfer(command);
            return;
        }
        if (command.Opcode is >= 0xE1 and <= 0xE6)
        {
            uint expected = 0x467100u + 0x10u * (uint)(command.Opcode - 0xE1);
            if (SoftwareTable.Handler(command.Opcode) != expected)
            {
                throw new NotSupportedException("Native software state command requires its actual closed dispatch handler.");
            }
            if (command.Opcode is not (0xE2 or 0xE6))
            {
                ExecuteState(command);
            }
            return;
        }
        if (command.Opcode == 0x02)
        {
            if (SoftwareTable.Handler(command.Opcode) != 0x466EF0 || command.WordSpan.Length != 3)
            {
                throw new NotSupportedException("Native software fill requires its actual dispatch handler and three payload DWORDs.");
            }
            byte[] packet = new byte[16];
            for (int index = 0; index < command.WordSpan.Length; index++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4 + index * 4), command.WordSpan[index]);
            }
            image ??= Textures.ReadVram();
            imageChanged |= NativeSoftwareRectangleFill.Fill466EF0(image, packet);
            return;
        }
        image ??= Textures.ReadVram();
        if (command.ModelTextureOwner is { } owner && (command.Opcode & 0xE4) == 0x24)
        {
            NativeBattleEffectTextureState textureSource = RequireModelTexture(owner.RequireActorId()).Textures;
            object publication = textureSource.VramPublicationIdentity;
            if (!modelTextureImages.TryGetValue(publication, out byte[]? textureImage))
            {
                textureImage = textureSource.ReadVram();
                modelTextureImages.Add(publication, textureImage);
            }
            state = State.DrawPolygon(image, textureImage, command, SoftwareTable);
        }
        else
        {
            state = State.DrawPolygon(image, command, SoftwareTable);
        }
        imageChanged = true;
    }

    public void ExecuteNormal(NativeBattleLogicalCommandReference command, NativeBattlePrimitiveDrawMode mode, byte pass)
    {
        if (pass != 0 && LiveDispatchFlags != 0)
        {
            throw new NotSupportedException("Native nonzero texture-dispatch flags require their selected normal-drawing branch.");
        }
        if (command.Opcode == 0x80)
        {
            if (pass == 0)
            {
                return;
            }
            if (pass != 1)
            {
                throw new NotSupportedException("Native image transfer requires its first-pass normal handler.");
            }
            ExecuteImageTransfer(command);
            return;
        }
        if (command.Opcode == 0x02)
        {
            if (pass == 0)
            {
                return;
            }
            if (pass != 1 || command.WordSpan.Length != 3)
            {
                throw new NotSupportedException("Native normal fill requires its first-pass handler and three payload DWORDs.");
            }
            byte[] packet = new byte[16];
            for (int index = 0; index < command.WordSpan.Length; index++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4 + index * 4), command.WordSpan[index]);
            }
            image ??= Textures.ReadVram();
            imageChanged |= NativeSoftwareRectangleFill.Fill4623A0(image, packet);
            return;
        }
        if (command.Opcode is >= 0xE1 and <= 0xE6)
        {
            ExecuteState(command);
        }
        else
        {
            NativeSoftwareEnvironmentDerived environment = state.Environment.Derived ?? throw new NotSupportedException("Native normal drawing requires its published environment.");
            bool defaultEnvironment = environment.Mode == 1 && environment.Rectangle is { X: 0, Y: 0, Width: 320, Height: 216 } && environment.DrawPositionX == 0 && environment.DrawPositionY == 0;
            bool polygon = (command.Opcode & 0xE0) == 0x20;
            bool sprite = command.Opcode is 0x64 or 0x66;
            if (!defaultEnvironment && (state.ViewportInputs is null || !polygon && !sprite))
            {
                throw new NotSupportedException("Native normal geometry requires the viewport scale and offset outputs for this drawing environment.");
            }
            if ((command.Opcode & 0xE4) == 0x24 || sprite)
            {
                ushort page = mode.TexturePage ?? throw new NotSupportedException("Native textured command requires its actual page WORD.");
                if (!sprite || pass != 0)
                {
                    PrepareTexturePage(page);
                }
                preparedClut = (ushort)(command.WordSpan[2] >> 16 & 0x7FFF);
            }
        }
    }

    public NativeBattlePrimitiveDrawMode SynchronizeDrawMode(NativeBattlePrimitiveDrawMode mode)
    {
        uint page = changedTexturePage ?? state.Texture.LastTPage ?? throw new NotSupportedException("Native primitive dispatch requires its retained shared texture page cache.");
        if (page > ushort.MaxValue)
        {
            throw new NotSupportedException("Native primitive page is outside the admitted packet WORD domain.");
        }
        return SelectTexturePageMode(mode, (ushort)page);
    }

    internal NativeBattlePrimitiveDrawMode ExecuteDrawMode(NativeBattlePrimitiveDrawMode mode, byte opcode, ReadOnlySpan<uint> words)
    {
        if (opcode == 0xE2)
        {
            return mode.ExecuteWordSpan(opcode, words);
        }
        return NativeBattlePrimitiveDrawMode.ReadTexturePage(opcode, words) is ushort page ? SelectTexturePageMode(mode, page) : mode;
    }

    private NativeBattlePrimitiveDrawMode SelectTexturePageMode(NativeBattlePrimitiveDrawMode mode, ushort page)
    {
        if (mode.TexturePage == page)
        {
            return mode;
        }
        if (!HardwareEnabled)
        {
            return mode with { TexturePage = page };
        }

        Dictionary<ushort, NativeBattlePrimitiveDrawMode> variants = texturePageModes ??= [];
        if (!ReferenceEquals(mode, currentTexturePageMode))
        {
            // A different input can carry changed window, capture or viewport state.
            variants.Clear();
            if (mode.TexturePage is ushort current)
            {
                variants.Add(current, mode);
            }
        }
        if (!variants.TryGetValue(page, out NativeBattlePrimitiveDrawMode? selected))
        {
            if (variants.Count == MaximumRetainedModelEntries)
            {
                variants.Clear();
            }
            selected = mode with { TexturePage = page };
            variants.Add(page, selected);
        }
        currentTexturePageMode = selected;
        return selected;
    }

    private void PrepareTexturePage(ushort page)
    {
        uint previous = changedTexturePage ?? state.Texture.LastTPage ?? throw new NotSupportedException("Native texture page preparation requires its retained cached page comparison owner.");
        if (previous != page)
        {
            changedTexturePage = page;
        }
    }

    public NativeBattleLogicalResolvedCommand RetainTexturePixels(NativeBattleLogicalResolvedCommand command)
    {
        NativeBattlePrimitiveDrawMode mode = RetainTextureDrawMode(command.Command, command.DrawMode, command.Pass, command.DrawMode.TextureSelection);
        return ReferenceEquals(mode, command.DrawMode) ? command : command with { DrawMode = mode };
    }

    public NativeBattleLogicalResolvedCommand RetainTexturePixels(NativeBattleLogicalCommandReference command, NativeBattlePrimitiveDrawMode mode, byte pass, NativeBattlePcTextureWindowSelection? selection)
    {
        return new(command, RetainTextureDrawMode(command, mode, pass, selection), pass);
    }

    private NativeBattlePrimitiveDrawMode RetainTextureDrawMode(NativeBattleLogicalCommandReference command, NativeBattlePrimitiveDrawMode mode, byte pass, NativeBattlePcTextureWindowSelection? selection)
    {
        bool sprite = pass != 0 && command.Opcode is 0x64 or 0x66;
        NativeBattleSpriteFilterState? spriteFilter = sprite ? state.SpriteFilter : mode.SpriteFilter;
        NativeSoftwareNormalViewportDerived? normal = null;
        NativeSoftwareViewportInputs? inputs = null;
        if (pass != 0 && ((command.Opcode & 0xE0) is 0x20 or 0x40 || sprite) && state.ViewportInputs is { } viewport)
        {
            if (!ReferenceEquals(normalEnvironment, state.Environment) || !ReferenceEquals(normalViewportInputs, viewport))
            {
                normalViewport = NativeSoftwareNormalViewport.Calculate45B6F0(state.Environment, viewport);
                normalEnvironment = state.Environment;
                normalViewportInputs = viewport;
            }
            normal = normalViewport!;
            inputs = viewport;
        }
        if (pass == 0 || selection is null)
        {
            return normal is null && !sprite ? mode : mode with { SpriteFilter = spriteFilter, NormalViewport = normal ?? mode.NormalViewport, ViewportInputs = normal is null ? mode.ViewportInputs : inputs };
        }

        PublishImage();
        NativeBattlePresentationTextureBank? bank = command.ModelTextureOwner is { } owner ? RequireModelTexture(owner.RequireActorId()) : null;
        NativeBattlePcTextureWindowCache global = RequireGlobalCache();
        NativeBattlePcTextureWindowCache cache = bank?.Cache ?? global;
        NativeBattleEffectTextureState textureSource = bank?.Textures ?? Textures;
        // A bank replacement changes the identity of its VRAM source or region cache.
        // Selection alone cannot distinguish new pixels at the same native address.
        RetainedModelPixels? modelPixels = bank is not null && command.SceneCapture is null && mode.SceneCaptureSample is null && mode.SceneCopyPalette is null
            ? new(bank, selection)
            : null;
        int index = modelPixels is { } selected ? FindRetainedModelPixels(selected) : -1;
        if (index < 0)
        {
            NativeBattlePcTextureWindowPixels? retainedPixels = cache.PixelWords(selection, out NativeBattlePrimitiveTextureWindow validatedRectangle);
            NativeBattlePcTextureWindowPixels captured = retainedPixels ?? NativeBattlePcTextureWindowPixels.Capture(selection.Row, validatedRectangle, textureSource);
            index = RetainTexturePixelIndex(captured);
            if (modelPixels is { } key && captured.SceneCopies is null)
            {
                RememberRetainedModelPixels(key, index);
            }
        }
        NativeBattlePcTextureWindowPixels pixels = textureSnapshots[index];
        NativeBattleSceneCaptureSample? captureSample = command.SceneCapture is { Kind: NativeBattleSceneCaptureKind.ScreenSample } capture && (command.Opcode & 0xE4) == 0x24 ? RetainSceneCapture(capture, command, mode.TexturePage) : mode.SceneCaptureSample;
        ImmutableArray<ushort>? copyPalette = pixels.SceneCopies is not null ? RetainScenePalette(command, mode.TexturePage, textureSource) : mode.SceneCopyPalette;
        NativeSoftwareNormalViewportDerived? retainedViewport = normal ?? mode.NormalViewport;
        NativeSoftwareViewportInputs? retainedInputs = normal is null ? mode.ViewportInputs : inputs;
        bool? spriteTileCache = sprite && mode.TexturePage is ushort texturePage && (texturePage >> 7 & 3) < 2 && cache.SpriteTileCacheControl1CCFD90 is uint spriteTileControl ? spriteTileControl != 0 : null;
        bool retainMode = captureSample is null && copyPalette is null;
        RetainedTextureMode modeKey = new(mode, index, selection, retainedViewport, retainedInputs, spriteFilter, spriteTileCache);
        if (retainMode)
        {
            // The selected snapshot index identifies the published pixels and their provenance in this batch.
            if (lastPublishedTextureMode is not null && modeKey == lastTextureMode)
            {
                return lastPublishedTextureMode;
            }
            retainedTextureModes ??= [];
            if (retainedTextureModes.TryGetValue(modeKey, out NativeBattlePrimitiveDrawMode? retained))
            {
                lastTextureMode = modeKey;
                lastPublishedTextureMode = retained;
                return retained;
            }
        }
        NativeBattlePrimitiveDrawMode published = mode with
        {
            TextureSelection = selection,
            SamplerUsesSpriteTileCache = spriteTileCache,
            TexturePixelSnapshot = index,
            SpriteFilter = spriteFilter,
            NormalViewport = retainedViewport,
            ViewportInputs = retainedInputs,
            SceneCaptureSample = captureSample,
            SceneCopyPalette = copyPalette
        };
        if (retainMode)
        {
            if (retainedTextureModes!.Count < MaximumRetainedModelEntries)
            {
                retainedTextureModes.Add(modeKey, published);
            }
            lastTextureMode = modeKey;
            lastPublishedTextureMode = published;
        }
        return published;
    }

    private int FindRetainedModelPixels(RetainedModelPixels selected)
    {
        if (lastModelPixelIndex >= 0 && lastModelPixels == selected)
        {
            return lastModelPixelIndex;
        }
        if (retainedModelPixels is null || !retainedModelPixels.TryGetValue(selected, out int index))
        {
            return -1;
        }
        lastModelPixels = selected;
        lastModelPixelIndex = index;
        return index;
    }

    private void RememberRetainedModelPixels(RetainedModelPixels selected, int index)
    {
        retainedModelPixels ??= [];
        if (retainedModelPixels.Count < MaximumRetainedModelEntries)
        {
            retainedModelPixels.Add(selected, index);
        }
        lastModelPixels = selected;
        lastModelPixelIndex = index;
    }

    private int RetainTexturePixelIndex(NativeBattlePcTextureWindowPixels pixels)
    {
        if (textureSnapshotIndices.TryGetValue(pixels, out int index))
        {
            return index;
        }
        var region = (pixels.X, pixels.Y, pixels.Width, pixels.Height);
        if (!textureSnapshotRegions.TryGetValue(region, out List<int>? versions))
        {
            versions = [];
            textureSnapshotRegions.Add(region, versions);
        }
        foreach (int existing in versions)
        {
            if (SameTexturePixels(pixels, textureSnapshots[existing]))
            {
                textureSnapshotIndices.Add(pixels, existing);
                return existing;
            }
        }
        index = textureSnapshots.Count;
        textureSnapshots.Add(pixels);
        versions.Add(index);
        textureSnapshotIndices.Add(pixels, index);
        return index;
    }

    private void ResetRetainedModelPixels()
    {
        retainedModelPixels?.Clear();
        lastModelPixels = default;
        lastModelPixelIndex = -1;
    }

    private static bool SameTexturePixels(NativeBattlePcTextureWindowPixels first, NativeBattlePcTextureWindowPixels second)
    {
        return (first.Data == second.Data || first.Data.AsSpan().SequenceEqual(second.Data.AsSpan())) &&
            SameProvenance(first.LiveTextureSources, second.LiveTextureSources) &&
            SameProvenance(first.TextureRegistrations, second.TextureRegistrations) &&
            SameProvenance(first.SceneCopies, second.SceneCopies);

        static bool SameProvenance<T>(ImmutableArray<T>? first, ImmutableArray<T>? second) where T : IEquatable<T>
        {
            return first == second || first is { } before && second is { } after && before.AsSpan().SequenceEqual(after.AsSpan());
        }
    }

    private NativeBattleSceneCaptureSample RetainSceneCapture(NativeBattleSceneCapture capture, NativeBattleLogicalCommandReference command, ushort? texturePage)
    {
        capture = capture with { SampleCoordinates = null };
        capture.Validate();
        PublishImage();
        if (sceneCaptureSamples.TryGetValue(capture, out var retained) && ReferenceEquals(retained.Owner, Textures))
        {
            return retained.Sample with { Palette = RetainScenePalette(command, texturePage, Textures) };
        }
        ImmutableArray<int>.Builder snapshots = ImmutableArray.CreateBuilder<int>();
        for (int left = 0; left < capture.Width; left += 256)
        {
            int width = Math.Min(256, capture.Width - left);
            byte[] data = new byte[checked(width * capture.Height * 2)];
            for (int y = 0; y < capture.Height; y++)
            {
                Textures.ReadVramInto(2 * ((capture.Y + y) * 1024 + capture.X + left), data.AsSpan(y * width * 2, width * 2));
            }
            NativeBattlePcTextureWindowPixels pixels = new(capture.X + left, capture.Y, width, capture.Height, data.ToImmutableArray());
            pixels.Validate();
            snapshots.Add(textureSnapshots.Count);
            textureSnapshots.Add(pixels);
        }
        NativeBattleSceneCaptureSample sample = new(capture, snapshots.ToImmutable());
        sceneCaptureSamples[capture] = (Textures, sample);
        return sample with { Palette = RetainScenePalette(command, texturePage, Textures) };

    }

    private ImmutableArray<ushort> RetainScenePalette(NativeBattleLogicalCommandReference command, ushort? texturePage, NativeBattleEffectTextureState textureSource)
    {
        ushort page = texturePage ?? throw new InvalidDataException("Scene sampling requires its executed texture page.");
        int depth = page >> 7 & 3;
        if (depth == 3)
        {
            throw new NotSupportedException("Scene sampling requires a supported native texture depth.");
        }
        int length = depth == 0 ? 16 : depth == 1 ? 256 : 0;
        ushort clut = unchecked((ushort)(command.WordSpan[2] >> 16));
        int x = (clut & 63) * 16;
        int y = (clut & 0x7FFF) >> 6;
        if (sceneCapturePalettes.TryGetValue((clut, length), out var priorPalette) && ReferenceEquals(priorPalette.Owner, textureSource))
        {
            return priorPalette.Palette;
        }
        if (length > 0 && (x > 1024 - length || y >= 512))
        {
            throw new InvalidDataException("Scene sampling requires a complete native palette.");
        }
        ImmutableArray<ushort>.Builder palette = ImmutableArray.CreateBuilder<ushort>(length);
        for (int index = 0; index < length; index++)
        {
            palette.Add(textureSource.ReadVramWord(x + index, y));
        }
        ImmutableArray<ushort> retainedPalette = palette.MoveToImmutable();
        if (scenePaletteContents.TryGetValue(retainedPalette, out ImmutableArray<ushort> canonicalPalette))
        {
            retainedPalette = canonicalPalette;
        }
        else
        {
            scenePaletteContents.Add(retainedPalette, retainedPalette);
        }
        sceneCapturePalettes[(clut, length)] = (textureSource, retainedPalette);
        return retainedPalette;
    }

    private sealed class ScenePaletteContentComparer : IEqualityComparer<ImmutableArray<ushort>>
    {
        internal static readonly ScenePaletteContentComparer Instance = new();

        public bool Equals(ImmutableArray<ushort> first, ImmutableArray<ushort> second)
        {
            return first.AsSpan().SequenceEqual(second.AsSpan());
        }

        public int GetHashCode(ImmutableArray<ushort> palette)
        {
            HashCode hash = new();
            hash.Add(palette.Length);
            foreach (ushort word in palette)
            {
                hash.Add(word);
            }
            return hash.ToHashCode();
        }
    }

    public void EndBatch()
    {
        lastModelTexture = default;
        validatedGlobalCache = null;
        ResetRetainedModelPixels();
        PublishImage();
        state = state with { Environment = NativeSoftwareDrawingEnvironment.EndBatch45D080(state.Environment), SceneCapture = null };
    }

    private void ExecuteState(NativeBattleLogicalCommandReference command)
    {
        if (command.WordSpan.Length != 1)
        {
            throw new InvalidDataException("Native drawing state command requires its single DWORD.");
        }
        uint value = command.WordSpan[0];
        switch (command.Opcode)
        {
            case 0xE1:
                PrepareTexturePage(unchecked((ushort)value));
                break;
            case 0xE3:
                PublishCurrentEnvironment(NativeSoftwareDrawingEnvironment.WriteE345BA30(state.Environment, value), command.SceneCapture is { Kind: NativeBattleSceneCaptureKind.SourceEnvironment } capture ? capture : null);
                break;
            case 0xE4:
                NativeSoftwareEnvironmentUpdate update = NativeSoftwareDrawingEnvironment.WriteE445BA60(state.Environment, value);
                PublishCurrentEnvironment(update.State, state.SceneCapture);
                if (update.Invalidation is { } rectangle)
                {
                    NativeBattleEffectTextureState priorTextures = Textures;
                    PublishImage();
                    Cache = (Cache ?? throw new NotSupportedException("Native E4 requires its retained PC texture cache.")).Invalidate464850(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom, priorTextures);
                }
                break;
            case 0xE5:
                PublishCurrentEnvironment(NativeSoftwareDrawingEnvironment.WriteE545BAD0(state.Environment, value), state.SceneCapture);
                break;
        }
    }

    private void PublishCurrentEnvironment(NativeSoftwareDrawingEnvironmentState environment, NativeBattleSceneCapture? capture)
    {
        NativeSoftwareDrawingEnvironmentBuffers buffers = state.EnvironmentBuffers ?? throw new NotSupportedException("Native state commands require their retained DRAWENV global owner.");
        ImmutableArray<byte> current = buffers.CurrentGlobal ?? throw new NotSupportedException("Native state commands require the actual complete current DRAWENV record.");
        buffers.Validate();
        NativeSoftwareEnvironmentDerived derived = environment.Derived ?? throw new NotSupportedException("Native state commands require their recalculated environment outputs.");
        Span<byte> fields = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16LittleEndian(fields, unchecked((ushort)environment.TopLeftX!.Value));
        BinaryPrimitives.WriteUInt16LittleEndian(fields[2..], unchecked((ushort)environment.TopLeftY!.Value));
        BinaryPrimitives.WriteUInt16LittleEndian(fields[4..], derived.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(fields[6..], derived.Height);
        BinaryPrimitives.WriteUInt16LittleEndian(fields[8..], unchecked((ushort)environment.OffsetX!.Value));
        BinaryPrimitives.WriteUInt16LittleEndian(fields[10..], unchecked((ushort)environment.OffsetY!.Value));
        if (!fields.SequenceEqual(current.AsSpan(0, fields.Length)))
        {
            byte[] updated = current.ToArray();
            fields.CopyTo(updated);
            buffers = buffers with { CurrentGlobal = ImmutableCollectionsMarshal.AsImmutableArray(updated) };
        }
        state = state with { Environment = environment, EnvironmentBuffers = buffers, SceneCapture = capture };
    }

    private void ExecuteImageTransfer(NativeBattleLogicalCommandReference command)
    {
        if (command.WordSpan.Length != 4)
        {
            throw new InvalidDataException("Native image transfer requires its four payload DWORDs.");
        }
        PublishImage();
        NativeBattleEffectTextureState priorTextures = Textures;
        ImmutableArray<NativeBattleSceneCopyRegion>? priorSceneCopies = Textures.SceneCopies;
        byte[] packet = new byte[20];
        for (int index = 0; index < command.WordSpan.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4 + index * 4), command.WordSpan[index]);
        }
        image ??= Textures.ReadVram();
        imageChanged = true;
        NativeSoftwareImageTransfer.Transfer45BB00(image, packet, (left, top, right, bottom) =>
        {
            PublishTransferredImage(left, top, right, bottom);
            Cache = (Cache ?? throw new NotSupportedException("Native image transfer requires its retained texture cache.")).Invalidate464850(left, top, right, bottom, priorTextures);
        });
        int sourceX = (int)(command.WordSpan[1] & 1023);
        int sourceY = (int)(command.WordSpan[1] >> 16 & 511);
        int destinationX = (int)(command.WordSpan[2] & 1023);
        int destinationY = (int)(command.WordSpan[2] >> 16 & 511);
        int width = Math.Min(Math.Min((int)(command.WordSpan[3] & 65535), 1024 - sourceX), 1024 - destinationX);
        int height = Math.Min(Math.Min((int)(command.WordSpan[3] >> 16), 512 - sourceY), 512 - destinationY);
        NativeBattleEffectVramCopy copy = new((short)sourceX, (short)sourceY, (short)width, (short)height, (short)destinationX, (short)destinationY);
        ImmutableArray<NativeBattleSceneCopyRegion>? sceneCopies = NativeBattleSceneCopyProvenance.Copy(priorSceneCopies, copy);
        if (width > 0 && height > 0 && command.SceneCapture is { Kind: NativeBattleSceneCaptureKind.Copy } capture)
        {
            NativeBattleSceneCopyRegion region = new(capture, destinationX, destinationY, width, height, sourceX - capture.CopySourceX, sourceY - capture.CopySourceY);
            region.Validate();
            sceneCopies = NativeBattleSceneCopyProvenance.Overwrite(sceneCopies, destinationX, destinationY, width, height);
            sceneCopies = (sceneCopies ?? []).Add(region);
        }
        Textures = Textures with { SceneCopies = sceneCopies };
    }

    private void PublishTransferredImage(int left, int top, int right, int bottom)
    {
        if (!imageChanged || image is null)
        {
            return;
        }
        Textures.Validate();
        int first = image.Length;
        int end = 0;
        Span<byte> previous = stackalloc byte[1024 * 2];
        // The preceding full flush makes the transfer's clamped destination its only possible changed region.
        if (right >= left && bottom >= top)
        {
            int rowBytes = (right - left + 1) * 2;
            for (int row = top; row <= bottom; row++)
            {
                int offset = 2 * (row * 1024 + left);
                Span<byte> before = previous[..rowBytes];
                Textures.ReadVramInto(offset, before);
                ReadOnlySpan<byte> after = image.AsSpan(offset, rowBytes);
                if (after.SequenceEqual(before))
                {
                    continue;
                }
                int rowFirst = 0;
                while (after[rowFirst] == before[rowFirst])
                {
                    rowFirst++;
                }
                if (first == image.Length)
                {
                    first = offset + rowFirst;
                }
                int rowEnd = rowBytes;
                while (after[rowEnd - 1] == before[rowEnd - 1])
                {
                    rowEnd--;
                }
                end = offset + rowEnd;
            }
        }
        if (end > first)
        {
            PublishVramSpan(first, image.AsSpan(first, end - first));
        }
        imageChanged = false;
    }

    private void PublishVramSpan(int offset, ReadOnlySpan<byte> bytes)
    {
        if (isolateVramWrites)
        {
            // Software writes target global VRAM. Model banks supply read-only pixels and immutable cache records.
            var modelBanks = Textures.PresentationTextures;
            Textures = NativeBattleStorageSnapshots.Fork(Textures with { PresentationTextures = null }) with { PresentationTextures = modelBanks };
            isolateVramWrites = false;
        }
        Textures = Textures.PublishVramSpan(offset, bytes);
    }

    private void PublishImage()
    {
        if (!imageChanged || image is null)
        {
            return;
        }
        byte[] previous = Textures.ReadVram();
        int first = 0;
        while (first < image.Length && image[first] == previous[first])
        {
            first++;
        }
        int end = image.Length;
        while (end > first && image[end - 1] == previous[end - 1])
        {
            end--;
        }
        if (end > first)
        {
            PublishVramSpan(first, image.AsSpan(first, end - first));
        }
        imageChanged = false;
    }
}
