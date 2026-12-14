namespace Memoria.FieldEditor.Tests;

public sealed class EditorChangeTargetTests
{
    [Fact]
    public void InsertionModesUseTheCurrentStepForBothAddressAndSize()
    {
        EditorSceneStep first = new(null!, 100, 103, EditorSceneStepKind.Move);
        EditorSceneStep next = first with { Start = 104, Operation = 105 };
        Assert.Equal((100, 4), EditorWindow.SceneSpan(first, EditorWindow.InsertionMode.Replace));
        Assert.Equal((104, 2), EditorWindow.SceneSpan(next, EditorWindow.InsertionMode.Replace));
        Assert.Equal((106, 0), EditorWindow.SceneSpan(next, EditorWindow.InsertionMode.After));
        Assert.Equal((104, 0), EditorWindow.SceneSpan(next, EditorWindow.InsertionMode.Before));
    }

    [Theory]
    [InlineData("Turn")]
    [InlineData("Move")]
    [InlineData("Place")]
    [InlineData("Model")]
    [InlineData("Animation")]
    public void RepeatedActionsKeepTheSelectedTargetOrOfferAllLocalCandidates(string type)
    {
        EditorSiteKind kind = Enum.Parse<EditorSiteKind>(type);
        EditorSite first = new(10, 2, 100, kind, [], null);
        EditorSite next = first with { Operation = 108 };
        EditorSite[] sites = [first, next, next with { ScriptPointer = 11 }];
        Assert.Equal(next, Assert.Single(EditorWindow.ChangeTargets(sites, 10, kind, next)));
        Assert.Equal(new[] { first, next }, EditorWindow.ChangeTargets(sites, 10, kind, null));
    }
}
