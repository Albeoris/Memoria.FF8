namespace Memoria.FF7.Formats;

public static partial class Ff7BattlePrimaryEffects
{
    private static void StartTarotTime(Ff7BattlePrimaryCardOutcome outcome, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        bool world = outcome.Selector == 0x37;
        Ff7BattlePrimaryTargetGroup group = new(world ? Ff7BattlePrimaryFamily.Stop : Ff7BattlePrimaryFamily.Silence, outcome.Targets, 0) { Owner = outcome.Owner };
        if (world)
        {
            InitializeStopTarget(group, outcome.Target, pass, context, card: true);
        }
        else
        {
            InitializeStatusMagicTarget(group, outcome.Target, pass, context, card: true);
        }
        Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.TargetMaskCenter!(outcome.Targets));
        pass.PositionedSounds.Add(new((ushort)(world ? 87 : 84), -1, 64, Point: center));
    }
}
