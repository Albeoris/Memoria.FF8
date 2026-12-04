using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public enum NativeBattleSamplerTransition
{
    Retain,
    OpaqueQueued0,
    OpaqueQueued1,
    OpaqueQueued2,
    OpaqueMaterialChange,
    BeginSemiTransparent,
    SemiTransparentMaterialChange
}

public enum NativeBattleSamplerAddress
{
    Repeat,
    ClampToEdge,
    LegacyClamp
}

public enum NativeBattleSamplerAllocation
{
    Unknown,
    PrimaryIndexed,
    BattleAtlas,
    PngRepeat,
    PngClampToEdge
}

public readonly record struct NativeBattleSamplerResidentResource(int Slot, int Variant, int Identity);

/// <summary>Facts belonging to the selected texture, independent of registration and draw order.</summary>
public readonly record struct NativeBattleSamplerBinding(NativeBattleSamplerAllocation Allocation, int? VramType = null, int? Page = null, bool? AlternateEligible = null, bool? LocalLinear = null)
{
    public bool AlternateSystemEnabled { get; init; } = true;
    public uint? LowHalfSize { get; init; }
    public uint? HighHalfSize { get; init; }
    public int? ActiveResource { get; init; }
    public ImmutableArray<NativeBattleSamplerResidentResource> ResidentResources { get; init; }
    public bool? PrimaryHandlePresent { get; init; }

    public static NativeBattleSamplerBinding ForDirectFile(NativeBattleSamplerAllocation allocation, int category)
    {
        if (category is < 0 or > 0x3D)
        {
            return new(allocation);
        }
        bool eligible = category is not (0 or 0x30 or 0x31 or 0x32 or 0x38 or 0x39 or 0x3B or 0x3C or 0x3D);
        bool linear = category is 1 or 2 or (>= 8 and <= 23) or 28 or 29;
        return new(allocation, AlternateEligible: eligible, LocalLinear: linear);
    }

    public static NativeBattleSamplerBinding ForVram(NativeBattleSamplerAllocation allocation, int type, int? page, bool? eligible = null, bool? carriedLinear = false)
    {
        return type switch
        {
            0x0B or 0x13 => new(allocation, type, page, eligible, false),
            0x23 or 0x39 => new(allocation, type, page, true, carriedLinear),
            0x1C => new(allocation, type, page, true, true),
            _ => new(allocation, type, page, eligible)
        };
    }
}

public readonly record struct NativeBattleSamplerDecision(NativeBattleSamplerAllocation Allocation, bool? Linear, bool? RebindPrimary)
{
    public NativeBattleSamplerAddress? Address => Allocation switch
    {
        NativeBattleSamplerAllocation.PrimaryIndexed or NativeBattleSamplerAllocation.PngRepeat => NativeBattleSamplerAddress.Repeat,
        NativeBattleSamplerAllocation.PngClampToEdge => NativeBattleSamplerAddress.ClampToEdge,
        NativeBattleSamplerAllocation.BattleAtlas => NativeBattleSamplerAddress.LegacyClamp,
        _ => null
    };

    public bool IsResolved => Linear.HasValue && Address.HasValue && RebindPrimary.HasValue;
}

/// <summary>Remastered's retained filter byte. Start one instance for each ordered submission.</summary>
public struct NativeBattleSamplerState
{
    public bool? PassLinear { get; private set; }

    private readonly record struct Material(int Row, int Slot, int Blend, bool Quad, bool SpriteTile);
    private Material? semiMaterial;
    private bool inSemiTransparentPass;

    public void ApplyDraw(byte pass, byte opcode, NativeBattlePrimitiveDrawMode mode)
    {
        if (pass == 0 || opcode is >= 0xE1 and <= 0xE6)
        {
            return;
        }
        if (pass == 2 && !inSemiTransparentPass)
        {
            Apply(NativeBattleSamplerTransition.BeginSemiTransparent);
            inSemiTransparentPass = true;
        }
        bool texturedPolygon = opcode is >= 0x24 and <= 0x3F && (opcode & 4) != 0;
        bool texturedRectangle = (opcode & 0xFD) is 0x64 or 0x74 or 0x7C;
        if (pass == 1)
        {
            // The ordinary polygon helper enqueues the returned slot material in group 1.
            // Its other two material entries are distinct and require an explicit draw fact.
            if ((texturedPolygon || texturedRectangle) && (opcode & 2) == 0 && mode.TextureSelection is not null && mode.SamplerUsesSpriteTileCache != true)
            {
                Apply(NativeBattleSamplerTransition.OpaqueQueued1);
            }
            return;
        }
        if (pass != 2 || (opcode & 2) == 0)
        {
            return;
        }
        if (!texturedPolygon && !texturedRectangle)
        {
            // These flat primitives submit a separate material in the immediate pass.
            if ((opcode & 0xE4) == 0x20 || (opcode & 0xFD) is 0x40 or 0x50 or 0x60 or 0x68)
            {
                semiMaterial = null;
            }
            return;
        }

        NativeBattlePcTextureWindowSelection? window = mode.TextureSelection;
        Material? material = window is null ? null : new(window.Row, window.Slot, mode.BlendMode.GetValueOrDefault(), texturedRectangle || (opcode & 8) != 0, texturedRectangle && mode.SamplerUsesSpriteTileCache == true);
        if (material is null || semiMaterial != material)
        {
            Apply(NativeBattleSamplerTransition.SemiTransparentMaterialChange, opcode);
        }
        semiMaterial = material;
    }

