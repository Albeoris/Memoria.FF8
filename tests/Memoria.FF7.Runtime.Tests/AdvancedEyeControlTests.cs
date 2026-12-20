using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class AdvancedEyeControlTests
{
    public static void Run()
    {
        PcFieldCamera camera = new(Vector3.UnitX * 4096, Vector3.UnitY * 4096, Vector3.UnitZ * 4096, 0, new(0, 0, 15356), 0, 200);
        Ff7FieldResources field = new("expression", null!, null!, null!, [camera], [], null!, null!, null!);
        Ff7Actor actor = new() { Slot = 0, Entity = 0, Model = 0, Z4096 = 10 * 4096, BlinkCountdown = 19, NativeEyeLeft = 1, NativeEyeRight = 1 };
        Ff7FieldProcess initial = new() { Actors = [actor], BlinkStateInitialized = true, BlinkRandomIndex = 42 };
        Ff7FieldHost host = new(field, (_, _) => 1, initial) { AdvancedBlinking = true };
        FieldHostRequest eyes = Request(1, 3, 5, 2);
        FieldHostRequest wait = new(2, 0, 7, 0, new FieldModelEffectCommand(0, Wait: true));
        Check(host.Execute(eyes).Completed && !host.Execute(wait).Completed, "EYETX must retain the queued KAWIW owner.");
        Ff7FieldProcess saved = JsonSerializer.Deserialize<Ff7FieldProcess>(JsonSerializer.Serialize(host.Capture()))!;
        Ff7FieldHost restored = new(field, (_, _) => 1, saved) { AdvancedBlinking = true };
        restored.AdvanceActors();
        Check(restored.Execute(wait).Completed && restored.GetActor(0).Expression == new Ff7FieldExpression(3, 5, 2), "Cold completion lost an eye or mouth index.");
        Check(restored.GetActor(0) is { AutomaticBlinkDisabled: true, BlinkCountdown: 19 } && restored.Process.BlinkRandomIndex == 42, "A fixed expression changed blink timing.");
        restored.Execute(Request(3, 0, 0, 255));
        Check(restored.GetActor(0).Expression == new Ff7FieldExpression(0, 0, 255), "A mouth-only request must retain its full byte.");
        restored.Execute(Request(4, 2, 1, 3));
        Check(restored.GetActor(0) is { NativeEyeLeft: 2, NativeEyeRight: 1, Expression.Mouth: 3 }, "A wink and a mouth request must be independent.");
        restored.Execute(Request(5, 1, 1, 0));
        Check(restored.GetActor(0) is { AutomaticBlinkDisabled: false, BlinkCountdown: 0 } && restored.GetActor(0).Expression == default, "Restoring automatic blinking must release the scripted expression.");

        Ff7FieldHost native = new(field, (_, _) => 1, initial);
        native.Execute(eyes);
        Check(native.GetActor(0).Expression == default, "A profile with advanced blinking disabled applied extended textures.");
        Check(!JsonSerializer.Serialize(native.GetActor(0)).Contains("Expression", StringComparison.Ordinal), "A native actor acquired an unnecessary save dependency.");
        Ff7FieldProcess resumed = Ff7NativeBlink.Advance(initial with { Actors = [actor with { Expression = new(4, 4, 7) }] }, new byte[256], _ => true);
        Check(resumed.Actors[0].Expression == new Ff7FieldExpression(0, 0, 7), "Automatic blink must release extended eyes without resetting the mouth.");
    }

    private static FieldHostRequest Request(long id, byte left, byte right, byte mouth)
    {
        return new(id, 0, 7, 0, new FieldModelEffectCommand(0, left) { Payload = [left, right, mouth, 255] });
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
