using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9BattleEffectCatalogTests(ITestOutputHelper output)
{
    [Fact]
    public void InstalledEffectShaderPassesPreservePageChannelsAndBlend()
    {
        using Ff9Resources resources = new(InstalledCatalogPath());
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        Ff9BattleEffectMemory memory = new();
        nint texel = Marshal.AllocHGlobal(sizeof(short));
        try
        {
            Marshal.WriteInt16(texel, 0x2040);
            memory.Transfer(0, 0, 1, 1, texel, store: false);
        }
        finally
        {
            Marshal.FreeHGlobal(texel);
        }

        PixelImage image = new(PsxTexturePage.Size, PsxTexturePage.Size);
        PsxTexturePage.DecodeRgba32(memory, 0x180, 0xffff, MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
        foreach ((string pass, int red, int green, int blue) in new[] { ("SFX_OPA_G", 64, 32, 0), ("SFX_ADD_G", 192, 160, 128), ("SFX_SUB_G", 64, 96, 128) })
        {
            foreach (bool textured in new[] { false, true })
            {
                string name = textured ? pass + "T" : pass;
                TriangleMaterial material = UnityRenderState.From(resources.ReadShaderPass(name)).Material with { Texture = textured ? image : null };
                Vector4 color = textured ? Vector4.One : new Vector4(64 / 255f, 32 / 255f, 0, 1);
                Vector2 uv = new(0.5f / PsxTexturePage.Size);
                TriangleVertex a = new(Vector2.Zero, 1, 1, uv, color);
                TriangleVertex b = new(new Vector2(32, 0), 1, 1, uv, color);
                TriangleVertex c = new(new Vector2(0, 32), 1, 1, uv, color);
                renderer.Begin(16, 16, new Vector4(128 / 255f, 128 / 255f, 128 / 255f, 1));
                renderer.Draw(a, b, c, material);
                renderer.End();
                foreach (Microsoft.Xna.Framework.Color pixel in GpuTestDevice.Read(renderer.Target))
                {
                    Assert.True(Math.Abs(pixel.R - red) <= 1 && Math.Abs(pixel.G - green) <= 1 && Math.Abs(pixel.B - blue) <= 1, $"{name} produced {pixel}.");
                }
                device.Device.Present();
            }
        }
    }

    [Fact]
    public void InstalledModelBanksDecodeEveryMotionAndTexturePage()
    {
        using Ff9Resources resources = new(InstalledCatalogPath());
        int banks = 0;
        for (int id = 0; id < resources.BattleEffectStyles.Length; id++)
        {
            if (resources.ReadBattleEffect(id) is not byte[] data)
            {
                continue;
            }

            foreach (PsgModelBank bank in BattleEffectArchive.Read(data).Groups.SelectMany(group => group.ReadModels()))
            {
                banks++;
                foreach (PsgPage page in bank.Pages)
                {
                    Assert.Equal(PsxTexturePage.Size * PsxTexturePage.Size * 4, bank.Textures.DecodeRgba32(page.Page, page.Palette).Length);
                }
                foreach (PshMotion motion in bank.Motions)
                {
                    Assert.Equal(bank.Model.Bones.Length, motion.Bones);
                    for (int frame = 0; frame < motion.Frames; frame++)
                    {
                        Assert.True(float.IsFinite(motion.Translation(frame).LengthSquared()));
                        for (int bone = 0; bone < motion.Bones; bone++)
                        {
                            Assert.True(float.IsFinite(motion.Rotation(frame, bone).LengthSquared()));
                        }
                    }
                }
            }
        }
        Assert.True(banks > 0);
    }

    [Fact]
    public void InstalledEffectReplacesUnpopulatedPagesWithArenaAndActorImages()
    {
        using Ff9Resources resources = new(InstalledCatalogPath());
        IReadOnlyDictionary<EffectPageKey, EffectTexture> pages = resources.ReadEffectTextures(938, 435) ?? throw new InvalidDataException("Missing replacement pages.");
        Assert.Equal(9, pages.Count);
        Assert.Equal("image9", pages[new EffectPageKey(0x8a, 0x3800)].Image.Name);
        Assert.Equal("image10", pages[new EffectPageKey(0x8c, 0x3840)].Image.Name);
        Assert.Equal("image0", pages[new EffectPageKey(0x8e, 0x3900)].Image.Name);
        int[] sheets = [2, 0, 1, 1, 0, 0];
        for (int i = 0; i < sheets.Length; i++)
        {
            Assert.Equal($"geo_mon_b3_199_{sheets[i]:D2}", pages[new EffectPageKey(0x80 + i, 0)].Image.Name);
        }
        foreach (var image in pages.Values.Select(binding => binding.Image).Distinct())
        {
            for (int mip = 0; mip < image.MipCount; mip++)
            {
                int bytes = checked(4 * Math.Max(1, image.Width >> mip) * Math.Max(1, image.Height >> mip));
                Assert.Equal(bytes, image.DecodeRgba32(mip).Length);
            }
        }
    }

    private static string InstalledCatalogPath()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path) && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_CATALOG") == "1", "Select an installed FFIX effect catalog.");
        return path!;
    }

    private sealed record Source(int Battle, int Routine, BattleEffectCue Cue);

    private sealed class Batch(Ff9Resources resources, GpuTestDevice? device)
    {
        private const int ReferenceFormation = 305;
        private readonly Dictionary<int, Source> sources = [];
        private readonly Dictionary<int, BattleAttack> spells = [];
        private readonly HashSet<int> items = [];
        private readonly GameProgress progress = new();

        internal void Index()
        {
            PartyState.Initialize(resources.Party, progress);
            progress.Party.Slots = [0, 1, 2, 3];
            foreach (BattleAttack spell in resources.Party.Abilities)
            {
                spells.TryAdd(spell.VisualId, spell);
                if (spell.SecondaryVisualId > 0)
                {
                    spells.TryAdd(spell.SecondaryVisualId, spell);
                }
            }
            foreach (ItemEffect item in resources.Party.ItemEffects)
            {
                items.Add((int)(item.Command >> 8 & 511));
            }
            foreach (int battle in resources.BattleIds.Order())
            {
                foreach (BattleAttack attack in resources.LoadBattle(battle).Scene.Attacks)
                {
                    if (attack.VisualId != 0)
                    {
                        spells.TryAdd(attack.VisualId, attack);
                    }
                    if (attack.SecondaryVisualId > 0)
                    {
                        spells.TryAdd(attack.SecondaryVisualId, attack);
                    }
                }
                ReadOnlySpan<byte> table = resources.BattleSequence(battle).Span;
                int count = BinaryPrimitives.ReadUInt16LittleEndian(table[4..]);
                for (int routine = 0; routine < count; routine++)
                {
                    BattleVisualSequence script = BattleVisualSequence.Read(table, routine);
                    foreach (BattleEffectCue cue in script.Effects)
                    {
                        sources.TryAdd(cue.Id, new(battle, routine, cue));
                    }
                }
            }
        }

        internal string DescribeRequest(int id)
        {
            sources.TryGetValue(id, out Source? source);
            return $"{resources.ReadBattleEffect(id)?.Length ?? 0} {source?.Battle} {source?.Routine} {spells.ContainsKey(id)} {items.Contains(id)}";
        }

        internal bool Unreferenced(int id)
        {
            return !sources.ContainsKey(id) && !spells.ContainsKey(id) && !items.Contains(id) && resources.ReadBattleEffect(id) == null;
        }

        internal string Run(int id)
        {
            byte[]? data = resources.ReadBattleEffect(id);
            int models = 0;
            int attachments = 0;
            if (data != null)
            {
                BattleEffectArchive archive = BattleEffectArchive.Read(data);
                foreach (BattleEffectGroup group in archive.Groups)
                {
                    models += group.ReadModels().Count();
                    attachments += group.ReadAttachments().Count();
                    _ = group.ReadTextureBank();
                }
            }
            bool party = spells.TryGetValue(id, out BattleAttack? spell);
            sources.TryGetValue(id, out Source? source);
            int formation = source?.Battle ?? ReferenceFormation;
            Ff9Battle battle = new(resources.LoadBattle(formation), progress, resources.Party, new byte[2048], 1, pattern: 0);
            battle.Tick();
            bool enemy = source != null;
            int slot = enemy ? 4 : 0;
            int target = enemy ? 1 : 16;
            BattleEffectCue cue = source?.Cue ?? new BattleEffectCue(id, Flags: items.Contains(id) ? (byte)2 : spell?.Program == 63 ? (byte)4 : (byte)0);
            BattleAction action = new(0, source == null ? BattleActionKind.Spell : BattleActionKind.ScriptSequence, slot, target, source?.Routine ?? 0, spell?.Program ?? 0, 0, false, false);
            BattlePerformance performance;
            if (source != null)
            {
                performance = new BattlePerformance(battle, action, null, new Ff9Battle.Command(action.Kind, slot, target, action.Ability));
            }
            else
            {
                Ff9BattleEffectNative native = new(resources, battle.Rig, battle, action, cue);
                IReadOnlyList<Ff9BattleEffectFrame> captured = native.Capture(null, 0);
                BattleAction guard = new(0, BattleActionKind.Defend, 0, 1, 0, 0, 0, false, false);
                performance = new(battle, guard, null, new Ff9Battle.Command(guard.Kind, 0, 1, 0));
                performance.Effects.Add(new BattlePerformance.Playback(id, 0, native.Overlay, native.TargetSlot, native.Target, captured));
            }
            BattlePerformance.Playback playback = performance.Effects.First(item => item.EffectId == id);
            IReadOnlyList<Ff9BattleEffectFrame> frames = playback.Frames;
            Performance.SetValue(battle, performance);
            using Ff9BattleRenderer renderer = new(resources, () => device == null ? new Sink() : new GpuTriangleRenderer(device.Device));
            using Sink sink = new();
            using GpuTriangleRenderer? gpu = device == null ? null : new GpuTriangleRenderer(device.Device);
            uint[] pixels = new uint[320 * 220];
            uint[] previous = new uint[pixels.Length];
            int visible = 0;
            int changed = 0;
            long packets = 0;
            for (int i = 0; i < frames.Count; i++)
            {
                Ff9BattleEffectFrame frame = frames[i];
                Assert.Equal(13, frame.Camera.Length);
                packets += frame.Depths.Length;
                if (frame.Camera.Any(value => !float.IsFinite(value)))
                {
                    throw new InvalidDataException($"Non-finite camera at {i}.");
                }
                Frame.SetValue(battle, playback.Start + i + 1);
                performance.ObserveScreen(battle);
                if (gpu == null)
                {
                    renderer.Draw(sink, battle, 320, 220);
                }
                else
                {
                    renderer.Draw(gpu, battle, 320, 220);
                    device!.Device.SetRenderTarget(null);
                    gpu.Target.GetData(pixels);
                    device.Device.Present();
                    if (pixels.AsSpan().ContainsAnyExcept(pixels[0]))
                    {
                        visible++;
                    }
                    if (i > 0 && !pixels.AsSpan().SequenceEqual(previous))
                    {
                        changed++;
                    }
                    (pixels, previous) = (previous, pixels);
                }
            }
            Assert.NotEmpty(frames);
            if (gpu != null)
            {
                Assert.True(visible > 0 && changed > 0, "The battle scene remained blank or static.");
            }
            else
            {
                Assert.True(sink.Triangles > 0 && sink.Textured > 0, "Missing battle geometry or textures.");
            }
            return $"{(playback.Overlay ? "overlay" : "resident")} {(source == null ? party ? "party" : "other" : "enemy")} {formation} {frames.Count} {packets} {sink.Triangles} {sink.Textured} {models} {attachments} {visible} {changed}";
        }
    }

    private static readonly PropertyInfo Performance = typeof(Ff9Battle).GetProperty("Performance", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly PropertyInfo Frame = typeof(Ff9Battle).GetProperty(nameof(Ff9Battle.Frame))!;

    [Fact]
    public async Task InstalledBattleEffectCatalog()
    {
        using Ff9Resources resources = new(InstalledCatalogPath());
        int count = resources.BattleEffectStyles.Length;
        int batchSize = Environment.GetEnvironmentVariable("MEMORIA_FF9_EFFECT_GPU") == "1" ? 16 : 64;
        List<string> results = [];
        foreach (int[] batch in Enumerable.Range(0, count).Chunk(batchSize))
        {
            results.AddRange(await RunWorker(batch, TestContext.Current.CancellationToken));
        }

        Assert.Equal(Enumerable.Range(0, count), results.Select(row => int.Parse(row.Split(' ')[1])));
        string[] completed = results.Where(row => row.StartsWith("done ")).ToArray();
        Assert.NotEmpty(completed);
        output.WriteLine($"Completed {completed.Length} of {count} records, {completed.Sum(row => int.Parse(row.Split(' ')[5]))} frames.");
        foreach (string row in results.Except(completed))
        {
            output.WriteLine(row);
        }
    }

    private static async Task<string[]> RunWorker(int[] selection, CancellationToken cancellationToken)
    {
        string report = Path.GetTempFileName();
        try
        {
            string executable = Path.ChangeExtension(typeof(Ff9BattleEffectCatalogTests).Assembly.Location, ".exe");
            ProcessStartInfo info = new(executable)
            {
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "--filter-method", "*" + nameof(InstalledCatalogWorker) }
            };
            info.Environment["MEMORIA_FF9_EFFECT_SELECTION"] = string.Join(',', selection);
            info.Environment["MEMORIA_FF9_EFFECT_REPORT"] = report;
            using Process worker = Process.Start(info) ?? throw new InvalidOperationException("Could not start the FFIX effect worker.");
            try
            {
                Task<string> stdout = worker.StandardOutput.ReadToEndAsync(cancellationToken);
                Task<string> stderr = worker.StandardError.ReadToEndAsync(cancellationToken);
                while (!worker.HasExited)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(report) > TimeSpan.FromSeconds(90))
                    {
                        throw new TimeoutException($"FFIX effect worker stalled after {File.ReadLines(report).LastOrDefault() ?? "startup"}.");
                    }
                }
                string[] rows = await File.ReadAllLinesAsync(report, cancellationToken);
                string[] errors = rows.Where(row => row.StartsWith("error ")).ToArray();
                Assert.True(worker.ExitCode == 0 && errors.Length == 0, $"Worker failed after {rows.LastOrDefault()}. {string.Join(Environment.NewLine, errors)} {await stdout} {await stderr}");
                return rows.Where(row => !row.StartsWith("start ")).ToArray();
            }
            finally
            {
                if (!worker.HasExited)
                {
                    worker.Kill(entireProcessTree: true);
                    await worker.WaitForExitAsync(CancellationToken.None);
                }
            }
        }
        finally
        {
            File.Delete(report);
        }
    }

    [Fact]
    public void InstalledCatalogWorker()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? selection = Environment.GetEnvironmentVariable("MEMORIA_FF9_EFFECT_SELECTION");
        string? report = Environment.GetEnvironmentVariable("MEMORIA_FF9_EFFECT_REPORT");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path) && !string.IsNullOrEmpty(selection) && !string.IsNullOrEmpty(report), "Select an installed FFIX effect batch.");
        SetErrorMode(3);
        using Ff9Resources resources = new(path!);
        using GpuTestDevice? device = Environment.GetEnvironmentVariable("MEMORIA_FF9_EFFECT_GPU") == "1" ? new() : null;
        Batch batch = new(resources, device);
        batch.Index();
        List<string> failures = [];
        foreach (int id in selection!.Split(',').Select(int.Parse))
        {
            File.AppendAllText(report!, $"start {id} {batch.DescribeRequest(id)}\n");
            try
            {
                string metrics = batch.Run(id);
                File.AppendAllText(report!, $"done {id} {metrics}\n");
            }
            catch (FileNotFoundException) when (batch.Unreferenced(id))
            {
                File.AppendAllText(report!, $"empty {id} No overlay, resident flag or battle reference.\n");
            }
            catch (InvalidDataException error) when (error.InnerException is TimeoutException && batch.Unreferenced(id))
            {
                File.AppendAllText(report!, $"blocked {id} Unreferenced resident script. {Describe(error)}\n");
            }
            catch (Exception error)
            {
                string problem = $"error {id} {Describe(error)}";
                File.AppendAllText(report!, problem + "\n");
                failures.Add(problem);
            }
        }
        Assert.Empty(failures);
    }

    [DllImport("kernel32")]
    private static extern uint SetErrorMode(uint mode);

    private static string Describe(Exception error)
    {
        Exception cause = error.GetBaseException();
        return $"{cause.GetType().Name} {cause.Message.ReplaceLineEndings(" ")} {new StackTrace(cause).GetFrame(0)?.GetMethod()?.Name}";
    }

    private sealed class Sink : ITriangleRenderer, IFramebufferCaptureRenderer, IDisposable
    {
        internal long Triangles;
        internal long Textured;
        private int pixels = 320 * 220;

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            pixels = checked(width * height);
        }

        public bool TryCaptureArgb(out uint[] image)
        {
            image = new uint[pixels];
            Array.Fill(image, 0xff4080c0u);
            return true;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Triangles++;
            if (material.Texture is { } texture)
            {
                Textured++;
                if (texture.Width <= 0 || texture.Height <= 0 || texture.Pixels.Length != checked(texture.Width * texture.Height))
                {
                    throw new InvalidDataException("Invalid texture dimensions.");
                }
            }
            if (!Valid(a) || !Valid(b) || !Valid(c) || !float.IsFinite(material.MinimumAlpha) || !float.IsFinite(material.AlphaMultiplier))
            {
                throw new InvalidDataException("Non-finite vertex or shader input.");
            }
        }

        private static bool Valid(in TriangleVertex vertex)
        {
            return float.IsFinite(vertex.Position.X) && float.IsFinite(vertex.Position.Y) && float.IsFinite(vertex.Depth) && float.IsFinite(vertex.ReciprocalW) &&
                float.IsFinite(vertex.Uv.X) && float.IsFinite(vertex.Uv.Y) && float.IsFinite(vertex.Color.X) && float.IsFinite(vertex.Color.Y) && float.IsFinite(vertex.Color.Z) && float.IsFinite(vertex.Color.W);
        }

        public void End()
        {
        }

        public void Dispose()
        {
        }
    }
}
