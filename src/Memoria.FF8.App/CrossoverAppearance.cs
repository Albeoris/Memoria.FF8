using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Session-scoped sources. A dormant world does not open its archives until a role uses its models.</summary>
internal sealed partial class CrossoverAppearance : ICrossoverAppearance, IDisposable
{
    private readonly Dictionary<int, CharacterAppearanceMapping> mappings;
    private static readonly Dictionary<string, int> FieldIdentities = Ff8FieldAnatomy.Profiles.ToDictionary(profile => profile.Library, profile => (int)profile.Character, StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(int Character, bool Battle), Func<CrossoverMotion, long, CrossoverActorMesh>> sources = [];
    private readonly LaunchOptions options;
    private SeventhHeavenMount? ff7Mount;
    private Ff7SessionSave? ff7Save;
    private GameResourceHost? ff8Host;
    private GameplaySaveComponentDocument? ff8Save;
    private LgpArchive? battleArchive;
    private Ff7BattleRenderer? ff7Models;
    private BattleAssets? ff8Models;
    private CrossoverFf9Guest? ff9;
    private bool disposed;

    internal Ff7Installation? Ff7 { get; private set; }
    internal GameAssets? Ff8 { get; private set; }

    internal static CrossoverAppearance? Create(CombinedSessionSave save, LaunchOptions options)
    {
        // The VII host already has a native VIII field retargeter and battle actor process.
        CharacterAppearanceMapping[] selected = save.MappingsFor(save.ActiveGame, save.ActiveGame == SessionGame.Ff7 ? SessionGame.Ff9 : null);
        return selected.Length == 0 ? null : new CrossoverAppearance(selected, options, save);
    }

    private CrossoverAppearance(CharacterAppearanceMapping[] selected, LaunchOptions options, CombinedSessionSave save)
    {
        this.options = options;
        mappings = selected.ToDictionary(mapping => mapping.StoryCharacter);
        try
        {
            foreach (SessionGame origin in selected.Select(mapping => mapping.AppearanceGame).Distinct())
            {
                switch (origin)
                {
                    case SessionGame.Ff7:
                        ff7Save = save.Ff7 ?? throw new InvalidDataException("A mapped FFVII character requires an FFVII party.");
                        ff7Mount = new SeventhHeavenMount();
                        Ff7 = ff7Mount.Open(options);
                        break;
                    case SessionGame.Ff8:
                        ff8Save = CrossoverSaveAdapter.ReadFf8ForResume(save);
                        ff8Host = GameResourceHost.OpenForPlayerLoad(options);
                        Ff8 = new GameAssets(options.GameDirectory, resources: ff8Host.Resources, modelOverrides: ff8Host);
                        break;
                    case SessionGame.Ff9:
                        byte[] ninthSave = save.Ff9Payload ?? throw new InvalidDataException("A mapped FFIX character requires an FFIX party.");
                        ff9 = new CrossoverFf9Guest(options.Ff9GameDirectory, ninthSave);
                        break;
                    default:
                        throw new NotSupportedException($"Unsupported character source {origin}.");
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public bool HasCharacter(int storyCharacter) => mappings.ContainsKey(storyCharacter);

    public int FieldCharacter(string? modelName) => modelName is null ? -1 : FieldIdentities.GetValueOrDefault(modelName, -1);

    public CrossoverActorMesh Sample(int storyCharacter, CrossoverMotion motion, long frame)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        CharacterAppearanceMapping mapping = mappings[storyCharacter];
        bool battle = motion is CrossoverMotion.Battle or CrossoverMotion.Knockout;
        var key = (storyCharacter, battle);
        if (!sources.TryGetValue(key, out var sample))
        {
            int character = mapping.AppearanceCharacter;
            sample = mapping.AppearanceGame switch
            {
                SessionGame.Ff7 when !battle => Ff7FieldCharacter(character),
                SessionGame.Ff7 => Ff7BattleCharacter(character),
                SessionGame.Ff8 when !battle => Ff8FieldCharacter(character),
                SessionGame.Ff8 => Ff8BattleCharacter(character),
                SessionGame.Ff9 => new CrossoverUnityActor(ff9!.Resources, ff9.Member(character), battle).Sample,
                _ => throw new NotSupportedException($"Unsupported character source {mapping.AppearanceGame}.")
            };
            sources.Add(key, sample);
        }
        return sample(motion, Math.Max(0, frame));
    }

    private Func<CrossoverMotion, long, CrossoverActorMesh> Ff7BattleCharacter(int character)
    {
        battleArchive ??= Ff7!.OpenArchive(Ff7ResourceRole.BattleArchive);
        Ff7BattleRenderer renderer = ff7Models ??= Ff7BattleRenderer.ForActorModel(battleArchive);
        CrossoverFf7Guest visitor = new(Ff7!, ff7Save!, character);
        Ff7BattleActorVisual visual = new(Ff7BattleRenderer.PartyModelPrefix(character), Vector3.Zero, 0, 0, 0, visitor.WeaponModel);
        int frames = renderer.GetClipFrameCount(visual.ModelPrefix, visual.ClipIndex);
        return CapturedPose(frames, Matrix4x4.Identity, index => renderer.CaptureActorGeometry(visual with { ClipFrame = index }));
    }

    private Func<CrossoverMotion, long, CrossoverActorMesh> Ff8BattleCharacter(int character)
    {
        BattleAssets assets = ff8Models ??= new BattleAssets(options.GameDirectory, ff8Host!.Resources, ff8Host);
        NativeCharacterVitals vitals = ff8Save!.RestoreCharacterVitals(Ff8!.ReadNewGameCharacterVitals());
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(CrossoverGuestRecord.WithLoadoutMaximumHp(vitals, ff8Save.BattleLoadouts), assets, character, source: ff8Save);
        CrossoverFf8BattleActorVisual[] idle = BattleLoadoutModelPreview.PrepareIdle(assets, character, kit.Costume, kit.Weapon);
        return CapturedPose(idle.Length, Matrix4x4.CreateRotationX(MathF.PI), index => CrossoverFf8BattleActorRenderer.CaptureActorGeometry(idle[index]));
    }

    private static Func<CrossoverMotion, long, CrossoverActorMesh> CapturedPose(int frames, Matrix4x4 basis, Func<int, Ff7BattleActorGeometry> capture)
    {
        int previous = 0;
        CrossoverActorMesh mesh = CrossoverActorMesh.FromGeometry(capture(previous), basis, null);
        return (_, frame) =>
        {
            int index = (int)(frame % frames);
            if (previous != index)
            {
                mesh = CrossoverActorMesh.FromGeometry(capture(index), basis, mesh.Height);
                previous = index;
            }
            return mesh;
        };
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        sources.Clear();
        battleArchive?.Dispose();
        ff7Mount?.Dispose();
        ff8Models?.Dispose();
        Ff8?.Dispose();
        ff8Host?.Dispose();
        ff9?.Dispose();
    }
}
