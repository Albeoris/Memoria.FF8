using Memoria.FF7.Events;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    private const int AutoPlayFieldSourceBudget = 2 * 1024 * 1024;
    private readonly Dictionary<ushort, AutoPlayFieldSource> autoPlayFieldSources = [];
    private readonly Queue<ushort> autoPlayFieldSourceAdmission = [];
    private int autoPlayFieldSourceBytes;

    private sealed class AutoPlayFieldSource(byte[] scripts, byte[] triggers, byte[] walkmesh)
    {
        private PcFieldScripts? parsedScripts;
        private PcFieldTriggers? parsedTriggers;
        private FieldProgram? program;

        internal int SourceBytes { get; } = checked(scripts.Length + triggers.Length + walkmesh.Length + 128);
        internal PcFieldScripts Scripts => parsedScripts ??= PcFieldScripts.Read(scripts);
        internal PcFieldTriggers Triggers => parsedTriggers ??= PcFieldTriggers.Read(triggers);
        internal FieldProgram Program => program ??= FieldProgram.FromPcScripts(Scripts);
        internal IReadOnlyList<PcWalkmeshTriangle> ReadWalkmesh() => PcFieldWalkmesh.Read(walkmesh);
    }

    private AutoPlayFieldSource? ReadAutoPlayFieldSource(ushort field, bool allowMissing = false)
    {
        if (autoPlayFieldSources.TryGetValue(field, out AutoPlayFieldSource? retained))
        {
            return retained;
        }

        IReadOnlyList<LgpEntry> entries = fields.Find(mapList[field]);
        if (allowMissing && entries.Count == 0)
        {
            return null;
        }
        PcFieldFile file = PcFieldFile.ReadCompressed(fields.ReadEntry(entries.Single()));
        AutoPlayFieldSource source = new(file.GetSection(PcFieldSectionKind.ScriptAndText).ToArray(), file.GetSection(PcFieldSectionKind.TriggersAndGateways).ToArray(), file.GetSection(PcFieldSectionKind.Walkmesh).ToArray());
        if (source.SourceBytes <= AutoPlayFieldSourceBudget)
        {
            while (autoPlayFieldSourceBytes > AutoPlayFieldSourceBudget - source.SourceBytes)
            {
                ushort oldest = autoPlayFieldSourceAdmission.Dequeue();
                autoPlayFieldSourceBytes -= autoPlayFieldSources[oldest].SourceBytes;
                autoPlayFieldSources.Remove(oldest);
            }
            autoPlayFieldSources.Add(field, source);
            autoPlayFieldSourceAdmission.Enqueue(field);
            autoPlayFieldSourceBytes += source.SourceBytes;
        }
        return source;
    }
}
