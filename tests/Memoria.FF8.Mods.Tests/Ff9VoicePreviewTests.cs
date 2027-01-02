using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Memoria.FF9.Formats;

namespace Memoria.FF8.Mods.Tests;

public sealed class Ff9VoicePreviewTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StagedPreviewOnlyExposesTheSelectedVorbisRange(bool container)
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("preview-");
        try
        {
            string archive = Path.Combine(temporary.FullName, "voice.zip");
            string path = "StreamingAssets/Assets/Resources/Sounds/Voices/US/3/va_19" + (container ? ".akb.bytes" : ".ogg");
            byte[] ogg = new byte[58];
            "OggS"u8.CopyTo(ogg);
            ogg[26] = 1;
            ogg[27] = 30;
            "\x01vorbis"u8.CopyTo(ogg.AsSpan(28));
            ogg[39] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(ogg.AsSpan(40), 44100);
            byte[] bytes = new byte[AkbAudio.PayloadOffset + ogg.Length + 6];
            "AKB2"u8.CopyTo(bytes);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), bytes.Length);
            bytes[0xe2] = 2;
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0xe6), 44100);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0xe8), ogg.Length);
            ogg.CopyTo(bytes, AkbAudio.PayloadOffset);
            using (ZipArchive package = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                using Stream target = package.CreateEntry(path).Open();
                target.Write(container ? bytes : ogg);
            }
            string mods = Path.Combine(temporary.FullName, "Mods");
            ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(mods), mods, "FFIX/US/test", junctionSupported: false);
            const string xml = "<ModCatalog><Mod><Name>Speech</Name><InstallationPath>Speech</InstallationPath><Version>1.0</Version><DownloadFormat/><DownloadUrl>https://example.invalid/speech.zip</DownloadUrl></Mod></ModCatalog>";
            RemoteModEntry entry = Assert.Single(Ff9ModCatalog.Parse(Encoding.UTF8.GetBytes(xml), out _));
            CancellationToken token = TestContext.Current.CancellationToken;
            ModPackageInstallPlan plan = await installer.InspectAsync(archive, entry, token);
            using ModPreviewDocument preview = await installer.OpenPreviewAsync(plan, token);
            ModPreviewEntry line = Assert.Single(preview.Entries, item => item.Id == path);
            Assert.True(line.IsMedia);
            using ModPreviewMediaSources media = await preview.OpenMediaAsync(line, new(temporary.FullName), token);
            Assert.Null(media.Before);
            Assert.False(media.Video);
            if (media.After.Segment is { } segment)
            {
                Assert.Equal(ogg.Length, segment.Length);
                using FileStream stream = File.OpenRead(segment.Path);
                stream.Position = segment.Offset;
                byte[] actual = new byte[ogg.Length];
                stream.ReadExactly(actual);
                Assert.Equal(ogg, actual);
            }
            else
            {
                Assert.Equal(ogg, media.After.Read!());
            }
        }
        finally
        {
            temporary.Delete(true);
        }
    }
}
