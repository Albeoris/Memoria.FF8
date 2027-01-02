using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public enum WorldMapMode
{
    Hidden,
    Mini,
    Full
}

public sealed partial class WorldState
{
    public Vector2 MapPointer { get; set; }
    public int Destination { get; set; } = -1;
    public bool MapMarkersHidden { get; set; }
    public bool MapPointerVisible => Parameters.GetValueOrDefault(27, 1) == 1;
    public WorldMapMode MapMode => (WorldMapMode)Parameters.GetValueOrDefault(4, 1);
    public bool MiniMapVisible => MapMode == WorldMapMode.Mini && Parameters.GetValueOrDefault(2, 1) == 1;
    public bool CanChangeMap(int frame) => Parameters.GetValueOrDefault(2, 1) == 1 && (Title < 0 || frame >= TitleStart + 180);
    public Vector2 PointerPosition(WorldResources world) => Destination < 0 ? MapPointer : world.DestinationPosition(Destination) + new Vector2(8, 14);

    internal void ValidateNavigation(WorldResources world, byte[] globals)
    {
        Parameters.TryAdd(4, globals[100]);
        ValidatePilot(world, world.DestinationFlags(globals));
        if (MapMode is < WorldMapMode.Hidden or > WorldMapMode.Full || !float.IsFinite(MapPointer.LengthSquared()) || Destination < -1 || Destination >= 0 && !world.HasDestination(Destination, world.DestinationFlags(globals)))
        {
            throw new InvalidDataException("Invalid world navigation state.");
        }
    }

    internal void Browse(WorldResources world, ulong flags, FieldInput controls, int pressed)
    {
        MapMarkersHidden = (controls.Buttons & Ff9Session.CancelButton) != 0;
        if (MapMarkersHidden || !MapPointerVisible)
        {
            return;
        }

        int direction = ((pressed & 0x400) != 0 ? 1 : 0) - ((pressed & 0x800) != 0 ? 1 : 0);
        if (direction != 0)
        {
            int id = Destination < 0 && direction < 0 ? 0 : Destination;
            for (int step = 0; step < world.Destinations.Count; step++)
            {
                id = (id + direction + world.Destinations.Count) % world.Destinations.Count;
                if (world.HasDestination(id, flags) && (Destination < 0 || world.Destinations[id].Marker != world.Destinations[Destination].Marker))
                {
                    Destination = id;
                    MapPointer = PointerPosition(world);
                    return;
                }
            }
        }

        Vector2 movement = new(controls.X, controls.Z);
        if (movement == Vector2.Zero)
        {
            return;
        }
        MapPointer += Vector2.Normalize(movement) * (434.78262f / Ff9Session.WorldTicksPerSecond);
        MapPointer = new Vector2(Wrap(MapPointer.X, 10, 1190), Wrap(MapPointer.Y, 20, 1020));
        Destination = -1;
        float best = 15 * 15;
        for (int id = 0; id < world.Destinations.Count; id++)
        {
            if (world.HasDestination(id, flags))
            {
                float distance = Vector2.DistanceSquared(MapPointer, world.DestinationPosition(id) + new Vector2(8, 14));
                if (distance < best)
                {
                    Destination = id;
                    best = distance;
                }
            }
        }

        static float Wrap(float value, float start, float end) => value < start ? end : value > end ? start : value;
    }
}

public sealed partial class Ff9Session
{
    private bool NavigateWorld(WorldState state)
    {
        int pressed = input.Buttons & ~State.LastButtons;
        bool select = (pressed & SelectButton) != 0;
        if (state.MapMode == WorldMapMode.Full)
        {
            bool confirm = (pressed & ConfirmButton) != 0;
            if (state.ConfirmDestination)
            {
                if ((pressed & CancelButton) != 0 || confirm && !state.AcceptDestination)
                {
                    state.ConfirmDestination = false;
                }
                else if (confirm)
                {
                    state.StartPilot(state.Destination);
                    SetNavigationMode(WorldMapMode.Mini);
                    State.UserControl = true;
                }
                else if ((pressed & 0xF0) != 0)
                {
                    state.AcceptDestination = !state.AcceptDestination;
                }
            }
            else if (select)
            {
                SetNavigationMode(WorldMapMode.Hidden);
                State.UserControl = true;
            }
            else if (confirm && state.Destination >= 0 && !state.MapMarkersHidden && state.MapPointerVisible && state.Control is 8 or 9 && Actor(Machine.ControlId).Index is 9 or 10)
            {
                state.ConfirmDestination = true;
                state.AcceptDestination = true;
            }
            else
            {
                state.Browse(World!, World!.DestinationFlags(Machine.Globals), input, pressed);
            }
            State.LastButtons = input.Buttons;
            return true;
        }

        if (!select || !State.UserControl || DialogBlocksInput || State.ReturningFromBattle || !state.CanChangeMap(State.Frame) || Machine.ControlId == 0)
        {
            return false;
        }
        if (State.Actors.Values.Any(actor => actor.Index == 11 && actor.Model >= 0 && (actor.Flags & 1) != 0))
        {
            return false;
        }
        if (state.MapMode == WorldMapMode.Hidden)
        {
            SetNavigationMode(WorldMapMode.Mini);
            State.LastButtons |= SelectButton;
            return false;
        }

        SetNavigationMode(WorldMapMode.Full);
        if (state.Control is 8 or 9)
        {
            DispatchWorldSound(22, 38, 0, 20);
        }
        state.MapPointer = World!.FullMapPosition(Actor(Machine.ControlId).Position / WorldGrid.FixedPointScale);
        State.UserControl = false;
        State.LastButtons = input.Buttons;
        return true;

        void SetNavigationMode(WorldMapMode mode)
        {
            state.Parameters[4] = (int)mode;
            state.ConfirmDestination = false;
            state.AcceptDestination = false;
            state.Destination = -1;
            state.MapMarkersHidden = false;
        }
    }
}
