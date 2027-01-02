using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuardianSupportEffectTests
{
    private const int GuardianId = 16;
    private const ushort SummonKey = 0xFE40 + GuardianId;

    [Fact]
    public void HowlKeepsOneRolledBuffForAllAlliesAcrossTheQueue()
    {
        GuardianDefinition extra = new() { Id = "tests/howl", Name = "Howl", Character = 4, RequireLearnedLimit = true, Effects = [new(GuardianEffectKind.Howl)] };
        using CrossoverCompositeActionTests.Fixture fixture = new("Howl", 4, 0, guardianDefinition: extra);
        fixture.AssertSourceAvailability();
        CrossoverCompositeActionTests.Result result = fixture.Execute(queuedRoundTrip: true);
        Ff7BattleGuestPreparedContact[] contacts = result.Contacts.Select(contact => contact.HitDescription.PreparedContact!).ToArray();
        Assert.Equal([0, 1], contacts.Select(contact => contact.Invocation.TargetSlot));
        uint added = Assert.Single(contacts.Select(contact => contact.Receipt.AddedStatuses).Distinct());
        Assert.NotEqual(0u, added);
        Assert.Equal(0u, added & Ff7NativeBattleStatuses.Peerless);
    }

    [Fact]
    public void MoogleDanceOnlyAcceptsItsCommandOrJunctionedEffect()
    {
        BattleNativeAction dance = new(38, 255, 9, 6)
        {
            MagicId = 96, AttackType = 24, Power = 1, HitCount = 1, TargetFlags = 0, AttackFlags = 35, DamagePresentation = 0, Element = 0, ElementPercent = null,
            StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 1, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        BattleNativeAction summon = dance with { Command = 254, ActionId = 64 + GuardianId, SummonEffect = new(GuardianEffectKind.MiniMog) };
        Assert.Null(CrossoverBattleAbilityRules.UnsupportedReason(dance));
        Assert.Null(CrossoverBattleAbilityRules.UnsupportedReason(summon));
        Assert.NotNull(CrossoverBattleAbilityRules.UnsupportedReason(summon with { SummonEffect = null }));
        Assert.NotNull(CrossoverBattleAbilityRules.UnsupportedReason(summon with { KernelIndex = 5 }));
    }

    [Fact]
    public void KnockedOutGuardianCannotStartAnAngeloOrMiniMogSummon()
    {
        GuardianDefinition extra = new() { Id = "tests/echo", Name = "Echo", Character = 4, Mode = GuardianEffectMode.Random, Effects = [new(GuardianEffectKind.Angelo), new(GuardianEffectKind.MiniMog)] };
        using CrossoverCompositeActionTests.Fixture fixture = new("Echo", 4, 0, guardianDefinition: extra, guardianHp: 0);
        Ff7BattleSession host = fixture.ProcessHost;
        Ff7BattleCommandOption option = Assert.Single(host.Commands(0), command => command.Category == "GF");
        Assert.Equal("This Guardian Force is knocked out.", option.UnsupportedReason);
        Assert.False(host.Submit(0, Ff7BattleCommand.Magic, option.Argument, 1 << 4));
        Assert.Null(fixture.ProcessProvider.Capture().GuardianCharge);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RinoaSummonsEachAngeloEffectWithNoLimitTurn(int variant)
    {
        GuardianDefinition extra = new() { Id = "tests/echo", Name = "Echo", Character = 4, Effects = [new(GuardianEffectKind.Angelo, variant)] };
        using CrossoverCompositeActionTests.Fixture fixture = new("Echo", 4, 0, guardianDefinition: extra);
        fixture.AssertSourceAvailability();
        CrossoverCompositeActionTests.Result result = fixture.Execute(queuedRoundTrip: true);
        Ff7BattleGuestPreparedContact[] contacts = result.Contacts.Select(contact => contact.HitDescription.PreparedContact!).ToArray();
        Assert.All(contacts, contact => Assert.Equal(SummonKey, contact.Invocation.GuestAbility));
        if (variant == 2)
        {
            Assert.Equal([0, 1], contacts.Select(contact => contact.Invocation.TargetSlot));
            Assert.All(contacts, contact => Assert.NotEqual(0u, contact.Receipt.AddedStatuses & Ff7NativeBattleStatuses.Peerless));
        }
        else
        {
            Assert.All(contacts, contact => Assert.True(contact.Invocation.TargetSlot >= 4));
            Assert.Contains(contacts, contact => contact.Receipt.Target.Hp < contact.TargetBefore.Hp);
            if (variant == 1)
            {
                Assert.Single(contacts);
            }
            if (variant == 3)
            {
                Assert.Equal(8, fixture.NativeHitCount);
            }
        }
        Assert.Null(fixture.ProcessProvider.GuardianBoostWidget);
        Assert.Null(fixture.ProcessProvider.Capture().GuardianCharge);
    }

    [Fact]
    public void SummonedMoogleDanceHealsJunctionedGuardianAtItsOwnLevelWithoutGilOrPocketStation()
    {
        GuardianDefinition extra = new() { Id = "tests/echo", Name = "Echo", Effects = [new(GuardianEffectKind.MiniMog)] };
        using CrossoverCompositeActionTests.Fixture fixture = new("Echo", 0, 0, guardianDefinition: extra, guardianHp: 1);
        fixture.AssertSourceAvailability();
        Assert.NotNull(fixture.ProcessProvider.ReadOrdinaryInvocationFailure(0x26FF));
        Assert.Null(fixture.ProcessProvider.ReadOrdinaryInvocationFailure(SummonKey));
        NativeCharacterVitals stock = fixture.ProcessProvider.WorkingStock;
        NativeGuardianForceVital guardian = stock.GuardianForces[GuardianId];
        ushort maximum = stock.Definitions.GuardianForceMaximum(GuardianId, guardian);
        int level = NativeStatDefinitions.Level(guardian.Experience, stock.Definitions.GuardianForces[GuardianId]);
        ushort expected = NativeBattleMiniMogRules.RecoverGuardianByPercentage(guardian.HitPoints, maximum, (byte)Math.Clamp(level, 1, 100));
        Assert.True(expected > guardian.HitPoints);
        CrossoverCompositeActionTests.Result result = fixture.Execute(queuedRoundTrip: true);
        Assert.All(result.Contacts, contact =>
        {
            Ff7BattleGuestPreparedContact hit = contact.HitDescription.PreparedContact!;
            Assert.Equal(SummonKey, hit.Invocation.GuestAbility);
            Assert.True(hit.Invocation.TargetSlot < 3);
            Assert.Equal(hit.TargetBefore.Hp, hit.Receipt.Target.Hp);
        });
        CrossoverGuestHostActionsSnapshot snapshot = fixture.ProcessProvider.Capture();
        Assert.Null(snapshot.MiniMogGil);
        Assert.Null(snapshot.GuardianCharge);
        Assert.Equal(new BattleGuardianForceChange(GuardianId, guardian.HitPoints, expected), Assert.Single(snapshot.GuardianProgress!.HitPoints));
    }
}
