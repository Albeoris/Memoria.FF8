using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

[Flags]
public enum NativeCommandSeal : byte
{
    None = 0,
    Item = 0x01,
    Magic = 0x02,
    GuardianForce = 0x04,
    Draw = 0x08,
    CommandAbility = 0x10,
    LimitBreak = 0x20,
    Resurrection = 0x40,
    Save = 0x80
}

/// <summary>Saved options DWORD1CFE73C and the twelve physical mapping bytes1CFE740.</summary>
public sealed record NativeInputConfiguration([property: JsonRequired] string InitOutSha256, [property: JsonRequired] uint Options, [property: JsonRequired] ImmutableArray<byte> ButtonMap)
{
    public const string OriginalInitHash = "4D0D23473AB54AC078B0C77A1672D970BF51E7824BAC1724027B5766B706C9EA";
    /// <summary>Native1CFF6E8 is published with this high BYTE by52CA90/51E910/51E990/51E9C0.</summary>
    [JsonIgnore]
    public byte CommandRestrictions => unchecked((byte)(Options >> 24));

    [JsonIgnore]
    public NativeCommandSeal CommandSeals => (NativeCommandSeal)CommandRestrictions;

    [JsonIgnore]
    public bool ExperienceDisabled => unchecked((byte)(Options >> 8)) == 1;

    public NativeInputConfiguration WithExperienceDisabled(bool disabled)
    {
        return this with { Options = (Options & 0xFFFF00FFu) | (disabled ? 0x100u : 0u) };
    }

    public byte? BattleMessageSpeed { get; init; }
    public byte? NativeBattleSpeedByte { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? FieldMessageSpeedByte { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? SoundVolume { get; init; }

    public void Validate()
    {
        if (!NativeInitialData.IsFingerprint(InitOutSha256) || (Options & 0x00FF00FF) != 0x00020001 || unchecked((byte)(Options >> 8)) > 1 || ButtonMap.IsDefault || ButtonMap.Length != 12 || !ButtonMap.SequenceEqual(Enumerable.Range(1, 12).Select(value => (byte)value)))
        {
            throw new InvalidDataException("Native options require the supported template mapping, a supported Scan or experience setting, and the original command seals.");
        }
    }

    public ushort Map(ushort raw)
    {
        Validate();
        return Project(raw, Options, ButtonMap);
    }

    public ushort RawForMappedPulse(ushort mapped)
    {
        Validate();
        return InvertPulse(mapped, Options, ButtonMap);
    }

    public static ushort InvertPulse(ushort mapped, uint options, IReadOnlyList<byte> map)
    {
        if (map is null || map.Count != 12)
        {
            throw new InvalidDataException("Native input inverse requires twelve actual mapping bytes.");
        }
        if ((options & 0x20) == 0)
        {
            return mapped;
        }
        ushort raw = 0;
        for (int target = 0; target < 16; target++)
        {
            ushort bit = (ushort)(1 << target);
            if ((mapped & bit) == 0)
            {
                continue;
            }
            ushort[] sources = Enumerable.Range(0, 16).Select(source => (ushort)(1 << source)).Where(source => Project(source, options, map) == bit).ToArray();
            if (sources.Length != 1)
            {
                throw new NotSupportedException("Logical input pulse has no unique native physical source in the current mapping.");
            }
            raw |= sources[0];
        }
        return raw;
    }

    /// <summary>Pure4A2D60 kernel;476882/476892 explicitly narrow its result to an unsignedWORD.</summary>
    public static ushort Project(ushort raw, uint options, IReadOnlyList<byte> map)
    {
        if (map is null || map.Count != 12)
        {
            throw new InvalidDataException("Native input remapping requires twelve actual mapping bytes.");
        }
        if ((options & 0x20) == 0)
        {
            return raw;
        }
        uint result = (uint)(raw & 0xF000);
        for (int bit = 0; bit < 12; bit++)
        {
            if ((raw & (1 << bit)) != 0 && map[bit] != 0)
            {
                result |= 1u << ((map[bit] - 1) & 31);
            }
        }
        return unchecked((ushort)result);
    }
}
