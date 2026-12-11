using System.Text.Json;
using Memoria.FF7.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7FieldPresentationReadinessTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void InitializationWaitsForTheCallbackThenUsesItsPublishedVisibility(int type)
    {
        Ff7FieldProcess initial = Ff7FieldHost.CreateInitialFieldProcess(0);
        Ff7FadeProcess pending = Ff7NativeFade.Start(new(type, 0, 0, 0, 1), initial.FadeState);
        Ff7FieldProcess initialized = initial with { FadeState = pending };
        Assert.False(pending.HidesField);
        Assert.True(Ff7Scene.IsFieldHiddenForPresentation(initialized));
        Ff7FieldProcess cold = JsonSerializer.Deserialize<Ff7FieldProcess>(JsonSerializer.Serialize(initialized))!;
        Assert.True(Ff7Scene.IsFieldHiddenForPresentation(cold));
        Assert.Equal(0, cold.Tick);
        Assert.Equal(pending, cold.FadeState);

        Ff7FieldProcess presented = cold with { Tick = 1, FadeState = Ff7NativeFade.Advance(cold.FadeState!) };
        Assert.Equal(type == 4, Ff7Scene.IsFieldHiddenForPresentation(presented));
        Ff7FadeProcess reveal = Ff7NativeFade.Start(new(0, 0, 0, 0, 1), presented.FadeState);
        Assert.Equal(type == 4, Ff7Scene.IsFieldHiddenForPresentation(presented with { FadeState = reveal }));
        Assert.False(Ff7Scene.IsFieldHiddenForPresentation(presented with { Tick = 2, FadeState = Ff7NativeFade.Advance(reveal) }));
        Assert.True(Ff7Scene.IsFieldHiddenForPresentation(initial));
        Assert.False(Ff7Scene.IsFieldHiddenForPresentation(new() { Tick = 1 }));
    }
}
