using System.Buffers.Binary;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

namespace Memoria.FF8.App.Tests;

internal static class LinkedCaster
{
    internal static Ff7SessionSave WithSupport(Ff7Installation installation, Ff7Session source, bool summon, byte support)
    {
        Ff7SessionSave saved = source.Capture();
        var kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        byte[] materia = kernel[8].Data.ToArray();
        int[] ids = Enumerable.Range(0, materia.Length / 20).ToArray();
        int master = ids.Single(id => (materia[id * 20 + 13] & 15) == (summon ? 12 : 10));
        int linked = ids.Single(id => materia[id * 20 + 14] == support && (materia[id * 20 + 13] & 15) == 5);
        Ff7CharacterState[] members = saved.Progress.Characters.ToArray();
        byte[] record = members[0].NativeRecord.ToArray();
        record[15] = 0;
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), (uint)master);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), (uint)linked);
        members[0] = members[0] with { NativeRecord = record };
        return saved with { Progress = saved.Progress with { Characters = members } };
    }
}
