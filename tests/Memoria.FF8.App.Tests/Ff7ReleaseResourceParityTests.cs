using System.Security.Cryptography;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7ReleaseResourceParityTests
{
    [Fact]
    public void VerifiedInstallationsProduceTheSameInitialStateAndSharedFieldConsumers()
    {
        string? selected = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? comparison = Environment.GetEnvironmentVariable("MEMORIA_FF7_COMPARISON_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(selected) || string.IsNullOrWhiteSpace(comparison), "Select two installed FFVII roots with MEMORIA_FF7_GAME_DIR and MEMORIA_FF7_COMPARISON_GAME_DIR for independent resource parity checks.");
        Ff7Installation first = Ff7Installation.Discover(selected!, "en");
        Ff7Installation second = Ff7Installation.Discover(comparison!, "en");
        Assert.NotEqual(first.RootDirectory, second.RootDirectory);
        Assert.NotEqual(first.ResourceCompatibilityIdentity, second.ResourceCompatibilityIdentity);

        KernelInitialData firstInitial = Ff7InitialGameData.Load(first);
        KernelInitialData secondInitial = Ff7InitialGameData.Load(second);
        Assert.Equal(firstInitial.NativeData.ToArray(), secondInitial.NativeData.ToArray());
        Assert.Equal(firstInitial.Party, secondInitial.Party);
        Assert.Equal(firstInitial.Inventory, secondInitial.Inventory);
        Assert.Equal(firstInitial.Materia, secondInitial.Materia);
        Assert.Equal(firstInitial.Gil, secondInitial.Gil);
        Assert.Equal(firstInitial.Characters.Select(CharacterState), secondInitial.Characters.Select(CharacterState));

        Ff7PcExecutableData firstNative = Ff7PcExecutableData.LoadForPlay(first);
        Ff7PcExecutableData secondNative = Ff7PcExecutableData.LoadForPlay(second);
        Assert.Equal(firstNative.CreateInitialPersistentVariables(), secondNative.CreateInitialPersistentVariables());
        Assert.Equal(firstNative.NativeFieldRandomTable, secondNative.NativeFieldRandomTable);
        Assert.Equal(firstNative.NativeSinCos, secondNative.NativeSinCos);
        Assert.Equal(firstNative.InitialParty, secondNative.InitialParty);

        Ff7FieldResources firstField = Ff7FieldResources.Load(first, "ancnt1");
        Ff7FieldResources secondField = Ff7FieldResources.Load(second, "ancnt1");
        Assert.Equal(SHA256.HashData(firstField.Scripts.Data.Span), SHA256.HashData(secondField.Scripts.Data.Span));
        Assert.Equal(firstField.Scripts.Entities.Select(entity => entity.Name), secondField.Scripts.Entities.Select(entity => entity.Name));
        Assert.Equal(firstField.Scripts.Entities.Count, secondField.Scripts.Entities.Count);
        for (int entity = 0; entity < firstField.Scripts.Entities.Count; entity++)
        {
            Assert.Equal(firstField.Scripts.Entities[entity].ScriptOffsets, secondField.Scripts.Entities[entity].ScriptOffsets);
        }
        Assert.Equal(firstField.Scripts.Scale, secondField.Scripts.Scale);
        Assert.Equal(firstField.Scripts.ModelCount, secondField.Scripts.ModelCount);
        Assert.Equal(firstField.Cameras, secondField.Cameras);
        Assert.Equal(firstField.Walkmesh, secondField.Walkmesh);
    }

    private static (byte Id, byte Level, byte Weapon, byte Armor, byte Accessory, ushort Hp, ushort Mp, ushort MaximumHp, ushort MaximumMp, uint Experience) CharacterState(KernelCharacterData character)
    {
        return (character.Id, character.Level, character.Weapon, character.Armor, character.Accessory, character.CurrentHp, character.CurrentMp, character.RecordedMaximumHp, character.RecordedMaximumMp, character.Experience);
    }
}
