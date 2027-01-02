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
    private readonly Dictionary<(int Character, bool Battle, bool Trance), Func<CrossoverPose, CrossoverActorMesh>> sources = [];
    private readonly LaunchOptions options;
    private SeventhHeavenMount? ff7Mount;
    private Ff7SessionSave? ff7Save;
    private GameResourceHost? ff8Host;
    private GameplaySaveComponentDocument? ff8Save;
    private LgpArchive? battleArchive;
    private Ff7BattleRenderer? ff7Models;
    private IReadOnlyList<byte>? ff7HurtActions;
    private BattleAssets? ff8Models;
    private CrossoverFf9Guest? ff9;
    private bool disposed;

    internal Ff7Installation? Ff7 { get; private set; }
    internal GameAssets? Ff8 { get; private set; }
    internal GameResourceHost? Ff8Host => ff8Host;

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
                        ff9 = new CrossoverFf9Guest(options.Ff9GameDirectory, ninthSave, options);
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

    public CrossoverActorMesh Sample(int storyCharacter, CrossoverMotion motion, long frame) => Sample(storyCharacter, new(motion, frame));

    public CrossoverActorMesh Sample(int storyCharacter, CrossoverPose pose)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        CharacterAppearanceMapping mapping = mappings[storyCharacter];
        bool battle = pose.Motion.IsBattle();
        bool trance = battle && pose.Trance && mapping.AppearanceGame == SessionGame.Ff9;
        var key = (storyCharacter, battle, trance);
        if (!sources.TryGetValue(key, out var sample))
        {
            int character = mapping.AppearanceCharacter;
            sample = mapping.AppearanceGame switch
            {
                SessionGame.Ff7 when !battle => Ff7FieldCharacter(character),
                SessionGame.Ff7 => Ff7BattleCharacter(character),
                SessionGame.Ff8 when !battle => Ff8FieldCharacter(character),
                SessionGame.Ff8 => Ff8BattleCharacter(character),
                SessionGame.Ff9 => CreateNinthActor(character, battle, trance).Sample,
                _ => throw new NotSupportedException($"Unsupported character source {mapping.AppearanceGame}.")
            };
            sources.Add(key, sample);
        }
        return sample(pose with { Frame = Math.Max(0, pose.Frame) });
    }

    private CrossoverUnityActor CreateNinthActor(int character, bool battle, bool trance)
    {
        return new(ff9!.Resources, ff9.Member(character), battle, ff9.Session.State.Actors.Values.Where(actor => (actor.Flags & 1) != 0).Select(actor => actor.Model), trance);
    }

    private Func<CrossoverPose, CrossoverActorMesh> Ff7BattleCharacter(int character)
    {
        battleArchive ??= Ff7!.OpenArchive(Ff7ResourceRole.BattleArchive);
        Ff7BattleRenderer renderer = ff7Models ??= Ff7BattleRenderer.ForActorModel(battleArchive);
        Ff7Session.VisitingCharacter visitor = new(Ff7!, ff7Save!.Progress, character);
        Ff7BattleActorVisual visual = new(Ff7BattleRenderer.PartyModelPrefix(character), Vector3.Zero, 0, 0, 0, visitor.WeaponModel);
        return CapturedPose<Ff7BattleActorVisual>(Matrix4x4.Identity, motion => motion switch
        {
            CrossoverMotion.Attack => Action(visitor.AttackAnimation),
            CrossoverMotion.Cast => Action(Ff7BattleSession.PlayerMagicAnimation),
            CrossoverMotion.Summon => Action(Ff7BattleSession.PlayerSummonAnimation),
            CrossoverMotion.Steal => Action(Ff7BattleSession.PlayerStealAnimation),
            CrossoverMotion.Mug => Action(Ff7BattleSession.PlayerMugAnimation),
            CrossoverMotion.Item or CrossoverMotion.Throw => Action(Ff7BattleSession.PlayerItemAnimation(motion == CrossoverMotion.Item)),
            CrossoverMotion.Victory => (ReadClip(Ff7BattleSession.PlayerVictoryClip), null),
            CrossoverMotion.Escape => (ReadClip(Ff7BattleSession.PlayerEscapeClip), null),
            CrossoverMotion.Hit => Action((ff7HurtActions ??= Ff7PcExecutableData.LoadBattleActorModelResources(Ff7!).PlayerHurtActions)[0]),
            CrossoverMotion.Knockout => ([visual with { ClipIndex = Ff7BattleSession.PlayerKnockedOutClip }], null),
            _ => (ReadClip(visual.ClipIndex), null)
        }, renderer.CaptureActorGeometry);

        (Ff7BattleActorVisual[], int?) Action(int code) => renderer.ReadActionPoses(visual, code, Ff7BattleSession.TargetReactionDelay);

        Ff7BattleActorVisual[] ReadClip(int clip)
        {
            return Enumerable.Range(0, renderer.GetClipFrameCount(visual.ModelPrefix, clip)).Select(index => visual with { ClipIndex = clip, ClipFrame = index }).ToArray();
        }
    }

    private Func<CrossoverPose, CrossoverActorMesh> Ff8BattleCharacter(int character)
    {
        BattleAssets assets = ff8Models ??= new BattleAssets(options.GameDirectory, ff8Host!.Resources, ff8Host);
        NativeCharacterVitals vitals = ff8Save!.RestoreCharacterVitals(Ff8!.ReadNewGameCharacterVitals());
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(CrossoverGuestRecord.WithLoadoutMaximumHp(vitals, ff8Save.BattleLoadouts), assets, character, source: ff8Save);
        CrossoverFf8Motions motions = new(Ff8, kit.WeaponProfile);
        return CapturedPose<CrossoverFf8BattleActorVisual>(Matrix4x4.CreateRotationX(MathF.PI), motion => BattleLoadoutModelPreview.PrepareMotion(assets, character, kit.Costume, kit.Weapon, motion, motions), CrossoverFf8BattleActorRenderer.CaptureActorGeometry);
    }

    private static Func<CrossoverPose, CrossoverActorMesh> CapturedPose<T>(Matrix4x4 basis, Func<CrossoverMotion, (T[] Frames, int? Contact)> prepare, Func<T, Ff7BattleActorGeometry> capture)
    {
        Dictionary<CrossoverMotion, (T[] Frames, int? Contact)> clips = new() { [CrossoverMotion.Battle] = prepare(CrossoverMotion.Battle) };
        (CrossoverMotion, int) previous = (CrossoverMotion.Battle, 0);
        CrossoverActorMesh mesh = CrossoverActorMesh.FromGeometry(capture(clips[CrossoverMotion.Battle].Frames[0]), basis, null);
        return pose =>
        {
            CrossoverMotion motion = pose.Motion;
            if (!clips.TryGetValue(motion, out var clip))
            {
                clips.Add(motion, clip = prepare(motion));
            }
            int index = pose.Index(clip.Frames.Length, clip.Contact);
            if (previous != (motion, index))
            {
                mesh = CrossoverActorMesh.FromGeometry(capture(clip.Frames[index]), basis, mesh.Height);
                previous = (motion, index);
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
