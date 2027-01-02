using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private static (Ff7BattleSummonModelDraw? Model, Ff7BattleCameraView Camera) ApplyTypoonRotation(Ff7BattleSummonModelDraw? model, Ff7BattleCameraView camera, int age)
    {
        int pitch = Ff7BattlePrimaryEffects.TypoonPitch(age);
        if (pitch == 0)
        {
            return (model, camera);
        }
        if (model is not null)
        {
            var origin = new Ff7BattleParticlePoint((short)model.Position.X, (short)model.Position.Y, (short)model.Position.Z);
            var point = Ff7BattlePrimaryEffects.RotateTypoonPoint(origin, -pitch);
            Ff7BattleSummonPosition position = new((short)(camera.Focus.X + point.X), (short)(camera.Focus.Y + point.Y), (short)(camera.Focus.Z + point.Z));
            model = model with { Position = position, Pitch = -pitch };
        }
        return (model, camera with { Position = Rotate(camera.Position), Focus = Rotate(camera.Focus) });

        Ff7BattleCameraPoint Rotate(Ff7BattleCameraPoint point)
        {
            var rotated = Ff7BattlePrimaryEffects.RotateTypoonPoint(new(point.X, point.Y, point.Z), pitch);
            return new(rotated.X, rotated.Y, rotated.Z);
        }
    }
}
