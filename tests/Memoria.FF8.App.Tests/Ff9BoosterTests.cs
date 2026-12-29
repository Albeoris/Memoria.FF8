using System.Buffers.Binary;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9BoosterTests
{
    [Fact]
    public void BattleAssistanceFillsLivingPlayersAndPreservesFatalDamage()
    {
        using Ff9Resources resources = Installed();
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        Assert.False(session.Configuration.BattleAssistance);
        Assert.False(session.Configuration.Attack9999);
        Assert.False(session.Configuration.NoRandomEncounters);
        session.Progress.Party.Members[0].Hp = 1;
        session.Progress.Party.Members[0].Mp = 0;
        session.Progress.Party.Members[1].Hp = 0;
        session.Machine.Globals[16] = 1;
        Assert.True(session.SetBattleAssistance(true));
        Assert.Equal(1, session.Progress.Party.Members[0].Hp);
        session.StartFieldBattle(358, 0);
        Ff9Battle battle = session.Battle!;
        BattleUnit player = battle.Units[0];
        BattleUnit fallen = battle.Units[1];
        BattleUnit enemy = battle.Units.First(unit => !unit.IsPlayer);
        Assert.Equal(player.MaxHp, player.Hp);
        Assert.Equal(player.MaxMp, player.Mp);
        Assert.Equal(player.MaxAtb, player.Atb);
        Assert.False(fallen.Alive);
        int previous = enemy.Hp;
        battle.ApplyHpDamage(enemy, 1);
        Assert.Equal(previous - 1, enemy.Hp);
        battle.ApplyHpDamage(player, 1);
        battle.ApplyMpDamage(player, player.Mp);
        Assert.Equal(player.MaxHp, player.Hp);
        Assert.Equal(player.MaxMp, player.Mp);
        battle.StartAssistedTrance();
        Assert.True(player.Has(BattleCondition.Trance));
        Assert.Equal(255, player.Trance);
        Assert.False(fallen.Has(BattleCondition.Trance));
        battle.ApplyHpDamage(player, player.Hp);
        player.UpdateHealth();
        Assert.False(player.Alive);
        Assert.False(session.SetBattleAssistance(false));
        BattleUnit ally = battle.Units[2];
        int hp = ally.Hp;
        battle.ApplyHpDamage(ally, 1);
        Assert.Equal(hp - 1, ally.Hp);
    }

    [Fact]
    public void DamageBoosterAppliesOnlyToEligiblePlayerHpHits()
    {
        using Ff9Resources resources = Installed();
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        session.StartFieldBattle(358, 0);
        Ff9Battle battle = session.Battle!;
        BattleUnit player = battle.Units[0];
        BattleUnit enemy = battle.Units.First(unit => !unit.IsPlayer);
        Assert.Equal(13, battle.FinalHpDamage(player, 1, 13));
        session.Configuration.Attack9999 = true;
        Assert.Equal(9999, battle.FinalHpDamage(player, 1, 13));
        Assert.Equal(9999, battle.FinalHpDamage(player, 40, 13));
        Assert.Equal(9999, battle.FinalHpDamage(player, 45, 13));
        Assert.Equal(13, battle.FinalHpDamage(enemy, 1, 13));
        Assert.Equal(-13, battle.FinalHpDamage(player, 1, -13));
        Assert.Equal(0, battle.FinalHpDamage(player, 1, 0));
        Assert.Equal(9999, battle.FinalHpDamage(player, 1, 0, damageAtZero: true));
        for (int id = 41; id <= 44; id++)
        {
            Assert.Equal(13, battle.FinalHpDamage(player, id, 13));
        }
        player.Hp = 1;
        Ff9Session restored = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        Assert.False(restored.Configuration.Attack9999);
        Assert.True(restored.SetBattleAssistance(true));
        BattleUnit restoredPlayer = restored.Battle!.Units[0];
        Assert.Equal(restoredPlayer.MaxHp, restoredPlayer.Hp);
        restored.Configuration.Attack9999 = true;
        Assert.Equal(9999, restored.Battle.FinalHpDamage(restoredPlayer, 1, 5));
    }

    [Fact]
    public void FieldMagicStillChecksAvailableMpWhenAssisted()
    {
        using Ff9Resources resources = Installed();
        Ff9Session session = Ff9Session.NewGame(resources);
        PartyMember caster = session.Progress.Party.Members[2];
        caster.Abilities = [1];
        caster.Mp = 6;
        PartyMember target = session.Progress.Party.Members[0];
        target.Hp = 1;
        Assert.True(session.SetBattleAssistance(true));
        session.State.Menu = new() { Page = PartyPage.Ability, Action = PartyAction.Magic, Character = 2 };
        for (int i = 0; i < 3; i++)
        {
            session.Tick(new FieldInput(Ff9Session.ConfirmButton));
            session.Tick();
        }
        Assert.True(target.Hp > 1);
        Assert.Equal(6, caster.Mp);
        target.Hp = 1;
        caster.Mp = 5;
        Assert.False(session.CastVisitorMagic(2, 1, [0]));
        Assert.Equal(1, target.Hp);
        caster.Mp = 6;
        Assert.True(session.CastVisitorMagic(2, 1, [0]));
        Assert.Equal(6, caster.Mp);
    }

    [Fact]
    public void EncounterSuppressionPreservesTheNextRollAndScriptedBattles()
    {
        using Ff9Resources resources = Installed();
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        session.Configuration.NoRandomEncounters = true;
        FieldEncounterState counters = session.State.Encounters;
        counters.SetRate(255);
        ulong random = session.Progress.Random.State;
        Assert.False(counters.Advance(3000, session.Progress.Random, session.Configuration.NoRandomEncounters));
        Assert.Equal(random, session.Progress.Random.State);
        Assert.Equal(0, counters.Danger);
        Assert.True(counters.Distance > 960);
        session.Configuration.NoRandomEncounters = false;
        counters.Advance(1, session.Progress.Random, session.Configuration.NoRandomEncounters);
        Assert.NotEqual(random, session.Progress.Random.State);
        session.Configuration.NoRandomEncounters = true;
        session.SetBattleAssistance(true);
        session.StartFieldBattle(4, 0);
        Assert.Equal(4, session.Battle!.Resources.Id);
        Assert.False(session.RandomEncounter);
        Assert.False(session.Configuration.BattleAssistance);
        Assert.False(session.SetBattleAssistance(true));
    }

    [Fact]
    public void NoEncountersAffectsOnlyTheOriginalMapVariables()
    {
        using Ff9Resources resources = Installed();
        Ff9Session session = Ff9Session.NewGame(resources);
        byte[] variables = session.Machine.MapVariables;
        session.Configuration.NoRandomEncounters = true;
        foreach (int map in new[] { 300, 301, 302, 303, 304, 305, 2921 })
        {
            session.State.Map = map;
            Array.Fill(variables, byte.MaxValue);
            session.ApplyEncounterBooster();
            Assert.Equal(map == 301 ? 0x3f : 0xff, variables[29]);
            Assert.Equal(map == 302 ? 0x3f : map is 303 or 304 ? 0x1f : 0xff, variables[25]);
            Assert.Equal(map == 2921 ? 10 : 65535, BinaryPrimitives.ReadUInt16LittleEndian(variables.AsSpan(40)));
        }
        session.ChangeField(9002);
        ulong random = session.Progress.Random.State;
        Assert.Equal(0, ((IEventHost)session).ReadSystem(205));
        Assert.Equal(random, session.Progress.Random.State);
    }

    [Fact]
    public void PreEndingAnimationDisablesBoostersAndRequestsOneSpeedReset()
    {
        using Ff9Resources resources = Installed();
        Ff9Session session = Ff9Session.NewGame(resources);
        session.ChangeField(2934);
        PartyConfiguration configuration = session.Configuration;
        session.SetBattleAssistance(true);
        configuration.Attack9999 = true;
        configuration.NoRandomEncounters = true;
        session.CheckPreEndingAnimation(1, 12429);
        session.CheckPreEndingAnimation(2, 12428);
        Assert.False(session.State.PreEnding);
        Assert.False(configuration.TakeSpeedReset());
        Assert.True(configuration.BattleAssistance);
        session.CheckPreEndingAnimation(2, 12429);
        Assert.True(session.State.PreEnding);
        Assert.False(configuration.BattleAssistance);
        Assert.False(configuration.Attack9999);
        Assert.False(configuration.NoRandomEncounters);
        Assert.True(configuration.TakeSpeedReset());
        Assert.False(configuration.TakeSpeedReset());
        Ff9Session restored = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        Assert.True(restored.State.PreEnding);
        Assert.False(restored.SetBattleAssistance(true));
    }

    private static Ff9Resources Installed()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        return new Ff9Resources(path);
    }
}
