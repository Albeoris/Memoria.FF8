using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Remastered;

public sealed partial class RemasteredGameDataSource : ITextureAuthoringResourceSource
{
    public bool IsTextureAuthoringSource { get; private set; }
    public int RetainedTextureAuthoringArchiveCount => IsTextureAuthoringSource ? ArchiveCacheUsage.Count : 0;
    public long RetainedTextureAuthoringArchiveBytes => IsTextureAuthoringSource ? ArchiveCacheUsage.Bytes : 0;

    internal (int Count, long Bytes, long Opens, long ContentBytesRead) ArchiveCacheUsage
    {
        get
        {
            lock (archiveGate)
            {
                return (archives.NestedCount, archives.NestedBytes, archives.NestedOpens, archives.NestedContentBytesRead);
            }
        }
    }

    internal void ConfigureTextureAuthoringCache()
    {
        IsTextureAuthoringSource = true;
    }

    public void ReleaseTextureAuthoringArchives()
    {
        lock (archiveGate)
        {
            if (!IsTextureAuthoringSource)
            {
                throw new InvalidOperationException("Only independent authoring sources may release their archive units.");
            }
            archives.ClearNested();
        }
    }
}
