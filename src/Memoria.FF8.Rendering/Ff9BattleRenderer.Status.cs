using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public readonly record struct BattleCountdown(int Slot, Vector2 Position, int Value, byte Brightness);

public sealed partial class Ff9BattleRenderer
{
    private readonly List<BattleCountdown> countdowns = [];
    public IReadOnlyList<BattleCountdown> Countdowns => countdowns;

    private void ProjectCountdown(View view, BattleUnit actor, Pose pose, Ff9BattleEffectPose? effect)
    {
        if (pose.Hidden || !actor.Alive || victoryFrame.HasValue || !actor.Has(BattleCondition.Doom | BattleCondition.GradualPetrify))
        {
            return;
        }
        int maximum = (60 - actor.Spirit) * 8 * resources.Party.Statuses[27].Duration;
        if (maximum <= 0)
        {
            return;
        }
        // The sixth icon anchor is reserved for overhead countdowns. The vertical offset
        // is scaled in integer map units before conversion to the battle coordinate system.
        BattleIcon joint = actor.Monster?.Icons[5] ?? resources.StatusCatalog.Characters[actor.Member!.SerialId][5];
        int offset = joint.Y * Ff9BattlePose.Scale(actor, effect?.Scale) / 4096;
        Vector3 position = pose.Bone(joint.Bone).Translation - Vector3.UnitY * (offset * 16);
        Vector3 point = Vector3.Transform(position, view.Camera);
        if (point.Z < 1)
        {
            return;
        }
        Vector2 projected = view.Project(point);
        if (actor.Has(BattleCondition.Doom))
        {
            Add(27, gray: false);
        }
        if (actor.Has(BattleCondition.GradualPetrify))
        {
            Add(31, gray: true);
        }

        void Add(int index, bool gray)
        {
            int remaining = actor.StatusTime[index];
            if (remaining < 0)
            {
                return;
            }
            int level = remaining * 10 / maximum;
            byte brightness = gray ? (byte)Math.Min(255, 32 + level * 16) : byte.MaxValue;
            countdowns.Add(new BattleCountdown(actor.Slot, projected, Math.Min(10, level + 1), brightness));
        }
    }

    private Vector3 ActorLight(BattleUnit unit, int frame)
    {
        Vector3 light = environment.Light;
        if (unit.Status == 0 || unit.Has(BattleCondition.Petrify) || unit.Knockout?.FadeRate != null)
        {
            return light;
        }

        BattleStatusLighting palette = resources.Catalog.BattleModels.StatusLighting;
        foreach ((uint mask, Vector3 offset) in palette.Overrides)
        {
            if ((unit.Status & mask) != 0)
            {
                return Vector3.Clamp(light + offset, Vector3.Zero, new Vector3(255));
            }
        }

        if (unit.Has(BattleCondition.Shell | BattleCondition.Protect))
        {
            // The two pulses alternate when both buffs are present. Each holds its peak for eight ticks.
            bool shell = !unit.Has(BattleCondition.Protect) || unit.Has(BattleCondition.Shell) && frame % 48 >= 24;
            int phase = frame % 24;
            int strength = Math.Min(8, Math.Min(phase, 24 - phase));
            return Pulse(shell ? palette.Shell : palette.Protect, strength);
        }
        if (unit.Alive && unit.Has(BattleCondition.Trance) && unit.Member is { } member && resources.Catalog.BattleModels.HasTranceModel(member.SerialId))
        {
            int phase = frame % 16;
            return Pulse(palette.Trance[member.Slot] - new Vector3(128), Math.Min(phase, 16 - phase));
        }

        return light;

        Vector3 Pulse(Vector3 offset, int strength)
        {
            Vector3 added = Vector3.Max(light + offset, Vector3.Zero) * (strength / 8f);
            return Vector3.Min(light + Vector3.Truncate(added), new Vector3(255));
        }
    }
}
