using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

/// <summary>A monochrome frame whose rows use bit zero for the leftmost pixel.</summary>
public readonly record struct ChocoboWorldBitmap(int Width, int Height, ImmutableArray<uint> Rows);

/// <summary>Read-only snapshots of selected presentation resources.</summary>
public sealed class ChocoboWorldPresentationAssets
{
    private readonly ImmutableDictionary<int, ChocoboWorldBitmap> frames;
    private readonly ImmutableDictionary<int, ImmutableArray<byte>> waves;

    internal ChocoboWorldPresentationAssets(ImmutableDictionary<int, ChocoboWorldBitmap> frames, ImmutableDictionary<int, ImmutableArray<byte>> waves)
    {
        this.frames = frames;
        this.waves = waves;
    }

    public bool TryGetFrame(int id, out ChocoboWorldBitmap frame) => frames.TryGetValue(id, out frame);
    public bool TryGetWave(int id, out ImmutableArray<byte> wave) => waves.TryGetValue(id, out wave);

    internal static ChocoboWorldPresentationAssets? Overlay(ChocoboWorldPresentationAssets? original, IEnumerable<EncodedResource> selected)
    {
        var frames = (original?.frames ?? ImmutableDictionary<int, ChocoboWorldBitmap>.Empty).ToBuilder();
        var waves = (original?.waves ?? ImmutableDictionary<int, ImmutableArray<byte>>.Empty).ToBuilder();
        foreach (EncodedResource resource in selected)
        {
            if (ChocoboWorldPresentationResource.TryFrameId(resource.Key, out int frameId))
            {
                byte[] bytes = ReadResource(resource, ChocoboWorldPresentationResource.FrameBytes);
                ImmutableArray<uint>.Builder rows = ImmutableArray.CreateBuilder<uint>(ChocoboWorldPresentationResource.FrameSize);
                for (int row = 0; row < ChocoboWorldPresentationResource.FrameSize; row++)
                {
                    rows.Add(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(row * sizeof(uint))));
                }
                frames[frameId] = new(ChocoboWorldPresentationResource.FrameSize, ChocoboWorldPresentationResource.FrameSize, rows.MoveToImmutable());
            }
            else if (ChocoboWorldPresentationResource.TryWaveId(resource.Key, out int waveId))
            {
                byte[] bytes = ReadResource(resource, ChocoboWorldPresentationResource.MaximumWaveBytes);
                waves[waveId] = ImmutableArray.CreateRange(bytes);
            }
        }
        return frames.Count == 0 && waves.Count == 0 ? null : new(frames.ToImmutable(), waves.ToImmutable());
    }

    private static byte[] ReadResource(EncodedResource resource, int maximumBytes)
    {
        using Stream input = resource.Content.OpenRead();
        if (!input.CanSeek || input.Length > maximumBytes)
        {
            throw new InvalidDataException($"Invalid Chocobo World resource {resource.Content.Provenance}.");
        }
        byte[] bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        ChocoboWorldPresentationResource.Validate(resource.Key, bytes);
        return bytes;
    }
}

public sealed partial class GameAssets
{
    /// <summary>Resolves published presentation replacements and any recognized game installation resources.</summary>
    public ChocoboWorldPresentationAssets? ReadChocoboWorldPresentationAssets()
    {
        ChocoboWorldPresentationAssets? original = resources.Source.Edition == GameDataEdition.Classic ? NativeChocoboWorldPresentationReader.TryRead(Path.Combine(GameDirectory, "Chocobo_EN.exe")) : null;
        return ChocoboWorldPresentationAssets.Overlay(original, resources.CaptureEncodedResources());
    }
}
