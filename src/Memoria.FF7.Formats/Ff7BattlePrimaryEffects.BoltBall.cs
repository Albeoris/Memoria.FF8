namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBoltBallCharge(int Source, ushort Targets) : Ff7BattlePrimaryCallback;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBoltBall(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryBoltBallCharge(source, targets) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteBoltBall(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryBoltBallCharge charge = (Ff7BattlePrimaryBoltBallCharge)callback;
        if (charge.Age == 0)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            Ff7BattleBraverPoint joint = GravityJoint(context, charge.Source, 8);
            pass.Allocate(new Ff7BattlePrimaryGravityParticle(false, Ff7BattleGravityLayer.Charge, joint, context.UnscaledRadius(charge.Source)) { Owner = charge.Owner, BoltBall = true });
            pass.PositionedSounds.Add(new(319, -1, 64, Point: joint));
        }
        if (charge.Age == 15)
        {
            pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.BoltBall, charge.Targets, 0, Source: charge.Source) { Owner = charge.Owner });
            return null;
        }
        return charge with { Age = charge.Age + 1 };
    }
}
