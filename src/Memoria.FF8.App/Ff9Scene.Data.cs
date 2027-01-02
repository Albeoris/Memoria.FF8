using Memoria.FF8.Media;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    internal static MovieInformation ReadMovieInformation(string path, MovieTiming timing)
    {
        // The script already knows the final granule. Read the Theora picture dimensions
        // from the identification packet instead of counting every frame before playback.
        using FileStream stream = File.OpenRead(path);
        MovieHeader header = MovieHeader.Read(stream);
        if (timing.FrameCount < 1 || timing.RateNumerator != header.RateNumerator || timing.RateDenominator != header.RateDenominator)
        {
            throw new InvalidDataException("Movie geometry or timing disagrees with the selected field movie.");
        }

        double fps = timing.RateNumerator / (double)timing.RateDenominator;
        return new MovieInformation(header.Width, header.Height, fps, timing.FrameCount / fps, timing.FrameCount) { VideoCodec = "theora" };
    }

    private static string ButtonLabel(KeyboardInput keyboard, string code)
    {
        ControlAction? action = ButtonAction(code);
        return action.HasValue ? keyboard.BindingHint(action.Value) : code;
    }

    private static ControlAction? ButtonAction(string code)
    {
        return code switch
        {
            "SELECT" => ControlAction.Select,
            "START" => ControlAction.Pause,
            "CIRCLE" => ControlAction.Confirm,
            "CROSS" => ControlAction.Cancel,
            "SQUARE" => ControlAction.Card,
            "TRIANGLE" => ControlAction.Menu,
            "UP" => ControlAction.MoveUp,
            "DOWN" => ControlAction.MoveDown,
            "LEFT" => ControlAction.MoveLeft,
            "RIGHT" => ControlAction.MoveRight,
            "L1" => ControlAction.RotateLeft,
            "R1" => ControlAction.RotateRight,
            "L2" => ControlAction.CameraLeft,
            "R2" => ControlAction.CameraRight,
            _ => null
        };
    }

}
