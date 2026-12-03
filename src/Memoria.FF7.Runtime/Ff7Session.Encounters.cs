using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7FieldHost
{
    internal byte StartingEncounterInitiative { get; private set; }

    public void StartEncounter(FieldHostRequest request, byte initiative)
    {
        if (Process.GlobalCommand != Ff7GlobalCommand.None || Process.EncounterRequest is not null || request.Command is not FieldBattleCommand)
        {
            throw new InvalidOperationException("A FFVII random encounter requires its idle global battle owner.");
        }
        StartingEncounterInitiative = initiative;
        try
        {
            Execute(request);
            Process = Process with { EncounterRequest = request, EncounterInitiative = initiative };
        }
        finally
        {
            StartingEncounterInitiative = 0;
        }
    }

    public void ResumeEncounter()
    {
        FieldHostRequest request = Process.EncounterRequest ?? throw new InvalidOperationException("No FFVII random encounter is pending.");
        if (!Execute(request).Completed)
        {
            throw new InvalidOperationException("The FFVII random encounter result is not complete.");
        }
        Process = Process with { EncounterRequest = null, EncounterInitiative = 0 };
    }
}

public sealed partial class Ff7Session
{
    private IReadOnlyList<PcFieldEncounterTable> encounterTables = [];

    public void SetRandomEncountersEnabled(bool enabled)
    {
        Progress = Progress with { RandomEncountersEnabled = enabled };
    }

    private void ResumeEncounter()
    {
        if (Host.Process.EncounterRequest is null)
        {
            return;
        }
        Host.ResumeEncounter();
        Progress = Progress with { Encounters = Progress.Encounters with { MovementCounter = 0, Danger = 0 } };
    }

    private void AdvanceEncounter(Ff7Actor actor)
    {
        if (Host.Process.GlobalCommand != Ff7GlobalCommand.None)
        {
            return;
        }
        int tableIndex = Host.Process.BattleTable != 0 ? 1 : 0;
        PcFieldEncounterTable table = encounterTables[tableIndex];
        bool disabled = !Progress.RandomEncountersEnabled || Host.Process.BattlesDisabled || Host.Process.Movie is { Playing: true };
        Ff7EncounterModifiers modifiers = Ff7EncounterModifiers.Baseline;
        Ff7GuestEncounterRate guestRate = Ff7GuestEncounterRate.Normal;
        if (table.Enabled && !disabled && Progress.Encounters.MovementCounter == 224)
        {
            IFf7GuestFieldVitals? guests = GuestFieldVitals;
            modifiers = Ff7EncounterModifiers.Read(Progress, MenuKernel()[8].Data.Span, guests?.StoryCharacters);
            guestRate = guests?.EncounterRate ?? Ff7GuestEncounterRate.Normal;
        }
        Ff7EncounterResult result = Ff7NativeEncounters.Step(Progress.Encounters, table, fieldEncounterRandom, actor.MoveSpeed, disabled, modifiers.EncounterRate, modifiers.FieldInitiative, guestRate);
        Progress = Progress with { Encounters = result.State };
        if (result.CountStep)
        {
            ApplyWalkingAccessories();
            byte low = unchecked((byte)(Machine.Variables.ReadByte(FieldBank.Persistent3Byte, 6) + 1));
            Machine.Variables.WriteByte(FieldBank.Persistent3Byte, 6, low);
            byte high = Machine.Variables.ReadByte(FieldBank.Persistent3Byte, 7);
            if (low == 0 && high != 255)
            {
                Machine.Variables.WriteByte(FieldBank.Persistent3Byte, 7, (byte)(high + 1));
            }
        }
        if (result.Formation is ushort formation)
        {
            long requestId = AllocateEncounterRequestId();
            Host.StartEncounter(new FieldHostRequest(requestId, actor.Entity, 7, 0, new FieldBattleCommand(formation)), result.Initiative);
        }
    }

    private void ApplyWalkingAccessories()
    {
        Progress = Ff7NativePartyRecovery.ApplyWalkingAccessories(Progress, GuestFieldVitals?.StoryCharacters);
    }

    private long AllocateEncounterRequestId()
    {
        long requestId = Progress.NextEncounterRequestId;
        Progress = Progress with { NextEncounterRequestId = checked(requestId + 1) };
        return requestId;
    }

    private Ff7WorldEncounterModifiers GetWorldEncounterModifiers()
    {
        IFf7GuestFieldVitals? guests = GuestFieldVitals;
        return Ff7EncounterModifiers.Read(Progress, MenuKernel()[8].Data.Span, guests?.StoryCharacters).ToWorld() with { GuestRate = guests?.EncounterRate ?? Ff7GuestEncounterRate.Normal };
    }
}
