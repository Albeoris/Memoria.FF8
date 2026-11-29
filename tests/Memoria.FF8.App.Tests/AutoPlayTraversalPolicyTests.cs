using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayTraversalPolicyTests
{
    [Theory]
    [InlineData("bg", 700, 0)]
    [InlineData("bc", 700, 10)]
    [InlineData("bd", 700, 20)]
    [InlineData("world", 17, 17)]
    [InlineData("other", 700, 100)]
    public void OpeningRegionsHaveExplicitExplorationPriorities(string region, int eventOrder, int expected)
    {
        Assert.Equal(expected, AutoPlayTraversalPolicy.PhaseOrder(region, eventOrder));
    }

    [Theory]
    [InlineData(14, false)]
    [InlineData(19, false)]
    [InlineData(20, true)]
    [InlineData(30, true)]
    public void GuardFieldRequiresItsOriginalQualificationScene(int story, bool expected)
    {
        Assert.Equal(expected, AutoPlayTraversalPolicy.CanEnterField(136, 129, story, null));
    }

    [Fact]
    public void FireCavernExamFollowsInstalledQualificationAndGuardEntrances()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        FieldAssets exterior = game.LoadField(136);
        FieldAssets guards = game.LoadField(129);
        Assert.Equal("bdview1", exterior.Name);
        Assert.Equal("bdenter1", guards.Name);
        JsmProgram qualification = JsmProgram.Read(exterior.Jsm);
        Assert.Equal(Jsm.Opcode.SETLINE, qualification.Operations[243].Opcode);
        Assert.Equal(Jsm.Opcode.SETLINE, qualification.Operations[336].Opcode);
        AutoPlayTarget outerGateway = Gateway(exterior, 129);
        AutoPlayTarget innerGateway = Gateway(guards, 131);
        AutoPlayTarget worldExit = new("136:line:12:0:0", AutoPlayTargetKind.Contact, 0, 0, 0, 0);

        Assert.True(AutoPlayTraversalPolicy.WantsFireCavernEntrance(17, quistisPresent: true));
        Assert.False(AutoPlayTraversalPolicy.WantsFireCavernEntrance(17, quistisPresent: false));
        Assert.False(AutoPlayTraversalPolicy.WantsFireCavernEntrance(30, quistisPresent: true));
        Assert.Equal("136:line:9", AutoPlayTraversalPolicy.FireCavernExamPassage(136, 17, null, [worldExit], _ => true));
        Assert.Null(AutoPlayTraversalPolicy.FireCavernExamPassage(136, 17, null, [worldExit], id => id == worldExit.CoverageId));
        Assert.Equal(outerGateway.CoverageId, AutoPlayTraversalPolicy.FireCavernExamPassage(136, 20, null, [worldExit, outerGateway], _ => true));
        Assert.Equal("129:talk:10", AutoPlayTraversalPolicy.FireCavernExamPassage(129, 20, null, [innerGateway], id => id != "129:talk:9"));
        Assert.Equal(innerGateway.CoverageId, AutoPlayTraversalPolicy.FireCavernExamPassage(129, 21, NativeExamTimerState.FromReachedSet(2400), [innerGateway], _ => true));

        static AutoPlayTarget Gateway(FieldAssets source, int destination)
        {
            int index = source.Information!.Gateways.Select((gateway, index) => (gateway, index)).First(item => item.gateway.Defined && item.gateway.DestinationField == destination).index;
            return new($"{source.Id}:gateway:{index}:0:0", AutoPlayTargetKind.Gateway, 0, 0, 0, 0, DestinationField: destination);
        }
    }

    [Fact]
    public void InitialCavernEntryRequiresAnExecutedPositiveTimer()
    {
        Assert.False(AutoPlayTraversalPolicy.CanEnterField(129, 131, 20, null));
        Assert.False(AutoPlayTraversalPolicy.CanEnterField(129, 131, 20, NativeExamTimerState.FromColdProcess()));
        Assert.False(AutoPlayTraversalPolicy.CanEnterField(129, 131, 21, NativeExamTimerState.FromReachedSet(0)));
        Assert.True(AutoPlayTraversalPolicy.CanEnterField(129, 131, 21, NativeExamTimerState.FromReachedSet(600)));
        Assert.True(AutoPlayTraversalPolicy.CanEnterField(129, 131, 28, NativeExamTimerState.FromReachedSet(1)));
        NativeExamTimerState ambiguous = NativeExamTimerState.FromReachedSet(1) with { Alternatives = [new NativeTimerAlternative(0, 0, 0), new NativeTimerAlternative(1, 1, 1)] };
        Assert.False(AutoPlayTraversalPolicy.CanEnterField(129, 131, 21, ambiguous));
    }

    [Fact]
    public void ActiveFireCavernTrialUsesTheInstalledForwardGatewaysAndIfritApproach()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeExamTimerState active = NativeExamTimerState.FromReachedSet(600).Display(250, 10);
        for (int field = 131; field <= 135; field++)
        {
            FieldLogicResources resources = game.ReadFieldLogicResources($"bdin{field - 130}");
            AutoPlayTarget[] gateways = resources.Information.Gateways.Select((gateway, index) => (gateway, index)).Where(item => item.gateway.Defined)
                .Select(item => new AutoPlayTarget($"{field}:gateway:{item.index}:0:0", AutoPlayTargetKind.Gateway, 0, 0, 0, 0, DestinationField: item.gateway.DestinationField)).ToArray();
            string forward = Assert.Single(gateways, target => target.DestinationField == (field == 135 ? 130 : field + 1)).CoverageId;

            Assert.Null(AutoPlayTraversalPolicy.FireCavernExamPassage(field, 23, active.KillDisplay(), gateways, _ => true));
            Assert.Null(AutoPlayTraversalPolicy.FireCavernExamPassage(field, 24, active, gateways, id => id != forward));
            if (field == 135)
            {
                Assert.Equal("135:line:9", AutoPlayTraversalPolicy.FireCavernExamPassage(field, 23, active, gateways, _ => true));
            }
            Assert.Equal(forward, AutoPlayTraversalPolicy.FireCavernExamPassage(field, field == 135 ? 24 : 23, active, gateways, _ => true));
        }
    }

    [Theory]
    [InlineData("CBF3122BECCE857482F93D49D96ECAC41B57B8A42776F9426779AC15EEA5D7E6", 523, 565)]
    [InlineData("BD0038DBACCB4D911689A7251398CE94D5DF0127E1E6AFC27C1E6415900FEC79", 629, 671)]
    public void StrategicFireCavernSelectsTheLastOfferedTimeOnlyForTheGuardDialogue(string program, int acceptOperation, int durationOperation)
    {
        DialogueState accept = new(4, 4, "", 0, 0, FirstChoice: 0, LastChoice: 1, InitialChoice: 0, CancelChoice: 1, ObjectId: 11, ScriptId: 66, Operation: acceptOperation);
        DialogueState duration = new(0, 9, "", 0, 0, FirstChoice: 0, LastChoice: 3, InitialChoice: 0, CancelChoice: 3, ObjectId: 11, ScriptId: 66, Operation: durationOperation);

        Assert.Equal(0, AutoPlayTraversalPolicy.StrategicFireCavernDialogueSelection(program, accept));
        Assert.Equal(3, AutoPlayTraversalPolicy.StrategicFireCavernDialogueSelection(program, duration));
        Assert.Null(AutoPlayTraversalPolicy.StrategicFireCavernDialogueSelection(program, duration with { ObjectId = 10 }));
        Assert.Null(AutoPlayTraversalPolicy.StrategicFireCavernDialogueSelection(program, duration with { LastChoice = 4 }));
        Assert.Null(AutoPlayTraversalPolicy.StrategicFireCavernDialogueSelection(null, duration));
    }

    [Fact]
    public void CompletedExamAndUnrelatedEdgesRetainTheirOriginalAvailability()
    {
        Assert.True(AutoPlayTraversalPolicy.CanEnterField(129, 131, 30, null));
        Assert.True(AutoPlayTraversalPolicy.CanEnterField(129, 131, 31, NativeExamTimerState.FromColdProcess()));
        Assert.True(AutoPlayTraversalPolicy.CanEnterField(129, 136, 14, null));
        Assert.True(AutoPlayTraversalPolicy.CanEnterField(131, 129, 21, null));
        Assert.True(AutoPlayTraversalPolicy.CanEnterField(232, 139, 14, null));
    }
}
