using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal enum ChocoboJourneyBattleCue
{
    Waiting,
    BokoAttack,
    EnemyAttack,
    EnemyHit,
    BokoHit,
    MogAssists,
    Win,
    Loss
}

internal static class ChocoboJourneyCues
{
    internal static ChocoboJourneyBattleCue Battle(ChocoboWorldPlayState play) => play.World[52] switch
    {
        3 or 4 => ChocoboJourneyBattleCue.BokoAttack,
        6 or 7 => ChocoboJourneyBattleCue.EnemyAttack,
        5 => ChocoboJourneyBattleCue.EnemyHit,
        8 => ChocoboJourneyBattleCue.BokoHit,
        13 or 14 => ChocoboJourneyBattleCue.MogAssists,
        >= 15 and <= 18 => ChocoboJourneyBattleCue.Win,
        >= 9 and <= 12 => ChocoboJourneyBattleCue.Loss,
        _ => ChocoboJourneyBattleCue.Waiting
    };

    internal static int MedalCell(ChocoboWorldPlayState play)
    {
        int cursor = play.World[52] >> 4;
        return cursor < play.World[53] ? play.World[55 + cursor] : -1;
    }

    internal static int MedalStage(ChocoboWorldPlayState play) => play.World[52] & 15;
    internal static int Damage(ChocoboWorldPlayState play) => play.World[56];
    internal static bool WaitingForEncounter(ChocoboWorldPlayState play) => play.World[52] == 0;
}
