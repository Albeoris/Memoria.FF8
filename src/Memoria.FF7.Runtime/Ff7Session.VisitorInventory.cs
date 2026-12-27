using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    /// <summary>A menu projection has its own party selection. Only the edited native records and menu flags return to the saved story.</summary>
    public sealed class VisitorInventory : IDisposable
    {
        private readonly Ff7SessionSave source;
        public Ff7Session Menu { get; }

        public VisitorInventory(Ff7Installation installation, Ff7SessionSave source, int character, int? target = null)
        {
            if (source.Battle is not null || (uint)character >= source.Progress.Characters.Length || target is int other && (uint)other >= source.Progress.Characters.Length)
            {
                throw new InvalidOperationException("The selected character needs a saved FFVII party outside battle.");
            }
            this.source = source;
            Menu = Restore(installation, source with { Vm = source.Vm with { PersistentVariables = source.Vm.PersistentVariables.ToArray() } });
            try
            {
                int[] party = [character, target is int recipient && recipient != character ? recipient : 255, 255];
                Menu.Progress = Menu.PrepareNativeMenuPartyStatistics(source.Progress with { Party = party }).Progress;
            }
            catch
            {
                Menu.Dispose();
                throw;
            }
        }

        public Ff7SessionSave Capture()
        {
            Ff7Progress edited = Menu.Progress;
            Menu.Progress = source.Progress with
            {
                Characters = edited.Characters,
                Inventory = edited.Inventory,
                Materia = edited.Materia
            };
            Menu.PublishNativeMenuPartyStatistics();
            Ff7SessionSave adjusted = Menu.Capture();
            Ff7SessionSave result = source with
            {
                Progress = Menu.Progress,
                Vm = source.Vm with { PersistentVariables = adjusted.Vm.PersistentVariables }
            };
            result.Validate();
            return result;
        }

        public void Dispose()
        {
            Menu.Dispose();
        }
    }
}
