using System.Runtime.CompilerServices;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class CapturedDialoguePromptLifetimeTests
{
    private const string Template = "{Char Squall} {TermEN Galbadia}{Line}{Key Confirm} / {Key Cancel} / {Key L1}{Line}{Var 32}";

    [Fact]
    public void HistoricalAndEditingPromptsDoNotOwnSupersededInputMenuOrSession()
    {
        CapturedOccurrence first = ObserveSession(ControllerPresentation.PlayStation);
        CapturedOccurrence second = ObserveSession(ControllerPresentation.Xbox);
        Dictionary<Guid, CapturedOccurrence> history = new() { [Guid.NewGuid()] = first, [Guid.NewGuid()] = second };
        CapturedOccurrence editing = first;
        KeyboardInput current = new();
        string before = Preview(editing.Prompt);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        foreach (CapturedOccurrence occurrence in history.Values)
        {
            string target = occurrence.Prompt.Target is { } owner ? owner.GetType().Name + ": " + string.Join(", ", owner.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Select(field => field.Name + "=" + field.FieldType.Name)) : "static";
            Assert.Multiple(
                () => Assert.False(occurrence.Input.IsAlive, "Historical prompt retained the superseded input sampler. Target " + target),
                () => Assert.False(occurrence.Menu.IsAlive, "Historical prompt retained its former menu recipient."),
                () => Assert.False(occurrence.Session.IsAlive, "Historical prompt retained its former game session."));
            Assert.Equal(occurrence.AllButtons, occurrence.Prompt(ushort.MaxValue));
        }
        current.Profile = current.Profile.WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new([Keys.LeftControl, Keys.K], []));
        Assert.Equal(before, Preview(editing.Prompt));
        Assert.NotEqual(before, Preview(current.CaptureNativeButtonBindingPrompt()));
        Assert.Contains("Frozen name", before);
        Assert.Contains("Frozen dictionary", before);
        GC.KeepAlive(history);
        GC.KeepAlive(editing);
        GC.KeepAlive(current);
    }

    [Theory]
    [InlineData(ControllerPresentation.PlayStation)]
    [InlineData(ControllerPresentation.Xbox)]
    [InlineData(ControllerPresentation.Generic)]
    public void CapturedPromptPreservesAllMasksAndFirstLayoutAfterDeviceAndProfileChange(ControllerPresentation presentation)
    {
        KeyboardInput input = new() { ControllerPresentation = presentation };
        GamePadState neutral = new(Vector2.Zero, Vector2.Zero, 0, 0, Array.Empty<Buttons>());
        input.Read(default, neutral, true);
        input.Read(default, new(Vector2.Zero, Vector2.Zero, 0, 0, Buttons.A), true);
        Func<ushort, string> captured = input.CaptureNativeButtonBindingPrompt();
        ushort[] masks = Enumerable.Range(0, 16).Select(bit => (ushort)(1 << bit)).Concat([(ushort)0, (ushort)0x1040, ushort.MaxValue]).ToArray();
        string[] expected = masks.Select(input.NativeButtonBindingPrompt).ToArray();
        string before = Preview(captured);
        input.Profile = input.Profile.WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new([Keys.LeftControl, Keys.K], []));
        input.Read(default, neutral, true);
        input.Read(new(Keys.K), neutral, true);
        input.ControllerPresentation = presentation == ControllerPresentation.PlayStation ? ControllerPresentation.Xbox : ControllerPresentation.PlayStation;
        Assert.Equal(expected, masks.Select(captured));
        Assert.Equal(before, Preview(captured));
        Assert.NotEqual(before, Preview(input.CaptureNativeButtonBindingPrompt()));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static CapturedOccurrence ObserveSession(ControllerPresentation presentation)
    {
        GameSession session = new(new GameState());
        MenuController menu = new(() => new MenuData { SessionId = session.State.SnapshotSchemaVersion.ToString() });
        KeyboardInput input = new() { ControllerPresentation = presentation };
        InputFrame frame = default;
        MenuNavigationOwner.Begin(menu, input, ref frame);
        Func<ushort, string> prompt = input.CaptureNativeButtonBindingPrompt();
        return new(prompt, new(input), new(menu), new(session), input.NativeButtonBindingPrompt(ushort.MaxValue));
    }

    private static string Preview(Func<ushort, string> prompt)
    {
        DialogueDocument document = DialogueTextFormatter.Parse(Template, new Dictionary<int, string> { [GameNames.CharacterSubject(0)] = "Frozen name" }, NativeMessageVariables.FromColdProcess().WithWrite(0, 1234), prompt, new NativeTextTerms("en", ["Frozen dictionary"]));
        DialogueState dialogue = new(0, 0, Template, 8, 8);
        return JsonSerializer.Serialize(new
        {
            document.Text,
            Native = DialogueLayout.CreateNative(document, dialogue, new(0, 8, 8, 180, 90), 16, text => text.Length * 8),
            Reflowed = DialogueLayout.Create(document, dialogue, new(0, 8, 8, 180, 90), 16, text => text.Length * 8)
        });
    }

    private sealed record CapturedOccurrence(Func<ushort, string> Prompt, WeakReference Input, WeakReference Menu, WeakReference Session, string AllButtons);
}
