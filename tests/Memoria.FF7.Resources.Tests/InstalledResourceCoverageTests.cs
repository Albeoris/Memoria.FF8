using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

/// <summary>Opt-in reader coverage for a complete user-selected installation; contains no original game data.</summary>
public sealed class InstalledResourceCoverageTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("ja")]
    public void InstalledResourceReadersCoverSelectedLanguage(string language)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select installed FFVII resources for the resource reader inventory.");
        string[] available = Ff7Installation.AvailableLanguages(root!).ToArray();
        Assert.SkipWhen(language != "en" && !available.Contains(language), "This installed language is unavailable.");
        Ff7Installation installation = Ff7Installation.Discover(root!, language);
        List<string> failures = [];
        void Check(string name, Action action)
        {
            try
            {
                action();
                Console.WriteLine($"{language}: {name}: opened");
            }
            catch (Exception exception)
            {
                failures.Add($"{name}: {exception.GetType().Name}: {exception.Message}");
            }
        }

        Check("all declared resource roles", () => Assert.Equal(Enum.GetValues<Ff7ResourceRole>(), installation.Resources.Select(resource => resource.Role).Order()));
        foreach (Ff7ResourceLocation location in installation.Resources.Where(resource => resource.Path.EndsWith(".lgp", StringComparison.OrdinalIgnoreCase)))
        {
            Check(location.Role.ToString(), () =>
            {
                using LgpArchive archive = LgpArchive.Open(location.Path);
                Assert.NotEmpty(archive.Entries);
                byte[] prefix = new byte[1];
                foreach (LgpEntry entry in archive.Entries)
                {
                    Assert.Contains(entry, archive.Find(entry.FullPath));
                    if (entry.Length > 0)
                    {
                        archive.ReadEntryPrefix(entry, prefix);
                    }
                }
                Console.WriteLine($"{language}: {location.Role}: {archive.Entries.Count} indexed/readable members");
            });
        }
        Check("kernel and initial data", () =>
        {
            Assert.Equal(27, KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path)).Count);
            _ = Ff7InitialGameData.Load(installation);
            _ = Ff7KernelTextResources.Load(installation);
            _ = Ff7BattleCommandResources.Load(installation);
            _ = Ff7MateriaResources.LoadRecords(installation);
            _ = Ff7ShopResources.Load(installation);
        });
        Check("all scene formations", () =>
        {
            IReadOnlyList<SceneFormation> scenes = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
            Assert.Equal(1024, scenes.Count);
            foreach (SceneFormation formation in scenes)
            {
                _ = SceneBattleData.Read(formation);
            }
        });
        Check("field and character model", () =>
        {
            Ff7FieldResources field = Ff7FieldResources.Load(installation, "md1stin");
            Assert.NotEmpty(field.Scripts.Entities);
            Assert.NotEmpty(field.Walkmesh);
            Assert.NotEmpty(field.Background.Textures);
            using LgpArchive characters = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
            foreach (PcFieldModelDescriptor descriptor in field.Models.Models)
            {
                Ff7FieldModelResources model = Ff7FieldModelResources.Load(characters, descriptor);
                Assert.NotEmpty(model.Geometry);
                foreach (PcFieldAnimation animation in model.Animations.Values)
                {
                    Assert.NotEmpty(animation.Frames);
                    _ = animation.Frames[0];
                }
            }
        });
        foreach (int world in new[] { 0, 2, 3 })
        {
            Check($"world {world} map/events/field table", () =>
            {
                using Ff7WorldResources resources = Ff7WorldResources.Load(installation, world);
                Assert.NotEmpty(resources.ReadEvents().Functions);
                Assert.NotEmpty(resources.ReadFieldTable().Entries);
                for (int block = 0; block < resources.Map.BlockCount; block++)
                {
                    for (int mesh = 0; mesh < 16; mesh++)
                    {
                        _ = resources.Map.ReadMesh(block, mesh);
                    }
                }
            });
        }
        Check("battle model and arena", () =>
        {
            using LgpArchive battle = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
            byte[] Read(string name) => battle.ReadEntry(Assert.Single(battle.Find(name)));
            _ = BattleModelData.Read(Read("rtaa"), Read("rtda"));
            _ = BattleActionBank.Read(Read("rtab"));
            Assert.NotEmpty(Ff7BattleArenaResources.Load(battle, 0).Geometry);
            _ = Ff7BattleShadowResources.Load(installation, 0);
            foreach (byte layout in new byte[] { 0, 2, 3 })
            {
                _ = Ff7BattleCameraResources.Load(installation, layout);
            }
        });
        Check("font/menu/credits", () =>
        {
            Ff7FontResources font = Ff7FontResources.Load(installation);
            _ = font.GetGlyph(0x21);
            if (font.Japanese)
            {
                for (int bank = 0; bank < 6; bank++)
                {
                    _ = font.ReadJapaneseAtlas(bank);
                }
            }
            Assert.NotEmpty(Ff7MenuResources.Load(installation).Textures);
            Assert.NotEmpty(Ff7EndingCredits.Load(installation).Rows);
        });
        Check("minigame archives and native tables", () =>
        {
            Assert.NotEmpty(Ff7CondorResources.Load(installation).TerrainCells);
            Assert.NotEmpty(Ff7SubmarineResources.Load(installation).RouteNodes);
            using Ff7ChocoboResources shortCourse = Ff7ChocoboResources.Load(installation, true, out _);
            using Ff7ChocoboResources longCourse = Ff7ChocoboResources.Load(installation, false, out _);
            _ = Ff7HighwayResources.Load(installation, false);
            _ = Ff7HighwayResources.Load(installation, true);
            _ = Ff7SnowboardResources.LoadStory(installation);
            foreach (string path in Directory.EnumerateFiles(Path.Combine(installation.DataDirectory, "minigame"), "*.lgp"))
            {
                using LgpArchive archive = LgpArchive.Open(path);
                Assert.NotEmpty(archive.Entries);
                _ = archive.ReadEntry(archive.Entries[0]);
            }
        });
        Check("sound descriptors and sample payloads", () =>
        {
            using FileStream format = File.OpenRead(installation.GetRequired(Ff7ResourceRole.SoundIndex).Path);
            using FileStream data = File.OpenRead(installation.GetRequired(Ff7ResourceRole.SoundData).Path);
            int active = 0;
            int unused = 0;
            int index = 0;
            byte[] descriptor = new byte[42];
            while (format.Position < format.Length)
            {
                format.ReadExactly(descriptor);
                int extra = BinaryPrimitives.ReadUInt16LittleEndian(descriptor.AsSpan(24)) == 2 ? BinaryPrimitives.ReadUInt16LittleEndian(descriptor.AsSpan(40)) : 0;
                format.Position += extra;
                if (BinaryPrimitives.ReadUInt32LittleEndian(descriptor) == 0)
                {
                    unused++;
                }
                else
                {
                    Assert.NotEmpty(Ff7SoundResources.Read(installation, index).WaveBytes);
                    active++;
                }
                index++;
            }
            Assert.Equal(format.Length, format.Position);
            Assert.True(active > 0);
            Console.WriteLine($"{language}: sound: {active} active samples read; {unused} native unused slots");
        });
        Check("MIDI timelines and music files", () =>
        {
            Ff7PcExecutableData native = Ff7PcExecutableData.Load(installation);
            using LgpArchive midi = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MidiArchive).Path);
            List<string> absentMidi = [];
            List<string> absentMusic = [];
            for (int track = 1; track < native.MusicNames.Count; track++)
            {
                string name = native.MusicNames[track].ToLowerInvariant();
                if (midi.Find(name + ".mid").Count == 0)
                {
                    absentMidi.Add($"{track}:{name}");
                }
                _ = Ff7NativeMusicTimeline.Load(installation, track, native);
                string path = Ff7MusicResources.ResolvePath(installation, name);
                if (!File.Exists(path))
                {
                    absentMusic.Add($"{track}:{name}");
                    continue;
                }
                using FileStream stream = File.OpenRead(path);
                byte[] header = new byte[4];
                stream.ReadExactly(header);
                Assert.Equal(Path.GetExtension(path) == ".wav" ? "RIFF"u8.ToArray() : "OggS"u8.ToArray(), header);
            }
            Assert.Equal(new[] { "15:sato", "65:wind", "88:sensui", "97:heart" }, absentMidi);
            Assert.Empty(absentMusic);
            Console.WriteLine($"{language}: absent MIDI slots: {string.Join(',', absentMidi)}; absent music slots: {string.Join(',', absentMusic)}");
        });
        Check("referenced movies and cameras", () =>
        {
            Ff7PcExecutableData native = Ff7PcExecutableData.Load(installation);
            List<string> absent = [];
            int opened = 0;
            int cameraTables = 0;
            foreach ((int disc, int count) in new[] { (1, 54), (2, 61), (3, 30) })
            {
                for (int movie = 0; movie < count; movie++)
                {
                    Ff7MovieResources resources = Ff7MovieResources.Load(installation, movie, native, disc);
                    if (!File.Exists(resources.Path))
                    {
                        absent.Add($"{disc}:{movie}:{Path.GetFileName(resources.Path)}");
                        continue;
                    }
                    using FileStream stream = File.OpenRead(resources.Path);
                    byte[] header = new byte[12];
                    stream.ReadExactly(header);
                    if (header.AsSpan(0, 4).SequenceEqual("RIFF"u8))
                    {
                        Assert.Equal("AVI "u8.ToArray(), header[8..]);
                    }
                    else
                    {
                        Assert.Equal(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }, header[..4]);
                    }
                    opened++;
                    if (resources.Cameras is not null)
                    {
                        Assert.NotEmpty(resources.Cameras);
                        cameraTables++;
                    }
                }
            }
            Assert.Equal(new[] { "1:1:fship2n.avi", "1:19:moriya.avi", "2:1:fship2n.avi", "2:19:moriya.avi", "3:1:fship2n.avi", "3:19:moriya.avi" }, absent);
            Assert.Equal(139, opened);
            Assert.Equal(132, cameraTables);
            Console.WriteLine($"{language}: movies: {opened} referenced videos opened, {cameraTables} camera tables decoded; absent slots: {string.Join(',', absent)}");
        });
        Check("native executable tables", () => Assert.Equal(512, Ff7PcExecutableData.Load(installation).NativeSinCos.Count));
        Assert.True(failures.Count == 0, $"{language} installed reader failures:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }
}
