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
        Microsoft.Xna.Framework.Color[] pixels = new Microsoft.Xna.Framework.Color[16 * 16];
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
                ReadFrame(device, renderer, pixels);
                foreach (Microsoft.Xna.Framework.Color pixel in pixels)
                {
                    Assert.True(Math.Abs(pixel.R - red) <= 1 && Math.Abs(pixel.G - green) <= 1 && Math.Abs(pixel.B - blue) <= 1, $"{name} produced {pixel}.");
                }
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

    private static void ReadFrame<T>(GpuTestDevice device, GpuTriangleRenderer gpu, T[] pixels) where T : struct
    {
        device.Device.SetRenderTarget(null);
        // Submit this frame before reading it. A pending draw can otherwise
        // return the previous target contents during consecutive GPU checks.
        device.Device.Present();
        gpu.Target.GetData(pixels);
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
        private readonly Dictionary<int, int> items = [];
        private readonly Dictionary<int, int> casters = [];

        internal void Index()
        {
            PartyCatalog catalog = resources.Party;
            for (int preset = 0; preset < 8; preset++)
            {
                foreach (int command in catalog.Menus[preset].Concat(catalog.TranceMenus[preset].Take(2)))
                {
                    foreach (int ability in catalog.Commands[command].Abilities)
                    {
                        BattleAttack spell = catalog.Abilities[ability];
                        casters.TryAdd(spell.VisualId, preset);
                        if (spell.SecondaryVisualId > 0)
                        {
                            casters.TryAdd(spell.SecondaryVisualId, preset);
                        }
                    }
                }
            }
            foreach (BattleAttack spell in resources.Party.Abilities)
            {
                spells.TryAdd(spell.VisualId, spell);
                if (spell.SecondaryVisualId > 0)
                {
                    spells.TryAdd(spell.SecondaryVisualId, spell);
                }
            }
            foreach ((int index, ItemEffect item) in catalog.ItemEffects.Index())
            {
                if (item.Program != 0)
                {
                    items.TryAdd((int)(item.Command >> 8 & 511), catalog.Items.Length - catalog.ItemEffects.Length + index);
                }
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
            return $"{resources.ReadBattleEffect(id)?.Length ?? 0} {source?.Battle} {source?.Routine} {spells.ContainsKey(id)} {items.ContainsKey(id)}";
        }

        internal bool Unreferenced(int id)
        {
            return !sources.ContainsKey(id) && !spells.ContainsKey(id) && !items.ContainsKey(id) && resources.ReadBattleEffect(id) == null;
        }

        private int PrepareActor(GameProgress progress, int id)
        {
            PartyCatalog catalog = resources.Party;
            PartyState.Initialize(catalog, progress);
            PartyState party = progress.Party;
            party.Slots = [0, 1, 2, 3];
            // Physical attacks use different skeletons and weapon joints for each model.
            int serial = id switch
            {
                >= 100 and <= 118 => id - 100,
                200 => 0,
                273 => 1,
                19 => 14,
                119 => 15,
                20 => 16,
                _ => -1
            };
            int member = serial switch
            {
                0 or 1 => 0,
                2 => 1,
                >= 3 and <= 6 => 2,
                7 or 8 => 3,
                9 => 5,
                10 or 11 => 6,
                12 => 4,
                13 => 7,
                14 => 5,
                15 => 6,
                16 or 17 => 7,
                18 => 8,
                _ => casters.GetValueOrDefault(id)
            };
            if (member >= 4)
            {
                party.Slots[0] = member;
            }
            if (member is >= 5 and <= 7 && serial < 14)
            {
                party.Join(catalog, member, false, member, catalog.Categories[member], member);
            }
            if (serial >= 0)
            {
                PartyMember actor = party.Members[member];
                actor.SerialId = serial;
                if (serial is 1 or 4 or 6 or 11)
                {
                    int shape = serial == 1 ? 2 : 7;
                    actor.Equipment[0] = Array.FindIndex(catalog.Items, item => item.Shape == shape);
                }
            }
            return Array.IndexOf(party.Slots, member);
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
            spells.TryGetValue(id, out BattleAttack? spell);
            sources.TryGetValue(id, out Source? source);
            int formation = source?.Battle ?? ReferenceFormation;
            GameProgress progress = new();
            int caster = PrepareActor(progress, source == null ? id : -1);
            Ff9Battle battle = new(resources.LoadBattle(formation), progress, resources.Party, new byte[2048], 1, pattern: 0);
            battle.Tick();
            int slot = source != null ? 4 : caster;
            int target = source != null ? 1 : 16;
            int ability = source?.Routine ?? 0;
            BattleActionKind kind = source != null ? BattleActionKind.ScriptSequence : BattleActionKind.Spell;
            if (source == null)
            {
                if (id is >= 100 and <= 118)
                {
                    kind = BattleActionKind.Attack;
                }
                else if (id is 19 or 20 or 119 or 200 or 273)
                {
                    kind = BattleActionKind.Steal;
                }
                else if (items.TryGetValue(id, out int item))
                {
                    kind = BattleActionKind.Item;
                    ability = item;
                    ItemEffect effect = resources.Party.ItemEffects[item - resources.Party.Items.Length + resources.Party.ItemEffects.Length];
                    target = (effect.Command & 16) != 0 ? 1 << slot : 16;
                }
                else if (spell != null && casters.ContainsKey(id))
                {
                    var targets = Ff9BattleProfile.Targets(spell);
                    target = targets.Allies ? 1 << slot : 16;
                    if (spell.Cursor == 12)
                    {
                        target = battle.ActiveMask;
                    }
                    else if (spell.Cursor is 6 or 7 or 8 or 11 || spell.Cursor == 3 && id == spell.VisualId)
                    {
                        target = battle.ActiveMask & (targets.Allies ? 15 : 240);
                    }
                }
            }
            BattleAction action = new(0, kind, slot, target, ability, spell?.Program ?? 0, 0, false, false);
            BattlePerformance performance;
            bool impact;
            if (kind != BattleActionKind.Spell)
            {
                performance = new BattlePerformance(battle, action, null, new Ff9Battle.Command(action.Kind, slot, target, action.Ability));
                impact = performance.HasCalculation;
            }
            else
            {
                BattleEffectCue cue = new(id, Flags: spell?.Program == 63 ? (byte)4 : (byte)0);
                Ff9BattleEffectNative native = new(resources, battle.Rig, battle, action, cue);
                IReadOnlyList<Ff9BattleEffectFrame> captured = native.Capture(null, 0);
                impact = native.Impacts.Count != 0;
                BattleAction guard = new(0, BattleActionKind.Defend, 0, 1, 0, 0, 0, false, false);
                performance = new(battle, guard, null, new Ff9Battle.Command(guard.Kind, 0, 1, 0));
                performance.Effects.Add(new BattlePerformance.Playback(id, 0, native.Overlay, native.TargetSlot, native.Target, captured));
            }
            BattlePerformance.Playback playback = performance.Effects.First(item => item.EffectId == id);
            string route = source != null ? "enemy" : kind == BattleActionKind.Spell ? "direct" : kind.ToString();
            return Render(battle, performance, playback, $"{route} {formation}", models, attachments, impact);
        }

        private string Render(Ff9Battle battle, BattlePerformance performance, BattlePerformance.Playback playback, string request, int models, int attachments, bool impact)
        {
            IReadOnlyList<Ff9BattleEffectFrame> frames = playback.Frames;
            Performance.SetValue(battle, performance);
            using Ff9BattleRenderer renderer = new(resources, () => device == null ? new Sink() : new GpuTriangleRenderer(device.Device));
            using Sink sink = new();
            using GpuTriangleRenderer? gpu = device == null ? null : new GpuTriangleRenderer(device.Device);
            using Ff9BattleRenderer? reference = device == null ? null : new Ff9BattleRenderer(resources, () => new GpuTriangleRenderer(device.Device));
            int index = performance.Effects.IndexOf(playback);
            BattlePerformance.Playback? withoutPackets = gpu == null ? null : playback with
            {
                Frames = frames.Select(frame => frame with { Packets = [], Depths = [], WritesArea = false, Ground = null, SamplesScreen = false }).ToArray()
            };
            uint[] pixels = new uint[gpu == null ? 0 : 320 * 220];
            uint[] previous = new uint[pixels.Length];
            uint[] baseline = new uint[pixels.Length];
            int visible = 0;
            int changed = 0;
            int contribution = 0;
            int peakPixels = 0;
            int cameraChanges = 0;
            long packets = 0;
            for (int i = 0; i < frames.Count; i++)
            {
                Ff9BattleEffectFrame frame = frames[i];
                Assert.Equal(13, frame.Camera.Length);
                packets += frame.Depths.Length;
                if (i > 0 && !frame.Camera.AsSpan().SequenceEqual(frames[i - 1].Camera))
                {
                    cameraChanges++;
                }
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
                    ReadPixels(renderer, pixels);
                    if (pixels.AsSpan().ContainsAnyExcept(pixels[0]))
                    {
                        visible++;
                    }
                    if (i > 0 && !pixels.AsSpan().SequenceEqual(previous))
                    {
                        changed++;
                    }
                    // Keep the camera, poses, lighting and any other active effects identical.
                    // The second renderer owns its own history of screen and area captures.
                    if (frame.Depths.Length > 0)
                    {
                        performance.Effects[index] = withoutPackets!;
                        try
                        {
                            ReadPixels(reference!, baseline);
                        }
                        finally
                        {
                            performance.Effects[index] = playback;
                        }
                        int different = 0;
                        for (int p = 0; p < pixels.Length; p++)
                        {
                            if (((pixels[p] ^ baseline[p]) & 0xFFFFFF) != 0)
                            {
                                different++;
                            }
                        }
                        if (different > 0)
                        {
                            contribution++;
                            peakPixels = Math.Max(peakPixels, different);
                        }
                    }
                    (pixels, previous) = (previous, pixels);
                }
            }
            Assert.NotEmpty(frames);
            Assert.True(packets != 0 || impact, $"Effect {playback.EffectId} produced neither draw commands nor a calculation.");
            if (gpu != null)
            {
                Assert.True(visible > 0 && changed > 0, "The battle scene remained blank or static.");
                Assert.True(packets == 0 || contribution > 0, $"Effect {playback.EffectId} emitted {packets} primitives without changing a single RGB pixel.");
            }
            else
            {
                Assert.True(sink.Triangles > 0 && sink.Textured > 0, "Missing battle geometry or textures.");
            }
            int poses = frames.Count(frame => frame.Poses.Length > 0);
            return $"{(playback.Overlay ? "overlay" : "resident")} {request} {frames.Count} {packets} {sink.Triangles} {sink.Textured} {models} {attachments} {visible} {changed} {contribution} {peakPixels} {cameraChanges} {poses}";

            void ReadPixels(Ff9BattleRenderer scene, uint[] destination)
            {
                scene.Draw(gpu!, battle, 320, 220);
                ReadFrame(device!, gpu!, destination);
            }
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
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_EFFECT_GPU") == "1")
        {
            output.WriteLine($"Effects with visible primitives: {completed.Count(row => int.Parse(row.Split(' ')[13]) > 0)}.");
        }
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
