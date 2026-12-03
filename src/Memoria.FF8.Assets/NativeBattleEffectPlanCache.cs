using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Persists the effect entry and initializer plan decoded from the authenticated native image.</summary>
public sealed class NativeBattleEffectPlanCache
{
    private const int Format = 1;
    private const int EffectCount = 400;
    private const int MaximumBytes = 64 * 1024;
    private readonly string directory;
    private readonly Guid readerVersion;
    private readonly object gate = new();
    private string? loadedHash;
    private ImmutableArray<NativeBattleEffectBinding> loadedPlan;

    public NativeBattleEffectPlanCache(string directory) : this(directory, typeof(NativeBattleEffectCatalogReader).Module.ModuleVersionId)
    {
    }

    internal NativeBattleEffectPlanCache(string directory, Guid readerVersion)
    {
        this.directory = directory;
        this.readerVersion = readerVersion;
    }

    internal ImmutableArray<NativeBattleEffectBinding> Read(IGameNativeImageSource image)
    {
        string hash = image.SourceHash;
        if (!NativeFieldRuntimeProfile.IsSupportedImage(hash))
        {
            throw new NotSupportedException("Native effect entry bindings require an authenticated supported image.");
        }
        return Read(hash, () => NativeBattleEffectCatalogReader.Read(image));
    }

    internal ImmutableArray<NativeBattleEffectBinding> Read(string hash, Func<ImmutableArray<NativeBattleEffectBinding>> build)
    {
        lock (gate)
        {
            if (loadedHash == hash)
            {
                return loadedPlan;
            }
            string path = Path.Combine(directory, "native-effect-plan.bin");
            if (!TryRead(path, hash, out ImmutableArray<NativeBattleEffectBinding> plan))
            {
                plan = build();
                TryPublish(path, hash, plan);
            }
            loadedHash = hash;
            loadedPlan = plan;
            return plan;
        }
    }

    private bool TryRead(string path, string hash, out ImmutableArray<NativeBattleEffectBinding> plan)
    {
        plan = default;
        try
        {
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length is <= SHA256.HashSizeInBytes or > MaximumBytes)
            {
                return false;
            }
            byte[] data = new byte[(int)file.Length];
            file.ReadExactly(data);
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            int payloadLength = data.Length - digest.Length;
            SHA256.HashData(data.AsSpan(0, payloadLength), digest);
            if (!digest.SequenceEqual(data.AsSpan(payloadLength)))
            {
                return false;
            }
            using MemoryStream payload = new(data, 0, payloadLength, writable: false);
            using BinaryReader reader = new(payload, Encoding.UTF8);
            if (reader.ReadInt32() != Format || new Guid(reader.ReadBytes(16)) != readerVersion || reader.ReadString() != hash)
            {
                return false;
            }
            ImmutableArray<NativeBattleEffectBinding>.Builder bindings = ImmutableArray.CreateBuilder<NativeBattleEffectBinding>(EffectCount);
            for (ushort effect = 1; effect <= EffectCount; effect++)
            {
                uint entry = reader.ReadUInt32();
                uint initializer = reader.ReadUInt32();
                bool? isRet = initializer == 0 ? null : reader.ReadBoolean();
                int count = reader.ReadByte();
                if (initializer == 0 && count != 0)
                {
                    return false;
                }
                NativeBattleEffectInitializerResource? resource = count == 1 ? ReadResource(reader) : null;
                bindings.Add(new(effect, entry, initializer)
                {
                    InitializerIsRet = isRet,
                    InitializerResource = resource,
                    InitializerResources = count > 1 ? ReadResources(reader, count) : null,
                    CasterRelativeModels = ReadOperands(reader),
                    AuthoredModelOperands = ReadOperands(reader)
                });
            }
            if (payload.Position != payload.Length)
            {
                return false;
            }
            plan = bindings.MoveToImmutable();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            return false;
        }
    }

    private void TryPublish(string path, string hash, ImmutableArray<NativeBattleEffectBinding> plan)
    {
        string? temporary = null;
        try
        {
            using MemoryStream payload = new();
            using BinaryWriter writer = new(payload, Encoding.UTF8, leaveOpen: true);
            writer.Write(Format);
            writer.Write(readerVersion.ToByteArray());
            writer.Write(hash);
            foreach (NativeBattleEffectBinding binding in plan)
            {
                writer.Write(binding.Entry);
                writer.Write(binding.Initializer);
                if (binding.Initializer != 0)
                {
                    writer.Write(binding.InitializerIsRet!.Value);
                }
                if (binding.InitializerResources is { } resources)
                {
                    writer.Write(checked((byte)resources.Length));
                    foreach (NativeBattleEffectInitializerResource resource in resources)
                    {
                        WriteResource(writer, resource);
                    }
                }
                else
                {
                    writer.Write((byte)(binding.InitializerResource is null ? 0 : 1));
                    if (binding.InitializerResource is { } resource)
                    {
                        WriteResource(writer, resource);
                    }
                }
                WriteOperands(writer, binding.CasterRelativeModels);
                WriteOperands(writer, binding.AuthoredModelOperands);
            }
            writer.Flush();
            if (payload.Length > MaximumBytes - SHA256.HashSizeInBytes)
            {
                return;
            }
            Span<byte> bytes = payload.GetBuffer().AsSpan(0, (int)payload.Length);
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(bytes, digest);
            Directory.CreateDirectory(directory);
            temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (FileStream output = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Write(digest);
            }
            File.Move(temporary, path, overwrite: true);
            temporary = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
        }
        finally
        {
            if (temporary is not null)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                {
                }
            }
        }
    }

    private static NativeBattleEffectInitializerResource ReadResource(BinaryReader reader)
    {
        return new(reader.ReadString(), reader.ReadUInt32());
    }

    private static ImmutableArray<NativeBattleEffectInitializerResource> ReadResources(BinaryReader reader, int count)
    {
        ImmutableArray<NativeBattleEffectInitializerResource>.Builder resources = ImmutableArray.CreateBuilder<NativeBattleEffectInitializerResource>(count);
        for (int index = 0; index < count; index++)
        {
            resources.Add(ReadResource(reader));
        }
        return resources.MoveToImmutable();
    }

    private static void WriteResource(BinaryWriter writer, NativeBattleEffectInitializerResource resource)
    {
        writer.Write(resource.Name);
        writer.Write(resource.GlobalAddress);
    }

    private static ImmutableArray<byte> ReadOperands(BinaryReader reader)
    {
        int count = reader.ReadByte();
        if (count == 0)
        {
            return [];
        }
        byte[] bytes = reader.ReadBytes(count);
        if (bytes.Length != count)
        {
            throw new EndOfStreamException();
        }
        return ImmutableArray.CreateRange(bytes);
    }

    private static void WriteOperands(BinaryWriter writer, ImmutableArray<byte> values)
    {
        writer.Write(checked((byte)values.Length));
        writer.Write(values.AsSpan());
    }
}