    public void Apply(NativeBattleSamplerTransition transition, byte opcode = 0, bool standardFilterEnabled = true)
    {
        switch (transition)
        {
            case NativeBattleSamplerTransition.Retain:
                break;
            case NativeBattleSamplerTransition.OpaqueQueued0:
            case NativeBattleSamplerTransition.OpaqueQueued2:
                PassLinear = false;
                break;
            case NativeBattleSamplerTransition.OpaqueQueued1:
            case NativeBattleSamplerTransition.OpaqueMaterialChange:
            case NativeBattleSamplerTransition.BeginSemiTransparent:
                PassLinear = standardFilterEnabled;
                break;
            case NativeBattleSamplerTransition.SemiTransparentMaterialChange:
                if (opcode is >= 0x64 and <= 0x7E)
                {
                    PassLinear = false;
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(transition));
        }
    }

    public readonly NativeBattleSamplerDecision Resolve(NativeBattleSamplerBinding binding, float? firstTextureCoordinate = null)
    {
        bool? eligible = binding.AlternateSystemEnabled & binding.AlternateEligible;
        bool? linear = PassLinear | (eligible & binding.LocalLinear);
        bool? rebind = false;
        if (binding.VramType is 0x0B or 0x13)
        {
            rebind = eligible & binding.PrimaryHandlePresent & CanRebindPrimary(binding, firstTextureCoordinate);
        }
        if (rebind == true)
        {
            return new(NativeBattleSamplerAllocation.PrimaryIndexed, true, true);
        }
        if (rebind is null)
        {
            return new(binding.Allocation == NativeBattleSamplerAllocation.PrimaryIndexed ? binding.Allocation : NativeBattleSamplerAllocation.Unknown, linear == true ? true : null, null);
        }
        return new(binding.Allocation, linear, false);
    }

    private static bool? CanRebindPrimary(NativeBattleSamplerBinding binding, float? coordinate)
    {
        if (binding.Page is null)
        {
            return null;
        }
        if (binding.Page is 13 or 14 or 15)
        {
            bool? low = binding.LowHalfSize is uint lowHalf ? lowHalf < 1000 : null;
            bool? high = binding.HighHalfSize is uint highHalf ? highHalf < 1000 : null;
            return coordinate is float value ? (value < 0.5f ? low : high) : low == high ? low : null;
        }

        bool? upperHalf = coordinate is float half ? half >= 0.5f : null;
        return binding.Page switch
        {
            24 => upperHalf & ResourceMatches(binding, 29, 0, [0x59]),
            27 => upperHalf & (ResourceMatches(binding, 29, 0, [0xD9, 0x146]) | ResourceMatches(binding, 27, 2, [0x3DE])),
            28 => (upperHalf & ResourceMatches(binding, 29, 0, [0x5E, 0xCC, 0x122, 0x73, 0xCA, 0x8B]))
                | ((coordinate is float edge ? edge >= 0.96875f : (bool?)null) & ResourceMatches(binding, 29, 0, [0xCB])),
            29 => upperHalf & ResourceMatches(binding, 29, 0, [0x384, 0x385, 0x386]),
            _ => false
        };
    }

    private static bool? ResourceMatches(NativeBattleSamplerBinding binding, int slot, int variant, ReadOnlySpan<int> identities)
    {
        if (binding.ActiveResource is int identity && identities.Contains(identity))
        {
            return true;
        }
        if (!binding.ResidentResources.IsDefault)
        {
            foreach (NativeBattleSamplerResidentResource resource in binding.ResidentResources)
            {
                if (resource.Slot == slot && resource.Variant == variant && identities.Contains(resource.Identity))
                {
                    return true;
                }
            }
        }
        return binding.ActiveResource.HasValue && !binding.ResidentResources.IsDefault ? false : null;
    }
}
