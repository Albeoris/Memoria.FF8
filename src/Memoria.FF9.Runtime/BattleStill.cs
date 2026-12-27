using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

// A frozen screen is resolution-dependent. Keep the scene that produced it
// without storing pixels or restarting the command when presentation resumes.
internal sealed record BattleStill(int Tick, BattleStill.Actor[] Actors)
{
    internal sealed record Actor(BattleUnit.Appearance Pose, int TextureFrame, Dictionary<int, TexturePlayback> Textures, bool ShadowVisible, BattleImpact? Hit, int? Fade, BattleKnockoutPose? Knockout);

    public static BattleStill Capture(Ff9Battle battle)
    {
        Actor[] actors = new Actor[battle.Units.Count];
        for (int i = 0; i < actors.Length; i++)
        {
            BattleUnit unit = battle.Units[i];
            actors[i] = new Actor(unit.CapturePose(), unit.TextureFrame, new(unit.TextureAnimations), unit.ShadowVisible, unit.LastImpact, unit.SequenceFade, unit.Knockout);
        }
        return new BattleStill(battle.Frame - 1, actors);
    }

    public BattleSceneFrame Project(Ff9Battle battle)
    {
        if (Actors?.Length != battle.Units.Count || Tick < 0 || Tick >= battle.Frame)
        {
            throw new InvalidDataException("Invalid frozen battle scene.");
        }
        PartyCatalog catalog = battle.Resources.Assets.Party;
        BattleUnit?[] slots = new BattleUnit?[8];
        BattleUnit[] units = new BattleUnit[Actors.Length];
        for (int i = 0; i < units.Length; i++)
        {
            BattleUnit source = battle.Units[i];
            BattleUnit model = source.Member is { } member
                ? new BattleUnit(source.Slot, source.Position, member, catalog, false, source.GaugeEnabled, source.Guest)
                : new BattleUnit(source.Slot, battle.Resources.Scene.Patterns[battle.PatternIndex].Spawns[source.Slot - 4], source.Monster!, catalog, false);
            slots[model.Slot] = model;
            units[i] = model;
        }
        for (int i = 0; i < units.Length; i++)
        {
            BattleUnit unit = units[i];
            Actor actor = Actors[i];
            if (actor?.Textures == null || actor.TextureFrame < 0)
            {
                throw new InvalidDataException("Invalid frozen battle actor.");
            }
            unit.RestorePose(actor.Pose, slots, 0);
            unit.RestorePresentation(actor.TextureFrame, actor.Textures, actor.ShadowVisible, actor.Hit, actor.Fade, actor.Knockout);
        }
        return new BattleSceneFrame(battle, Tick + 1, units);
    }
}

internal readonly record struct BattleSceneFrame(Ff9Battle Battle, int Frame, IReadOnlyList<BattleUnit> Units)
{
    public BattleSceneFrame(Ff9Battle battle) : this(battle, battle.Frame, battle.Units)
    {
    }
}
