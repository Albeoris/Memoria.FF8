using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleEffectCatalogReader
{
    public static ImmutableArray<NativeBattleEffectBinding> Read(byte[] executable)
    {
        return Read(new NativeExecutableMemory(executable));
    }

    public static ImmutableArray<NativeBattleEffectBinding> Read(IGameNativeImageSource memory)
    {
        if (!NativeFieldRuntimeProfile.IsSupportedImage(memory.SourceHash))
        {
            throw new NotSupportedException("Native effect entry bindings require an authenticated supported image.");
        }
        ImmutableArray<NativeBattleEffectBinding>.Builder result = ImmutableArray.CreateBuilder<NativeBattleEffectBinding>(400);
        for (ushort effect = 1; effect <= 400; effect++)
        {
            uint entry = ReadAddress(0xC81774 + 4u * (uint)(effect - 1));
            uint initializer = ReadAddress(0xC81DB8 + 4u * (uint)(effect - 1));
            ValidateCallback(entry);
            ValidateCallback(initializer);
            ImmutableArray<NativeBattleEffectInitializerResource> initializerResources = initializer == 0 ? [] : ReadInitializer(initializer);
            result.Add(new(effect, entry, initializer)
            {
                InitializerIsRet = initializer == 0 ? null : FirstByte(initializer) == 0xC3,
                InitializerResource = initializerResources.Length == 1 ? initializerResources[0] : null,
                InitializerResources = initializerResources.Length > 1 ? initializerResources : null,
                CasterRelativeModels = (entry, initializer) switch
                {
                    (NativeBattleEffect210Profile.Entry, NativeBattleEffect210Profile.Initializer) or
                    (NativeBattleEffect314Profile.Entry, NativeBattleEffect314Profile.Initializer) or
                    (NativeBattleEffect315Profile.Entry, NativeBattleEffect315Profile.Initializer) or
                    (NativeBattleEffect326Profile.Entry, NativeBattleEffect326Profile.Initializer) => [1],
                    (NativeBattleEffect308Profile.Entry, NativeBattleEffect308Profile.Initializer) => [1, 2],
                    _ => []
                },
                AuthoredModelOperands = (entry, initializer) switch
                {
                    (NativeBattleEffect20Profile.Entry, NativeBattleEffect20Profile.Initializer) => [NativeBattleEffect20Profile.DeferredModelOperand],
                    (NativeBattleEffect251Profile.Entry, NativeBattleEffect251Profile.Initializer) => [NativeBattleEffect251Profile.TrailModelOperand],
                    _ => []
                }
            });
        }
        return result.MoveToImmutable();

        uint ReadAddress(uint address)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(memory.Read(address, 4));
        }

        byte FirstByte(uint address)
        {
            return memory.Read(address, 1)[0];
        }

        ReadOnlySpan<byte> Bytes(uint address, int count)
        {
            return memory.Read(address, count);
        }

        ImmutableArray<NativeBattleEffectInitializerResource> ReadInitializer(uint address)
        {
            if (address == NativeBattleEffect140Profile.Initializer)
            {
                ReadOnlySpan<byte> special = Bytes(address, 29);
                if (special[0] != 0x56 || special[1] != 0x68 || special[6] != 0xC7 || special[7] != 5 || BinaryPrimitives.ReadUInt32LittleEndian(special[8..]) != 0x1DCD6E8 || BinaryPrimitives.ReadUInt32LittleEndian(special[12..]) != NativeBattleEffect140Profile.LoaderCallback || special[16] != 0xE8 || address + 21L + BinaryPrimitives.ReadInt32LittleEndian(special[17..]) != 0x571B80 || special[21] != 0x83 || special[22] != 0xC4 || special[23] != 4 || special[24] != 0xA3 || BinaryPrimitives.ReadUInt32LittleEndian(special[25..]) != NativeBattleEffect140Profile.InitializerGlobal)
                {
                    throw new InvalidDataException("Effect140 initializer differs from its texture and loader callback publication.");
                }
                return [ReadResource(BinaryPrimitives.ReadUInt32LittleEndian(special[2..]), NativeBattleEffect140Profile.InitializerGlobal)];
            }
            if (address == 0x6897F0)
            {
                ReadOnlySpan<byte> special = Bytes(address, 29);
                if (special[0] != 0x68 || special[5] != 0xC7 || special[6] != 5 || BinaryPrimitives.ReadUInt32LittleEndian(special[7..]) != 0x1DCD6E8 || BinaryPrimitives.ReadUInt32LittleEndian(special[11..]) != 0x689810 || special[15] != 0xE8 || address + 20L + BinaryPrimitives.ReadInt32LittleEndian(special[16..]) != 0x571B80 || special[20] != 0x83 || special[21] != 0xC4 || special[22] != 4 || special[23] != 0xA3 || BinaryPrimitives.ReadUInt32LittleEndian(special[24..]) != 0x2508410 || special[28] != 0xC3)
                {
                    throw new InvalidDataException("Native Duel opening initializer differs from its original callback and texture publication.");
                }
                return [ReadResource(BinaryPrimitives.ReadUInt32LittleEndian(special[1..]), 0x2508410)];
            }
            ReadOnlySpan<byte> code = Bytes(address, 19);
            if (code[0] != 0x68 || code[5] != 0xE8 || address + 10L + BinaryPrimitives.ReadInt32LittleEndian(code[6..]) != 0x571B80)
            {
                return [];
            }
            if (code[10] == 0x83 && code[11] == 0xC4 && code[12] == 4 && code[13] == 0xA3 && code[18] == 0xC3)
            {
                return [ReadResource(BinaryPrimitives.ReadUInt32LittleEndian(code[1..]), BinaryPrimitives.ReadUInt32LittleEndian(code[14..]))];
            }
            uint nameAddress = BinaryPrimitives.ReadUInt32LittleEndian(code[1..]);
            uint cursor = address + 10;
            ImmutableArray<NativeBattleEffectInitializerResource>.Builder resources = ImmutableArray.CreateBuilder<NativeBattleEffectInitializerResource>();
            while (true)
            {
                code = Bytes(cursor, 15);
                if (code[0] == 0x83 && code[1] == 0xC4 && unchecked((sbyte)code[2]) == 4 * (resources.Count + 1) && code[3] == 0xA3 && code[8] == 0xC3)
                {
                    resources.Add(ReadResource(nameAddress, BinaryPrimitives.ReadUInt32LittleEndian(code[4..])));
                    if (resources.Select(resource => resource.GlobalAddress).Distinct().Count() != resources.Count)
                    {
                        throw new InvalidDataException("Native resource initializer aliases its publication globals.");
                    }
                    return resources.ToImmutable();
                }
                if (code[0] != 0x68 || code[5] != 0xA3 || code[10] != 0xE8 || cursor + 15L + BinaryPrimitives.ReadInt32LittleEndian(code[11..]) != 0x571B80)
                {
                    return [];
                }
                resources.Add(ReadResource(nameAddress, BinaryPrimitives.ReadUInt32LittleEndian(code[6..])));
                nameAddress = BinaryPrimitives.ReadUInt32LittleEndian(code[1..]);
                cursor += 15;
            }
        }

        NativeBattleEffectInitializerResource ReadResource(uint nameAddress, uint global)
        {
            if (!memory.IsWritableRange(global, 4))
            {
                throw new InvalidDataException("Native initializer global is outside its writable image storage.");
            }
            int length = 0;
            while (Bytes(checked(nameAddress + (uint)length), 1)[0] != 0)
            {
                length++;
            }
            return new(Encoding.ASCII.GetString(Bytes(nameAddress, length)), global);
        }

        void ValidateCallback(uint address)
        {
            if (address == 0)
            {
                return;
            }
            if (!memory.IsExecutableAddress(address))
            {
                throw new InvalidDataException($"Native effect callback{address:X} is outside executable image code.");
            }
        }
    }
}

public sealed partial class GameAssets
{
    private ImmutableArray<NativeBattleEffectBinding> nativeEffectCatalog;

    public ImmutableArray<NativeBattleEffectBinding> ReadNativeEffectCatalog()
    {
        return ReadNativeEffectCatalog(null);
    }

    private ImmutableArray<NativeBattleEffectBinding> ReadNativeEffectCatalog(NativeBattleEffectPlanCache? originalPlan, IFlArchive? selectedMagic = null)
    {
        if (nativeEffectCatalog.IsDefault)
        {
            _ = GameDataResources.RequireNativeRuntimeProfile(resources);
            IGameNativeMemorySource memory = ReadNativeMemory();
            IGameNativeImageSource image = memory as IGameNativeImageSource ?? throw new NotSupportedException("Native effect entry bindings require retained guest image section permissions.");
            ImmutableArray<NativeBattleEffectBinding> catalog = originalPlan?.Read(image) ?? NativeBattleEffectCatalogReader.Read(image);
            NativeBattleEffectBinding fire = catalog[1];
            if (fire.Entry != 0x6298A0 || fire.Initializer != 0x629880)
            {
                throw new InvalidDataException("Native Fire binding differs from its original resource initializer.");
            }
            if (fire.InitializerResource != new NativeBattleEffectInitializerResource("mag001.tim", 0x24CBD68))
            {
                throw new InvalidDataException("Native Fire resource loader differs from its original571B80/global-store contract.");
            }
            using IFlArchive? ownedMagic = selectedMagic is null && overrides is not null ? OpenArchive("magic") : null;
            //6298A0 passes DED5FC to5099A0; its next static object is the first Fire sprite at DEDC2C.
            NativeBattleEffectProgramResources program = new(new("FF8_EN:DED5FC", NativeBattleEffectStaticResourcesReader.Read(memory, 0xDED5FC, 0x630)), [NativeBattleEffectStaticResourcesReader.ReadSprite(memory, 0xDEDC2C), NativeBattleEffectStaticResourcesReader.ReadSprite(memory, 0xDEDDD8), NativeBattleEffectStaticResourcesReader.ReadSprite(memory, 0xDEDF84)], BinaryPrimitives.ReadUInt32LittleEndian(NativeBattleEffectStaticResourcesReader.Read(memory, 0xDEE130, 4).AsSpan()));
            ImmutableArray<NativeBattleEffectBinding> timed = NativeEffectProgramAliases.Apply(catalog.SetItem(1, fire with { InitializerAsset = new("mag001.tim", NativeBattleTelemetry.Immutable(1153, ReadNativeEffectResource(selectedMagic ?? ownedMagic, "mag001.tim"))), ProgramResources = program, SingleTargetParticleDelay = NativeEffectPresentationPolicies.SingleTargetParticleDelay(resources, fire.Effect) }), image, resources);
            nativeEffectCatalog = NativeCinematicProgramAliases.Apply(timed, image, resources);
        }
        return nativeEffectCatalog;
    }

    public ImmutableArray<NativeBattleEffectBinding> ReadNativeEffectCatalogForEffects(IEnumerable<ushort> effects)
    {
        return ReadNativeEffectCatalogForEffects(effects, null);
    }

    public ImmutableArray<NativeBattleEffectBinding> ReadNativeEffectCatalogForEffects(IEnumerable<ushort> effects, NativeBattleEffectPlanCache? originalPlan)
    {
        ArgumentNullException.ThrowIfNull(effects);
        ushort[] requested = effects.Distinct().ToArray();
        if (requested.Any(effect => effect is < 1 or > 400))
        {
            throw new ArgumentOutOfRangeException(nameof(effects), "Native effect materialization requires original effect IDs1..400.");
        }
        using IFlArchive? magic = overrides is not null ? OpenArchive("magic") : null;
        ImmutableArray<NativeBattleEffectBinding> catalog = ReadNativeEffectCatalog(originalPlan, magic);
        foreach (ushort requestedEffect in requested)
        {
            int index = catalog[requestedEffect - 1].Entry == 0 ? 0 : requestedEffect - 1;
            NativeBattleEffectBinding binding = catalog[index];
            if (binding.Effect == requestedEffect && NativeEffectPresentationPolicies.SuppressedMissInnateStatuses(this.resources, requestedEffect) is ushort mask)
            {
                binding = binding with { SuppressedMissInnateStatuses = mask };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 32)
            {
                binding = binding with { ProtectResources = ReadNativeProtectResources() };
            }
            if (binding.Effect == 33)
            {
                binding = binding with { ShellResources = ReadNativeShellResources() };
            }
            if (binding.Effect == 226)
            {
                binding = binding with { WhiteWind226Resources = ReadNativeWhiteWind226Resources() };
            }
            if (binding.Effect == 26)
            {
                binding = binding with { Clash26Resources = ReadNativeClash26Resources() };
            }
            if (binding.Effect == 145)
            {
                binding = binding with { Sleep145Resources = ReadNativeSleep145Resources() };
            }
            if (binding.Effect == 47)
            {
                if (binding.Entry != 0x82A7F0 || binding.Initializer != 0x82A7D0 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag046.tim", 0x264B3C8) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Curse requires its original entry and initializer resource identity.");
                }
                NativeBattleCurse47Resources curse = ReadNativeCurse47Resources();
                binding = binding with { Curse47Resources = curse, InitializerAsset = curse.MainTim };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 8)
            {
                if (binding.Entry != 0x8C4980 || binding.Initializer != 0x8C4960 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag007.tim", 0x2758500) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Native Doom differs from its original module and texture initializer identity.");
                }
                NativeBattleDoom8Resources doom = ReadNativeDoom8Resources();
                binding = binding with { Doom8Resources = doom, InitializerAsset = doom.MainTim };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 9)
            {
                if (binding.Entry != 0x8C0380 || binding.Initializer != 0x8C0360 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag008.tim", 0x274EFE8) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect9 differs from its original module and initializer identity.");
                }
                NativeBattleEffect9Resources effect9Resources = ReadNativeEffect9Resources();
                binding = binding with { Effect9Resources = effect9Resources, InitializerAsset = effect9Resources.MainTim };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 260)
            {
                if (binding.Entry != 0x690690 || binding.Initializer != 0x6906A0 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag069-259.tim", 0x2508610) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Shockwave Pulsar requires its original entry and initializer resource identity.");
                }
                binding = binding with { ShockwavePulsar260Resources = ReadNativeShockwavePulsar260Resources() };
            }
            if (binding.Effect == 307)
            {
                if (binding.Entry != 0x5A1170 || binding.Initializer != 0x5A1150 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag009.tim", 0x2242578) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Ray-Bomb requires its original entry and initializer resource identity.");
                }
                binding = binding with { RayBomb307Resources = ReadNativeRayBomb307Resources() };
            }
            if (binding.Effect == 184)
            {
                if (binding.Entry != 0x5C7FC0 || binding.Initializer != 0x5C7FA0 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag153.tim", 0x22D7DE8) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Ultra Waves requires its original entry and initializer resource identity.");
                }
                binding = binding with { UltraWaves184Resources = ReadNativeUltraWaves184Resources() };
            }
            if (binding.Effect == 275)
            {
                if (binding.Entry != 0x687B40 || binding.Initializer != 0x687B50 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag125.tim", 0x2508350) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Electrocute requires its original entry and initializer resource identity.");
                }
                binding = binding with { Electrocute275Resources = ReadNativeElectrocute275Resources() };
            }
            if (binding.Effect == 126)
            {
                if (binding.Entry != NativeBattleElectricDischarge126Profile.Entry || binding.Initializer != NativeBattleElectricDischarge126Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag125.tim", NativeBattleElectricDischarge126Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Electric Discharge requires its original entry and initializer resource identity.");
                }
                binding = binding with { ElectricDischarge126Resources = ReadNativeElectricDischarge126Resources() };
            }
            if (binding.Effect == 131)
            {
                if (binding.Entry != NativeBattleBadBreath131Profile.Entry || binding.Initializer != NativeBattleBadBreath131Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag130-299.tim", NativeBattleBadBreath131Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Bad Breath requires its original entry and initializer resource identity.");
                }
                binding = binding with { BadBreath131Resources = ReadNativeBadBreath131Resources() };
            }
            if (binding.Effect == 135)
            {
                if (binding.Entry != NativeBattleReflectBeam135Profile.Entry || binding.Initializer != NativeBattleReflectBeam135Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag134.tim", NativeBattleReflectBeam135Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Reflect Beam requires its original entry and initializer resource identity.");
                }
                binding = binding with { ReflectBeam135Resources = ReadNativeReflectBeam135Resources() };
            }
            if (binding.Effect == 136)
            {
                if (binding.Entry != NativeBattleOilShot136Profile.Entry || binding.Initializer != NativeBattleOilShot136Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag135.tim", NativeBattleOilShot136Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("OilShot requires its original entry and initializer resource identity.");
                }
                binding = binding with { OilShot136Resources = ReadNativeOilShot136Resources() };
            }
            if (binding.Effect == 132)
            {
                if (binding.Entry != NativeBattleDisolvingAcid132Profile.Entry || binding.Initializer != NativeBattleDisolvingAcid132Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag131.tim", NativeBattleDisolvingAcid132Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("DisolvingAcid requires its original entry and initializer resource identity.");
                }
                binding = binding with { DisolvingAcid132Resources = ReadNativeDisolvingAcid132Resources() };
            }
            if (binding.Effect == 128)
            {
                if (binding.Entry != NativeBattleGastricJuice128Profile.Entry || binding.Initializer != NativeBattleGastricJuice128Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag127.tim", NativeBattleGastricJuice128Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("GastricJuice requires its original entry and initializer resource identity.");
                }
                binding = binding with { GastricJuice128Resources = ReadNativeGastricJuice128Resources() };
            }
            if (binding.Effect == 138)
            {
                if (binding.Entry != NativeBattleSaliva138Profile.Entry || binding.Initializer != NativeBattleSaliva138Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag137.tim", NativeBattleSaliva138Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Saliva requires its original entry and initializer resource identity.");
                }
                binding = binding with { Saliva138Resources = ReadNativeSaliva138Resources() };
            }
            if (binding.Effect == 137)
            {
                if (binding.Entry != NativeBattleOilBlast137Profile.Entry || binding.Initializer != NativeBattleOilBlast137Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag136.tim", NativeBattleOilBlast137Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Oil Blast requires its original entry and initializer resource identity.");
                }
                binding = binding with { OilBlast137Resources = ReadNativeOilBlast137Resources() };
            }
            if (binding.Effect == 158)
            {
                if (binding.Entry != NativeBattleMeltEye158Profile.Entry || binding.Initializer != NativeBattleMeltEye158Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag157.tim", NativeBattleMeltEye158Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Melt-Eye requires its original entry and initializer resource identity.");
                }
                binding = binding with { MeltEye158Resources = ReadNativeMeltEye158Resources() };
            }
            if (binding.Effect == 101)
            {
                if (binding.Entry != NativeBattleEffect101Profile.Entry || binding.Initializer != NativeBattleEffect101Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag100.tim", NativeBattleEffect101Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect101 requires its original entry and initializer resource identity.");
                }
                binding = binding with { Effect101Resources = ReadNativeEffect101Resources() };
            }
            if (binding.Effect == 217)
            {
                if (binding.Entry != NativeBattleEnergyBomber217Profile.Entry || binding.Initializer != NativeBattleEnergyBomber217Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag216.tim", NativeBattleEnergyBomber217Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Energy Bomber requires its original entry and initializer resource identity.");
                }
                binding = binding with { EnergyBomber217Resources = ReadNativeEnergyBomber217Resources() };
            }
            if (binding.Effect == 133)
            {
                if (binding.Entry != NativeBattleHypnotize133Profile.Entry || binding.Initializer != NativeBattleHypnotize133Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag132.tim", NativeBattleHypnotize133Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Hypnotize requires its original entry and initializer resource identity.");
                }
                binding = binding with { Hypnotize133Resources = ReadNativeHypnotize133Resources() };
            }
            if (binding.Effect == 134)
            {
                if (binding.Entry != NativeBattleBeamLaser134Profile.Entry || binding.Initializer != NativeBattleBeamLaser134Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag133.tim", NativeBattleBeamLaser134Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Beam Laser requires its original entry and initializer resource identity.");
                }
                binding = binding with { BeamLaser134Resources = ReadNativeBeamLaser134Resources() };
            }
            if (binding.Effect is 177 or 178)
            {
                NativeBattleNeedlesFamilyProfile profile = NativeBattleNeedlesFamilyProfile.ForEffect(binding.Effect);
                if (binding.Entry != profile.Entry || binding.Initializer != profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag176.tim", profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Needles requires its original entry and initializer resource identity.");
                }
                binding = binding with { NeedlesFamilyResources = ReadNativeNeedlesFamilyResources(binding.Effect) };
            }
            if (binding.Effect == 71)
            {
                if (binding.Entry != 0x7D6150 || binding.Initializer != 0x7D6130 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag070.tim", 0x25FA408) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Laser Eye requires its original entry and initializer resource identity.");
                }
                binding = binding with { LaserEye71Resources = ReadNativeLaserEye71Resources() };
            }
            if (binding.Effect == 30)
            {
                if (binding.Entry != NativeBattleEffect30Profile.Entry || binding.Initializer != NativeBattleEffect30Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag029.tim", NativeBattleEffect30Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect30 requires its original entry and initializer resource identity.");
                }
                binding = binding with { Effect30Resources = ReadNativeEffect30Resources() };
            }
            if (binding.Effect == 130)
            {
                if (binding.Entry != 0x6B4240 || binding.Initializer != 0x6B4250 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag129.tim", 0x25210AC) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Eerie Sound Wave requires its original entry and initializer resource identity.");
                }
                binding = binding with { EerieSoundWave130Resources = ReadNativeEerieSoundWave130Resources() };
            }
            if (binding.Effect == 127)
            {
                if (binding.Entry != 0x6B93A0 || binding.Initializer != 0x6B93B0 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag126.tim", 0x2521278) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Petrify Stare requires its original entry and initializer resource identity.");
                }
                binding = binding with { PetrifyStare127Resources = ReadNativePetrifyStare127Resources() };
            }
            if (binding.Effect == 317)
            {
                if (binding.Entry != 0x65F840 || binding.Initializer != 0x65F850 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag127.tim", 0x2505494) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Acid requires its original entry and initializer resource identity.");
                }
                binding = binding with { Acid317Resources = ReadNativeAcid317Resources() };
            }
            if (binding.Effect == 305)
            {
                if (binding.Entry != 0x5A57D0 || binding.Initializer != 0x5A57B0 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag149.tim", 0x2247780) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Gatling Gun requires its original entry and initializer resource identity.");
                }
                binding = binding with { GatlingGun305Resources = ReadNativeGatlingGun305Resources() };
            }
            if (binding.Effect == 306)
            {
                if (binding.Entry != 0x5A2C90 || binding.Initializer != 0x5A2C70 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag173.tim", 0x2244220) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Degenerator requires its original entry and initializer resource identity.");
                }
                binding = binding with { Degenerator306Resources = ReadNativeDegenerator306Resources() };
            }
            if (binding.Effect == 300)
            {
                if (binding.Entry != 0x66EF00 || binding.Initializer != 0x66EF10 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag130-299.tim", 0x25077A0) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Bad Breath requires its original entry and initializer resource identity.");
                }
                binding = binding with { BadBreath300Resources = ReadNativeBadBreath300Resources() };
            }
            if (binding.Effect == 299)
            {
                if (binding.Entry != 0x66FCC0 || binding.Initializer != 0x66FCD0 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag283-298.tim", 0x2507810) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Micro Missiles requires its original entry and initializer resource identity.");
                }
                binding = binding with { MicroMissiles299Resources = ReadNativeMicroMissiles299Resources() };
            }
            if (binding.Effect == 297)
            {
                if (binding.Entry != 0x673000 || binding.Initializer != 0x673010 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag296.tim", 0x2507908) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Blue Magic White Wind requires its original entry and initializer resource identity.");
                }
                binding = binding with { WhiteWind297Resources = ReadNativeWhiteWind297Resources() };
            }
            if (binding.Effect == 74)
            {
                if (binding.Entry != 0x7C4460 || binding.Initializer != 0x7C4440 || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag013-073-344.tim", 0x25EC518) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("LV?Death requires its original entry and initializer resource identity.");
                }
                binding = binding with { DeathResources = ReadNativeLevelDeath74Resources().FamilyResources() };
            }
            if (binding.Effect == 14)
            {
                binding = binding with { DeathResources = ReadNativeDeathResources() };
            }
            if (binding.Effect == 152)
            {
                binding = binding with { Ultrasonic152Resources = ReadNativeUltrasonic152Resources() };
            }
            if (binding.Effect == 180)
            {
                binding = binding with { Suicide180Resources = ReadNativeSuicide180Resources() };
            }
            if (binding.Effect == 108)
            {
                binding = binding with { Berserk108Resources = ReadNativeBerserk108Resources() };
            }
            if (binding.Effect == 123)
            {
                binding = binding with { Slow123Resources = ReadNativeSlow123Resources() };
            }
            if (binding.Effect == 125)
            {
                binding = binding with { Haste125Resources = ReadNativeHaste125Resources() };
            }
            if (binding.Effect == 273)
            {
                binding = binding with { MadRush273Resources = ReadNativeMadRush273Resources() };
            }
            if (binding.Effect == 115)
            {
                binding = binding with { Float115Resources = ReadNativeFloat115Resources() };
            }
            if (binding.Effect == 121)
            {
                binding = binding with { BlindResources = ReadNativeBlindResources() };
            }
            if (binding.Effect == 147)
            {
                binding = binding with { Regen147Resources = ReadNativeRegen147Resources() };
            }
            if (binding.Effect == 280)
            {
                binding = binding with { FullCure280Resources = ReadNativeFullCure280Resources() };
            }
            if (binding.Effect == 124)
            {
                binding = binding with { Flare124Resources = ReadNativeFlare124Resources() };
            }
            if (binding.Effect == 114)
            {
                binding = binding with { ZombieResources = ReadNativeZombieResources() };
            }
            if (binding.Effect == 119)
            {
                binding = binding with { Stop119Resources = ReadNativeStop119Resources() };
            }
            if (binding.Effect == 288)
            {
                binding = binding with { Rapture288Resources = ReadNativeRapture288Resources() };
            }
            if (binding.Effect == 117)
            {
                binding = binding with { Break117Resources = ReadNativeBreak117Resources() };
            }
            if (binding.Effect == 149)
            {
                binding = binding with { Ultima149Resources = ReadNativeUltima149Resources() };
            }
            if (binding.Effect == 189)
            {
                binding = binding with { Wall189Resources = ReadNativeWall189Resources() };
            }
            if (binding.Effect == 38)
            {
                binding = binding with { Quake38Resources = ReadNativeQuake38Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 85)
            {
                binding = binding with { TheEnd85Resources = ReadNativeTheEnd85Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 34)
            {
                binding = binding with { Pain34Resources = ReadNativePain34Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 109)
            {
                binding = binding with { Dispel109Resources = ReadNativeDispel109Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 146)
            {
                binding = binding with { Tornado146Resources = ReadNativeTornado146Resources() };
            }
            if (binding.Effect == 56)
            {
                binding = binding with { Absorb56Resources = ReadNativeAbsorb56Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 39)
            {
                binding = binding with { Drain39Resources = ReadNativeDrain39Resources() };
            }
            if (binding.Effect == 41)
            {
                binding = binding with { Dribble41Resources = ReadNativeDribble41Resources() };
            }
            if (binding.Effect == 42)
            {
                binding = binding with { Shoot42Resources = ReadNativeShoot42Resources() };
            }
            if (binding.Effect == 36)
            {
                binding = binding with { Confuse36Resources = ReadNativeConfuse36Resources() };
            }
            if (binding.Effect == 110)
            {
                binding = binding with { Control110Resources = ReadNativeControl110Resources() };
            }
            if (binding.Effect == 17)
            {
                binding = binding with { Landing17Resources = ReadNativeLanding17Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 179)
            {
                binding = binding with { BombGlow179Resources = ReadNativeBombGlow179Resources() };
            }
            if (binding.Effect == 276)
            {
                binding = binding with { XatmDeath276Resources = ReadNativeXatmDeath276Resources() };
            }
            if (binding.Effect == 10)
            {
                binding = binding with { RayBomb10Resources = ReadNativeRayBomb10Resources() };
            }
            if (binding.Effect == 277)
            {
                binding = binding with { FunguarLaser277Resources = ReadNativeFunguarLaser277Resources() };
            }
            if (binding.Effect == 283)
            {
                if (binding.Entry != NativeBattleEffect283Profile.Entry || binding.Initializer != NativeBattleEffect283Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag282.tim", NativeBattleEffect283Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect283 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect283Resources = ReadNativeEffect283Resources() };
            }
            if (binding.Effect == 69)
            {
                if (binding.Entry != NativeBattleEffect69Profile.Entry || binding.Initializer != NativeBattleEffect69Profile.Initializer || binding.InitializerIsRet != true || binding.InitializerResource is not null || binding.InitializerResources is not null || binding.InitializerAsset is not null)
                {
                    throw new InvalidDataException("Effect69 requires its original entry and empty initializer contract.");
                }
                binding = binding with { Effect69Resources = ReadNativeEffect69Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 64)
            {
                if (binding.Entry != NativeBattleEffect64Profile.Entry || binding.Initializer != NativeBattleEffect64Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag063.tim", NativeBattleEffect64Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect64 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect64Resources = ReadNativeEffect64Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 65)
            {
                if (binding.Entry != NativeBattleEffect65Profile.Entry || binding.Initializer != NativeBattleEffect65Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag064.tim", NativeBattleEffect65Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect65 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect65Resources = ReadNativeEffect65Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 66)
            {
                if (binding.Entry != NativeBattleEffect66Profile.Entry || binding.Initializer != NativeBattleEffect66Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag065.tim", NativeBattleEffect66Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect66 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect66Resources = ReadNativeEffect66Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 68)
            {
                if (binding.Entry != NativeBattleEffect68Profile.Entry || binding.Initializer != NativeBattleEffect68Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag039-067.tim", NativeBattleEffect68Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect68 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect68Resources = ReadNativeEffect68Resources(), ScanTextResources = ReadNativeScanTextResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 174)
            {
                if (binding.Entry != NativeBattleEffect174Profile.Entry || binding.Initializer != NativeBattleEffect174Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag173.tim", NativeBattleEffect174Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect174 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect174Resources = ReadNativeEffect174Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 207)
            {
                if (binding.Entry != NativeBattleEffect207Profile.Entry || binding.Initializer != NativeBattleEffect207Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag206.tim", NativeBattleEffect207Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect207 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect207Resources = ReadNativeEffect207Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 209)
            {
                if (binding.Entry != NativeBattleEffect209Profile.Entry || binding.Initializer != NativeBattleEffect209Profile.Initializer || binding.InitializerIsRet != true || binding.InitializerResource is not null || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect209 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect209Resources = ReadNativeEffect209Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 210)
            {
                if (binding.Entry != NativeBattleEffect210Profile.Entry || binding.Initializer != NativeBattleEffect210Profile.Initializer || binding.InitializerIsRet != true || binding.InitializerResource is not null || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect210 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect210Resources = ReadNativeEffect210Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 319)
            {
                if (binding.Entry != NativeBattleEffect319Profile.Entry || binding.Initializer != NativeBattleEffect319Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag318.tim", NativeBattleEffect319Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect319 requires its entry and texture initializer contract.");
                }
                binding = binding with { Effect319Resources = ReadNativeEffect319Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 324)
            {
                if (binding.Entry != NativeBattleEffect324Profile.Entry || binding.Initializer != NativeBattleEffect324Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag323.tim", NativeBattleEffect324Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect324 requires its entry and texture initializer contract.");
                }
                binding = binding with { Effect324Resources = ReadNativeEffect324Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 285)
            {
                if (binding.Entry != NativeBattleEffect285Profile.Entry || binding.Initializer != NativeBattleEffect285Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag284.tim", NativeBattleEffect285Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect285 requires its entry and texture initializer contract.");
                }
                binding = binding with { Effect285Resources = ReadNativeEffect285Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 322)
            {
                if (binding.Entry != NativeBattleEffect322Profile.Entry || binding.Initializer != NativeBattleEffect322Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag321.tim", NativeBattleEffect322Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect322 requires its entry and texture initializer contract.");
                }
                binding = binding with { Effect322Resources = ReadNativeEffect322Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 323)
            {
                if (binding.Entry != NativeBattleEffect323Profile.Entry || binding.Initializer != NativeBattleEffect323Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag322.tim", NativeBattleEffect323Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect323 requires its entry and texture initializer contract.");
                }
                binding = binding with { Effect323Resources = ReadNativeEffect323Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 316)
            {
                if (binding.Entry != NativeBattleEffect316Profile.Entry || binding.Initializer != NativeBattleEffect316Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag315.tim", NativeBattleEffect316Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect316 requires its entry and texture initializer contract.");
                }
                binding = binding with { Effect316Resources = ReadNativeEffect316Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 318)
            {
                if (binding.Entry != NativeBattleEffect318Profile.Entry || binding.Initializer != NativeBattleEffect318Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag317.tim", NativeBattleEffect318Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect318 requires its entry and texture initializer contract.");
                }
                binding = binding with { Effect318Resources = ReadNativeEffect318Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 321)
            {
                if (binding.Entry != NativeBattleEffect321Profile.Entry || binding.Initializer != NativeBattleEffect321Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag320.tim", NativeBattleEffect321Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect321 requires its entry and texture initializer contract.");
                }
                binding = binding with { Effect321Resources = ReadNativeEffect321Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 313)
            {
                if (binding.Entry != NativeBattleEffect313Profile.Entry || binding.Initializer != NativeBattleEffect313Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag312.tim", NativeBattleEffect313Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect313 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect313Resources = ReadNativeEffect313Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 63)
            {
                if (binding.Entry != NativeBattleEffect63Profile.Entry || binding.Initializer != NativeBattleEffect63Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag062.tim", NativeBattleEffect63Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect63 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect63Resources = ReadNativeEffect63Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 54)
            {
                if (binding.Entry != NativeBattleEffect54Profile.Entry || binding.Initializer != NativeBattleEffect54Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag053.tim", NativeBattleEffect54Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect54 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect54Resources = ReadNativeEffect54Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 290)
            {
                if (binding.Entry != NativeBattleEffect290Profile.Entry || binding.Initializer != NativeBattleEffect290Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag289.tim", NativeBattleEffect290Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect290 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect290Resources = ReadNativeEffect290Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 287)
            {
                if (binding.Entry != NativeBattleEffect287Profile.Entry || binding.Initializer != NativeBattleEffect287Profile.Initializer || binding.InitializerIsRet != true || binding.InitializerResource is not null || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect287 requires its entry and return-only initializer contract.");
                }
                binding = binding with { Effect287Resources = ReadNativeEffect287Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 301)
            {
                if (binding.Entry != NativeBattleEffect301Profile.Entry || binding.Initializer != NativeBattleEffect301Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag300.tim", NativeBattleEffect301Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect301 requires its entry and texture initializer contract.");
                }
                binding = binding with { Effect301Resources = ReadNativeEffect301Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 227)
            {
                if (binding.Entry != NativeBattleEffect227Profile.Entry || binding.Initializer != NativeBattleEffect227Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag226.tim", NativeBattleEffect227Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect227 requires its entry and texture initializer contract.");
                }
                binding = binding with { Effect227Resources = ReadNativeEffect227Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 213)
            {
                if (binding.Entry != NativeBattleEffect213Profile.Entry || binding.Initializer != NativeBattleEffect213Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag212.tim", NativeBattleEffect213Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect213 requires its entry and texture initializer contract.");
                }
                binding = binding with { Effect213Resources = ReadNativeEffect213Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 173)
            {
                if (binding.Entry != NativeBattleEffect173Profile.Entry || binding.Initializer != NativeBattleEffect173Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag172.tim", NativeBattleEffect173Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect173 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect173Resources = ReadNativeEffect173Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 167)
            {
                if (binding.Entry != NativeBattleEffect167Profile.Entry || binding.Initializer != NativeBattleEffect167Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag166.tim", NativeBattleEffect167Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect167 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect167Resources = ReadNativeEffect167Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 166)
            {
                if (binding.Entry != NativeBattleEffect166Profile.Entry || binding.Initializer != NativeBattleEffect166Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag311.tim", NativeBattleEffect166Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect166 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect166Resources = ReadNativeEffect166Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 140)
            {
                if (binding.Entry != NativeBattleEffect140Profile.Entry || binding.Initializer != NativeBattleEffect140Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag139.tim", NativeBattleEffect140Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect140 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect140Resources = ReadNativeEffect140Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 76)
            {
                if (binding.Entry != NativeBattleEffect76Profile.Entry || binding.Initializer != NativeBattleEffect76Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag075.tim", NativeBattleEffect76Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect76 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect76Resources = ReadNativeEffect76Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 80)
            {
                if (binding.Entry != NativeBattleEffect80Profile.Entry || binding.Initializer != NativeBattleEffect80Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag079.tim", NativeBattleEffect80Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect80 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect80Resources = ReadNativeEffect80Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 344)
            {
                if (binding.Entry != NativeBattleEffect344Profile.Entry || binding.Initializer != NativeBattleEffect344Profile.Initializer || binding.InitializerIsRet != true || binding.InitializerResource is not null || binding.InitializerResources is not null || binding.InitializerAsset is not null || binding.InitializerAssets is not null)
                {
                    throw new InvalidDataException("Effect344 requires its original entry and empty initializer contract.");
                }
                binding = binding with { Effect344Resources = ReadNativeEffect344Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 70)
            {
                if (binding.Entry != NativeBattleEffect70Profile.Entry || binding.Initializer != NativeBattleEffect70Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag069-259.tim", NativeBattleEffect70Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect70 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect70Resources = ReadNativeEffect70Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 79)
            {
                if (binding.Entry != NativeBattleEffect79Profile.Entry || binding.Initializer != NativeBattleEffect79Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag078.tim", NativeBattleEffect79Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect79 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect79Resources = ReadNativeEffect79Resources() };
            }
            if (binding.Effect == 83)
            {
                if (binding.Entry != NativeBattleEffect83Profile.Entry || binding.Initializer != NativeBattleEffect83Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag082.tim", NativeBattleEffect83Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect83 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect83Resources = ReadNativeEffect83Resources() };
            }
            if (binding.Effect == 312)
            {
                if (binding.Entry != NativeBattleEffect312Profile.Entry || binding.Initializer != NativeBattleEffect312Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource(NativeBattleEffect312Profile.InitializerTextureName, NativeBattleEffect312Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect312 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect312Resources = ReadNativeEffect312Resources() };
            }
            if (binding.Effect == 31)
            {
                if (binding.Entry != NativeBattleEffect31Profile.Entry || binding.Initializer != NativeBattleEffect31Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource(NativeBattleEffect31Profile.InitializerTextureName, NativeBattleEffect31Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect31 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect31Resources = ReadNativeEffect31Resources() };
            }
            if (binding.Effect == 308)
            {
                if (binding.Entry != NativeBattleEffect308Profile.Entry || binding.Initializer != NativeBattleEffect308Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource(NativeBattleEffect308Profile.TextureName, NativeBattleEffect308Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect308 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect308Resources = ReadNativeEffect308Resources() };
            }
            if (binding.Effect == 251)
            {
                if (binding.Entry != NativeBattleEffect251Profile.Entry || binding.Initializer != NativeBattleEffect251Profile.Initializer || binding.InitializerIsRet != true || binding.InitializerResource is not null || binding.InitializerResources is not null || binding.InitializerAsset is not null || binding.InitializerAssets is not null)
                {
                    throw new InvalidDataException("Effect251 requires its original entry and return-only initializer contract.");
                }
                binding = binding with { Effect251Resources = ReadNativeEffect251Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 320)
            {
                if (binding.Entry != NativeBattleEffect320Profile.Entry || binding.Initializer != NativeBattleEffect320Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource(NativeBattleEffect320Profile.TextureName, NativeBattleEffect320Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect320 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect320Resources = ReadNativeEffect320Resources() };
            }
            if (binding.Effect == 345)
            {
                if (binding.Entry != NativeBattleEffect345Profile.Entry || binding.Initializer != NativeBattleEffect345Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource(NativeBattleEffect345Resources.TextureName, NativeBattleEffect345Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect345 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect345Resources = ReadNativeEffect345Resources() };
            }
            if (binding.Effect == 289)
            {
                if (binding.Entry != NativeBattleEffect289Profile.Entry || binding.Initializer != NativeBattleEffect289Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag288.tim", NativeBattleEffect289Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect289 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect289Resources = ReadNativeEffect289Resources() };
            }
            if (binding.Effect == 315)
            {
                if (binding.Entry != NativeBattleEffect315Profile.Entry || binding.Initializer != NativeBattleEffect315Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag314.tim", NativeBattleEffect315Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect315 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect315Resources = ReadNativeEffect315Resources() };
            }
            if (binding.Effect == 303)
            {
                if (binding.Entry != NativeBattleEffect303Profile.Entry || binding.Initializer != NativeBattleEffect303Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag302.tim", NativeBattleEffect303Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect303 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect303Resources = ReadNativeEffect303Resources() };
            }
            if (binding.Effect == 218)
            {
                if (binding.Entry != NativeBattleEffect218Profile.Entry || binding.Initializer != NativeBattleEffect218Profile.Initializer || binding.InitializerIsRet != true || binding.InitializerResource is not null || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect218 requires its original entry and empty initializer contract.");
                }
                binding = binding with { Effect218Resources = ReadNativeEffect218Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 326)
            {
                if (binding.Entry != NativeBattleEffect326Profile.Entry || binding.Initializer != NativeBattleEffect326Profile.Initializer || binding.InitializerIsRet != true || binding.InitializerResource is not null || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect326 requires its original entry and empty initializer contract.");
                }
                binding = binding with { Effect326Resources = ReadNativeEffect326Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 187)
            {
                if (binding.Entry != NativeBattleEffect187Profile.Entry || binding.Initializer != NativeBattleEffect187Profile.Initializer || binding.InitializerIsRet != true || binding.InitializerResource is not null || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect187 requires its original entry and empty initializer contract.");
                }
                binding = binding with { Effect187Resources = ReadNativeEffect187Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect is 271 or 272)
            {
                uint entry = binding.Effect == 271 ? 0x68F550u : 0x68DC70u;
                uint initializer = binding.Effect == 271 ? 0x68F560u : 0x68DC80u;
                if (binding.Entry != entry || binding.Initializer != initializer || binding.InitializerIsRet != false || binding.InitializerResource?.Name != $"mag{binding.Effect - 1}.tim" || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Native level effect requires its original entry and texture initializer contract.");
                }
                binding = binding with { LevelResources = ReadNativeLevelResources(binding.Effect) };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 338)
            {
                if (binding.Entry != NativeBattleEffect338Profile.Entry || binding.Initializer != NativeBattleEffect338Profile.Initializer || binding.InitializerIsRet != true || binding.InitializerResource is not null || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect338 requires its original entry and empty initializer contract.");
                }
                binding = binding with { Effect338Resources = ReadNativeEffect338Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 314)
            {
                if (binding.Entry != NativeBattleEffect314Profile.Entry || binding.Initializer != NativeBattleEffect314Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag313.tim", NativeBattleEffect314Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect314 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect314Resources = ReadNativeEffect314Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 298)
            {
                if (binding.Entry != NativeBattleEffect298Profile.Entry || binding.Initializer != NativeBattleEffect298Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag297.tim", NativeBattleEffect298Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect298 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect298Resources = ReadNativeEffect298Resources() };
            }
            if (binding.Effect == 279)
            {
                if (binding.Entry != NativeBattleMegaSpark279Profile.Entry || binding.Initializer != NativeBattleMegaSpark279Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag278.tim", NativeBattleMegaSpark279Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Mega Spark requires its original entry and texture initializer contract.");
                }
                binding = binding with { MegaSpark279Resources = ReadNativeMegaSpark279Resources() };
            }
            if (binding.Effect == 304)
            {
                if (binding.Entry != NativeBattleBoomerangSword304Profile.Entry || binding.Initializer != NativeBattleBoomerangSword304Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag303.tim", NativeBattleBoomerangSword304Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Boomerang Sword requires its original entry and texture initializer contract.");
                }
                binding = binding with { BoomerangSword304Resources = ReadNativeBoomerangSword304Resources() };
            }
            if (binding.Effect == 302)
            {
                if (binding.Entry != NativeBattleSnipeLaser302Profile.Entry || binding.Initializer != NativeBattleSnipeLaser302Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag276-301.tim", NativeBattleSnipeLaser302Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Snipe Laser requires its original entry and texture initializer contract.");
                }
                binding = binding with { SnipeLaser302Resources = ReadNativeSnipeLaser302Resources() };
            }
            if (binding.Effect == 284)
            {
                if (binding.Entry != NativeBattleEnemyMicroMissiles284Profile.Entry || binding.Initializer != NativeBattleEnemyMicroMissiles284Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag283-298.tim", NativeBattleEnemyMicroMissiles284Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Enemy Micro Missiles requires its original entry and texture initializer contract.");
                }
                binding = binding with { EnemyMicroMissiles284Resources = ReadNativeEnemyMicroMissiles284Resources() };
            }
            if (binding.Effect == 286)
            {
                if (binding.Entry != NativeBattleMiniPulseCannon286Profile.Entry || binding.Initializer != NativeBattleMiniPulseCannon286Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag285.tim", NativeBattleMiniPulseCannon286Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Mini Pulse Cannon requires its original entry and texture initializer contract.");
                }
                binding = binding with { MiniPulseCannon286Resources = ReadNativeMiniPulseCannon286Resources() };
            }
            if (binding.Effect == 282)
            {
                if (binding.Entry != NativeBattleEvilEye282Profile.Entry || binding.Initializer != NativeBattleEvilEye282Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag281.tim", NativeBattleEvilEye282Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Evil-Eye requires its original entry and texture initializer contract.");
                }
                binding = binding with { EvilEye282Resources = ReadNativeEvilEye282Resources() };
            }
            if (binding.Effect == 281)
            {
                if (binding.Entry != NativeBattleShotgun281Profile.Entry || binding.Initializer != NativeBattleShotgun281Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag280.tim", NativeBattleShotgun281Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Shotgun requires its original entry and texture initializer contract.");
                }
                binding = binding with { Shotgun281Resources = ReadNativeShotgun281Resources() };
            }
            if (binding.Effect == 214)
            {
                if (binding.Entry != NativeBattleGravija214Profile.Entry || binding.Initializer != NativeBattleGravija214Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag213-310.tim", NativeBattleGravija214Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Gravija214 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Gravija214Resources = ReadNativeGravija214Resources() };
            }
            if (binding.Effect == 44)
            {
                if (binding.Entry != NativeBattleJunk44Profile.Entry || binding.Initializer != NativeBattleJunk44Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag043.tim", NativeBattleJunk44Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Junk44 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Junk44Resources = ReadNativeJunk44Resources() };
            }
            if (binding.Effect == 45)
            {
                if (binding.Entry != NativeBattleStare45Profile.Entry || binding.Initializer != NativeBattleStare45Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag044.tim", NativeBattleStare45Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Stare45 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Stare45Resources = ReadNativeStare45Resources() };
            }
            if (binding.Effect == 46)
            {
                if (binding.Entry != NativeBattleSigh46Profile.Entry || binding.Initializer != NativeBattleSigh46Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag045.tim", NativeBattleSigh46Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Sigh46 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Sigh46Resources = ReadNativeSigh46Resources() };
            }
            if (binding.Effect == 48)
            {
                if (binding.Entry != NativeBattleMagmaBreath48Profile.Entry || binding.Initializer != NativeBattleMagmaBreath48Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag047.tim", NativeBattleMagmaBreath48Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("MagmaBreath48 requires its original entry and texture initializer contract.");
                }
                binding = binding with { MagmaBreath48Resources = ReadNativeMagmaBreath48Resources() };
            }
            if (binding.Effect == 49)
            {
                if (binding.Entry != NativeBattleResonance49Profile.Entry || binding.Initializer != NativeBattleResonance49Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag048.tim", NativeBattleResonance49Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Resonance49 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Resonance49Resources = ReadNativeResonance49Resources() };
            }
            if (binding.Effect == 12)
            {
                if (binding.Entry != NativeBattleBladeShot12Profile.Entry || binding.Initializer != NativeBattleBladeShot12Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag011.tim", NativeBattleBladeShot12Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("BladeShot12 requires its original entry and texture initializer contract.");
                }
                binding = binding with { BladeShot12Resources = ReadNativeBladeShot12Resources() };
            }
            if (binding.Effect == 170)
            {
                if (binding.Entry != NativeBattleAcid170Profile.Entry || binding.Initializer != NativeBattleAcid170Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag169.tim", NativeBattleAcid170Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Acid170 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Acid170Resources = ReadNativeAcid170Resources() };
            }
            if (binding.Effect == 172)
            {
                if (binding.Entry != NativeBattleMorph172Profile.Entry || binding.Initializer != NativeBattleMorph172Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag171.tim", NativeBattleMorph172Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Morph172 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Morph172Resources = ReadNativeMorph172Resources() };
            }
            if (binding.Effect == 171)
            {
                if (binding.Entry != NativeBattlePoisonGas171Profile.Entry || binding.Initializer != NativeBattlePoisonGas171Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag170.tim", NativeBattlePoisonGas171Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Poison Gas171 requires its original entry and texture initializer contract.");
                }
                binding = binding with { PoisonGas171Resources = ReadNativePoisonGas171Resources() };
            }
            if (binding.Effect == 181)
            {
                if (binding.Entry != NativeBattleAdditional181Profile.Entry || binding.Initializer != NativeBattleAdditional181Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag180.tim", NativeBattleAdditional181Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Additional effect181 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Additional181Resources = ReadNativeAdditional181Resources() };
            }
            if (binding.Effect == 190)
            {
                if (binding.Entry != NativeBattleChainGun190Profile.Entry || binding.Initializer != NativeBattleChainGun190Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag149.tim", NativeBattleChainGun190Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Chain Gun requires its original entry and texture initializer contract.");
                }
                binding = binding with { ChainGun190Resources = ReadNativeChainGun190Resources() };
            }
            if (binding.Effect == 182)
            {
                if (binding.Entry != NativeBattleAdditional182Profile.Entry || binding.Initializer != NativeBattleAdditional182Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag181.tim", NativeBattleAdditional182Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Additional effect182 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Additional182Resources = ReadNativeAdditional182Resources() };
            }
            if (binding.Effect == 186)
            {
                if (binding.Entry != NativeBattleBlaster186Profile.Entry || binding.Initializer != NativeBattleBlaster186Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag185.tim", NativeBattleBlaster186Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Blaster requires its original entry and texture initializer contract.");
                }
                binding = binding with { Blaster186Resources = ReadNativeBlaster186Resources() };
            }
            if (binding.Effect == 151)
            {
                if (binding.Entry != NativeBattleCannonBlow151Profile.Entry || binding.Initializer != NativeBattleCannonBlow151Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag150.tim", NativeBattleCannonBlow151Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("CannonBlow Wave requires its original entry and texture initializer contract.");
                }
                binding = binding with { CannonBlow151Resources = ReadNativeCannonBlow151Resources() };
            }
            if (binding.Effect == 150)
            {
                if (binding.Entry != NativeBattleGatlingGun150Profile.Entry || binding.Initializer != NativeBattleGatlingGun150Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag149.tim", NativeBattleGatlingGun150Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("GatlingGun Wave requires its original entry and texture initializer contract.");
                }
                binding = binding with { GatlingGun150Resources = ReadNativeGatlingGun150Resources() };
            }
            if (binding.Effect == 129)
            {
                if (binding.Entry != NativeBattleBreath129Profile.Entry || binding.Initializer != NativeBattleBreath129Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag128.tim", NativeBattleBreath129Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Breath Wave requires its original entry and texture initializer contract.");
                }
                binding = binding with { Breath129Resources = ReadNativeBreath129Resources() };
            }
            if (binding.Effect == 139)
            {
                if (binding.Entry != NativeBattleSonic139Profile.Entry || binding.Initializer != NativeBattleSonic139Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag138.tim", NativeBattleSonic139Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Sonic Wave requires its original entry and texture initializer contract.");
                }
                binding = binding with { Sonic139Resources = ReadNativeSonic139Resources() };
            }
            if (binding.Effect == 183)
            {
                if (binding.Entry != NativeBattleEffect183Profile.Entry || binding.Initializer != NativeBattleEffect183Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag182.tim", NativeBattleEffect183Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Effect183 requires its original entry and texture initializer contract.");
                }
                binding = binding with { Effect183Resources = ReadNativeEffect183Resources() };
            }
            if (binding.Effect == 157)
            {
                if (binding.Entry != NativeBattleBreath157Profile.Entry || binding.Initializer != NativeBattleBreath157Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag156.tim", NativeBattleBreath157Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Breath requires its original entry and texture initializer contract.");
                }
                binding = binding with { Breath157Resources = ReadNativeBreath157Resources() };
            }
            if (binding.Effect == 156)
            {
                if (binding.Entry != NativeBattleWildCannonBlow156Profile.Entry || binding.Initializer != NativeBattleWildCannonBlow156Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag150.tim", NativeBattleWildCannonBlow156Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Wild Cannon Blow requires its original entry and texture initializer contract.");
                }
                binding = binding with { WildCannonBlow156Resources = ReadNativeWildCannonBlow156Resources() };
            }
            if (binding.Effect == 155)
            {
                if (binding.Entry != NativeBattleSandStorm155Profile.Entry || binding.Initializer != NativeBattleSandStorm155Profile.Initializer || binding.InitializerIsRet != false || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag154.tim", NativeBattleSandStorm155Profile.InitializerGlobal) || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Sand Storm requires its original entry and texture initializer contract.");
                }
                binding = binding with { SandStorm155Resources = ReadNativeSandStorm155Resources() };
            }
            if (binding.Effect == 176)
            {
                binding = binding with { SandStorm176Resources = ReadNativeSandStorm176Resources() };
            }
            if (binding.Effect == 154)
            {
                binding = binding with { UltraWaves154Resources = ReadNativeUltraWaves154Resources() };
            }
            if (binding.Effect == 153)
            {
                binding = binding with { StickyWeb153Resources = ReadNativeStickyWeb153Resources() };
            }
            if (binding.Effect == 13)
            {
                binding = binding with { DarkMist13Resources = ReadNativeDarkMist13Resources() };
            }
            if (binding.Effect == 113)
            {
                binding = binding with { BadBreath113Resources = ReadNativeBadBreath113Resources() };
            }
            if (binding.Effect == 148)
            {
                binding = binding with { MeltdownResources = ReadNativeMeltdownResources() };
            }
            if (binding.Effect == 111)
            {
                binding = binding with { AuraResources = ReadNativeAuraResources() };
            }
            if (binding.Effect == 168)
            {
                binding = binding with { SleepingGas168Resources = ReadNativeSleepingGas168Resources() };
            }
            if (binding.Effect == 169)
            {
                binding = binding with { GastricJuice169Resources = ReadNativeGastricJuice169Resources() };
            }
            if (binding.Effect == 106)
            {
                binding = binding with { ReflectResources = ReadNativeReflectResources() };
            }
            if (binding.Effect == 11)
            {
                binding = binding with { Storm11Resources = ReadNativeStorm11Resources() };
            }
            if (binding.Effect is 120 or 122)
            {
                binding = binding with { StatusMagicResources = ReadNativeStatusMagicResources(binding.Effect) };
            }
            if (binding.Effect == 259)
            {
                binding = binding with { Renzokuken259Resources = ReadNativeRenzokuken259Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 332)
            {
                binding = binding with { Renzokuken332Resources = ReadNativeRenzokuken332Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 333)
            {
                binding = binding with { Renzokuken333Resources = ReadNativeRenzokuken333Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 141)
            {
                binding = binding with { Renzokuken141Resources = ReadNativeRenzokuken141Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect is >= 334 and <= 337)
            {
                binding = binding with { RenzokukenSpecialResources = ReadNativeRenzokuken334337Resources(binding.Effect) };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect is >= 339 and <= 343)
            {
                binding = binding with { RenzokukenSpecialResources = ReadNativeRenzokukenLateSpecialResources(binding.Effect) };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 161)
            {
                NativeBattleModuleResource commonSprite = ReadNativeBattleModuleResources().Single(resource => resource.Id == 3);
                binding = binding with
                {
                    RenzokukenSpecialResources = ReadNativeRenzokukenSpecial161Resources(),
                    RenzokukenSpecialExtraSprites = [ReadNativeRenzokukenSpecial161TargetSprite(), new(commonSprite.Address, commonSprite.Bytes)]
                };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 159)
            {
                binding = binding with { Renzokuken159Resources = ReadNativeRenzokuken159Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 160)
            {
                binding = binding with { Renzokuken160Resources = ReadNativeRenzokuken160Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 162)
            {
                binding = binding with { FatedCircle162Resources = ReadNativeFatedCircle162Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 193)
            {
                binding = binding with { Shot193Resources = ReadNativeShot193Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 112)
            {
                if (binding.Entry != 0x6CBBE0 || binding.Initializer != 0x6CBBF0 || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag111.tim", 0x25218E4))
                {
                    throw new InvalidDataException("Native Duel112 differs from its original entry and texture publication.");
                }
                binding = binding with { Duel112Resources = ReadNativeDuel112Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 274)
            {
                if (binding.Entry != 0x6897E0 || binding.Initializer != 0x6897F0 || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag273.tim", 0x2508410))
                {
                    throw new InvalidDataException("Native Duel opening differs from its original entry, initializer and texture publication.");
                }
                binding = binding with { Duel274Resources = ReadNativeDuel274Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 212)
            {
                if (binding.Entry != 0x6A0D20 || binding.Initializer != 0x6A0D30 || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag211.tim", 0x25101F8))
                {
                    throw new InvalidDataException("Native Burning Rave differs from its original entry, initializer and texture publication.");
                }
                binding = binding with { Duel212Resources = ReadNativeDuel212Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 216)
            {
                if (binding.Entry != 0x6959E0 || binding.Initializer != 0x6959F0 || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag215.tim", 0x2508870))
                {
                    throw new InvalidDataException("Native Different Beat differs from its original entry, initializer and texture publication.");
                }
                binding = binding with { Duel216Resources = ReadNativeDuel216Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 215)
            {
                if (binding.Entry != 0x69AB60 || binding.Initializer != 0x69AB70 || binding.InitializerResource != new NativeBattleEffectInitializerResource("mag214.tim", 0x2508938))
                {
                    throw new InvalidDataException("Native Duel215 differs from its original entry, initializer and texture publication.");
                }
                binding = binding with { Duel215Resources = ReadNativeDuel215Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 200)
            {
                if (binding.Entry != 0x6391D0 || binding.Initializer != 0x575530 || binding.InitializerIsRet != true)
                {
                    throw new InvalidDataException("Native No Mercy differs from its original entry and empty initializer.");
                }
                binding = binding with { NoMercy200Resources = ReadNativeNoMercy200Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 165)
            {
                binding = binding with { LionHeart165Resources = ReadNativeLionHeart165Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 164)
            {
                binding = binding with { BlastingZone164Resources = ReadNativeBlastingZone164Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 163)
            {
                binding = binding with { RoughDivide163Resources = ReadNativeRoughDivide163Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 84)
            {
                binding = binding with { AngelWing84Resources = ReadNativeAngelWing84Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 86)
            {
                binding = binding with { Rinoa86Resources = ReadNativeRinoa86Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 87)
            {
                binding = binding with { Rinoa87Resources = ReadNativeRinoa87Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 88)
            {
                binding = binding with { Rinoa88Resources = ReadNativeRinoa88Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 198)
            {
                binding = binding with { Shot198Resources = ReadNativeShot198Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 89)
            {
                if (binding.Entry != 0x6F9CF0 || binding.Initializer != 0x5755E0 || binding.InitializerIsRet != true || binding.InitializerResource is not null || binding.InitializerResources is not null)
                {
                    throw new InvalidDataException("Native Wishing Star differs from its original entry and empty initializer.");
                }
                binding = binding with { Rinoa89Resources = ReadNativeRinoa89Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 197)
            {
                binding = binding with { Shot197Resources = ReadNativeShot197Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 195)
            {
                binding = binding with { Shot195Resources = ReadNativeShot195Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 194)
            {
                binding = binding with { Shot194Resources = ReadNativeShot194Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 192)
            {
                binding = binding with { Shot192Resources = ReadNativeShot192Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 196)
            {
                binding = binding with { Shot196Resources = ReadNativeShot196Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 188)
            {
                binding = binding with { Shot188Resources = ReadNativeShot188Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 40)
            {
                //84D410 returns a BYTE category; retain its actual indexed source row for every possible result.
                binding = binding with { ScanTextResources = ReadNativeScanTextResources(), ScanVisualResources = ReadNativeScanVisualResources(), ScanCameraProfiles = Enumerable.Range(0, ReadSelectedScanCameraRows().HasValue ? NativeBattleScanCameraProfile.ExtendedCount : 256).Select(category => ReadNativeScanCameraProfile((ushort)category)).ToImmutableArray() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 185)
            {
                binding = binding with { ShivaResources = ReadNativeShivaResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 142)
            {
                binding = binding with { FiraResources = ReadNativeFiraResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 143)
            {
                binding = binding with { FiragaResources = ReadNativeFiragaResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 102)
            {
                binding = binding with { ThundaraResources = ReadNativeThundaraResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == 0x6DA300)
            {
                binding = binding with { BlizzaraResources = ReadNativeBlizzaraResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == 0x6D6310)
            {
                binding = binding with { BlizzagaResources = ReadNativeBlizzagaResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 118)
            {
                binding = binding with { AeroResources = ReadNativeAeroResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 91)
            {
                binding = binding with { Rush91Resources = ReadNativeRush91Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 92)
            {
                binding = binding with { SearchResources = ReadNativeSearchResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 93)
            {
                binding = binding with { Recover93Resources = ReadNativeRecover93Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 94)
            {
                binding = binding with { Reverse94Resources = ReadNativeReverse94Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 96)
            {
                binding = binding with { Moogle96Resources = ReadNativeMoogle96Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 97)
            {
                if (binding.Entry != 0x729A60 || binding.Initializer != 0x729A40)
                {
                    throw new InvalidDataException("Native Choco differs from its original module identity.");
                }
                binding = binding with { Choco97Resources = ReadNativeChoco97Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 98)
            {
                if (binding.Entry != 0x721860 || binding.Initializer != 0x721840)
                {
                    throw new InvalidDataException("Native Choco98 differs from its original module identity.");
                }
                binding = binding with { Choco98Resources = ReadNativeChoco98Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 99)
            {
                if (binding.Entry != 0x717D30 || binding.Initializer != 0x717D10)
                {
                    throw new InvalidDataException("Native Choco99 differs from its original module identity.");
                }
                binding = binding with { Choco99Resources = ReadNativeChoco99Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 100)
            {
                if (binding.Entry != 0x70D390 || binding.Initializer != 0x70D370)
                {
                    throw new InvalidDataException("Native Choco100 differs from its original module identity.");
                }
                binding = binding with { Choco100Resources = ReadNativeChoco100Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 278)
            {
                if (binding.Entry != 0x680C50 || binding.Initializer != 0x680C60)
                {
                    throw new InvalidDataException("Native Carbuncle differs from its original module identity.");
                }
                binding = binding with { Carbuncle278Resources = ReadNativeCarbuncle278Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 325)
            {
                if (binding.Entry != 0x6541E0 || binding.Initializer != 0x6541F0)
                {
                    throw new InvalidDataException("Native Diablos differs from its original module identity.");
                }
                binding = binding with { Diablos325Resources = ReadNativeDiablos325Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 291)
            {
                if (binding.Entry != 0x6ED250)
                {
                    throw new InvalidDataException("Native Pandemona differs from its original module identity.");
                }
                binding = binding with { Pandemona291Resources = ReadNativePandemona291Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 191)
            {
                if (binding.Entry != 0x63E730 || binding.Initializer != 0x575560 || binding.InitializerIsRet != true)
                {
                    throw new InvalidDataException("Native Doomtrain differs from its original module identity.");
                }
                binding = binding with { Doomtrain191Resources = ReadNativeDoomtrain191Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 95)
            {
                if (binding.Entry != 0x739DA0 || binding.Initializer != 0x739D80)
                {
                    throw new InvalidDataException("Native Siren differs from its original module identity.");
                }
                binding = binding with { Siren95Resources = ReadNativeSiren95Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 90)
            {
                if (binding.Entry != 0x762360 || binding.Initializer != 0x762320)
                {
                    throw new InvalidDataException("Native Tonberry differs from its original module identity.");
                }
                binding = binding with { Tonberry90Resources = ReadNativeTonberry90Resources() };
                catalog = catalog.SetItem(index, binding);
                continue;
            }
            if (NativeBattleCinematicProfile.IsSupported(binding.CinematicProgramEffect))
            {
                NativeBattleCinematicResources cinematic = binding.CinematicResources ?? ReadNativeCinematicResources(binding.Effect);
                binding = binding with { ScriptedInitializationDirectories = ReadNativeCinematicInitializationDirectories(binding.CinematicProgramEffect), CinematicResources = cinematic };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 222)
            {
                if (binding.Entry != 0xA9B200 || binding.Initializer != 0xA9B1D0)
                {
                    throw new InvalidDataException("Native Water differs from its original module identity.");
                }
                binding = binding with { Water222Resources = ReadNativeWater222Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect is 327 or 328 or 329 or 330)
            {
                NativeBattleGilgameshProfile profile = NativeBattleGilgameshProfile.ForEffect(binding.Effect);
                if (binding.Entry != profile.Entry || binding.Initializer != profile.Initializer)
                {
                    throw new InvalidDataException("Native Excalipoor330 differs from its original module identity.");
                }
                binding = binding with { GilgameshResources = ReadNativeGilgameshEffectResources(binding.Effect) };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 199)
            {
                if (binding.Entry != 0x5A8750 || binding.Initializer != 0x5A8730 || binding.InitializerIsRet != false || binding.InitializerResource is not null || binding.InitializerResources is not null || binding.InitializerAsset is not null || binding.InitializerAssets is not null)
                {
                    throw new InvalidDataException("Native Cactuar199 differs from its actual heap-resource initializer contract.");
                }
                catalog = catalog.SetItem(index, binding with { Cactuar199Resources = ReadNativeCactuar199Resources() });
                continue;
            }
            if (binding.Effect == 175)
            {
                if (binding.Entry != 0x5D1AD0 || binding.Initializer != 0x5D1AB0)
                {
                    throw new InvalidDataException("Native Holy differs from its original entry and initializer identity.");
                }
                binding = binding with { Holy175Resources = ReadNativeHoly175Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect == 105)
            {
                if (binding.Entry != 0x6D3DB0 || binding.Initializer != 0x6D3DC0)
                {
                    throw new InvalidDataException("Native Thundaga105 differs from its original entry and initializer identity.");
                }
                binding = binding with { Thundaga105Resources = ReadNativeThundaga105Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == 0x61ABA0)
            {
                binding = binding with { BlizzardResources = ReadNativeBlizzardResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == 0x6C3550 && binding.Initializer == 0x6C3560)
            {
                catalog = catalog.SetItem(index, binding with { NativeQuezacotlResources = ReadNativeQuezacotlResources() });
                continue;
            }
            if (binding.Entry == 0x6652C0)
            {
                binding = binding with { Effect311Resources = ReadNativeEffect311Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == 0x6D1310)
            {
                binding = binding with { Effect107Resources = ReadNativeEffect107Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == 0x700C10)
            {
                binding = binding with { Effect3Resources = ReadNativeEffect3Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == 0x81FA10)
            {
                binding = binding with { CureResources = binding.CureResources ?? ReadNativePotion50Resources() };
            }
            if (binding.Entry == 0x8D6A00)
            {
                binding = binding with { CureResources = binding.CureResources ?? ReadNativeCureResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry is 0x8649C0 or 0x8D4450)
            {
                binding = binding with { LifeResources = ReadNativeLifeResources(binding.Effect) };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == 0x8D5080)
            {
                binding = binding with { DoubleResources = ReadNativeDoubleResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == 0x89DEF0)
            {
                binding = binding with { TripleResources = ReadNativeTripleResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == 0x89A6B0)
            {
                binding = binding with { Bio22Resources = ReadNativeBio22Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == 0x81C800)
            {
                binding = binding with { CuraResources = ReadNativePotion51Resources() };
            }
            if (binding.Entry == 0x889D60)
            {
                binding = binding with { CuraResources = binding.CuraResources ?? ReadNativeCuraResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry is 0x8AB140 or 0x7E58C0 or 0x7A51B0 or 0x79EE30)
            {
                binding = binding with { ActorDirectorResources = ReadNativeActorDirectorResources(binding.Effect) };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == NativeBattleDrinkMagic37Profile.Entry)
            {
                binding = binding with { DrinkMagic37Resources = ReadNativeDrinkMagic37Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == NativeBattleRaldo19Profile.Entry)
            {
                binding = binding with { Raldo19Resources = ReadNativeRaldo19Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == NativeBattleEffect20Profile.Entry)
            {
                binding = binding with { Effect20Resources = ReadNativeEffect20Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == NativeBattleDevour62Profile.Entry)
            {
                binding = binding with { Devour62Resources = ReadNativeDevour62Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == NativeBattleMeltingBubble43Profile.Entry)
            {
                binding = binding with { MeltingBubble43Resources = ReadNativeMeltingBubble43Resources() };
            }

            if (binding.Entry == NativeBattleWindBlast29Profile.Entry)
            {
                binding = binding with { WindBlast29Resources = ReadNativeWindBlast29Resources() };
            }

            if (binding.Entry == NativeBattleEffect60Profile.Entry)
            {
                binding = binding with { Effect60Resources = ReadNativeEffect60Resources() };
            }

            if (binding.Entry == NativeBattlePsychoBlast23Profile.Entry)
            {
                binding = binding with { PsychoBlast23Resources = ReadNativePsychoBlast23Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry is 0x7BE2D0 or 0x7CBDB0)
            {
                binding = binding with { MightyGuardResources = ReadNativeMightyGuardResources(binding.Effect) };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry is 0x666DD0 or 0x6664A0)
            {
                binding = binding with { HeroResources = ReadNativeHeroResources(binding.Effect) };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == NativeBattleDrawStock15Profile.Entry)
            {
                binding = binding with { DrawStock15Resources = ReadNativeDrawStock15Resources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry is 0x808820 or 0x7D1E80)
            {
                binding = binding with { AquaResources = ReadNativeAquaResources(binding.Effect) };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry == 0x817410)
            {
                binding = binding with { CuragaResources = ReadNativePotion52Resources() };
            }
            if (binding.Entry == 0x87DB10)
            {
                binding = binding with { CuragaResources = binding.CuragaResources ?? ReadNativeCuragaResources() };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry is 0x88CF70 or 0x883110 or 0x7FD150 or 0x7DEA20)
            {
                binding = binding with { RestorationResources = ReadNativeRestorationResources(binding.Effect) };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Entry is 0x8CE3D0 or 0x811F70 or 0x7F7CB0 or 0x7F2810)
            {
                binding = binding with { RecoveryResources = ReadNativeRecoveryResources(binding.Effect) };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Effect is >= 292 and <= 296)
            {
                binding = binding with { StatusCureItemResources = ReadNativeStatusCureItemResources(binding.Effect) };
                catalog = catalog.SetItem(index, binding);
            }
            if (binding.Initializer == 0 || binding.InitializerIsRet == true)
            {
                continue;
            }
            (string Texture, byte? Element)? selectedTexture = NativeEffectPresentationPolicies.InitializerTexture(this.resources, binding.Effect);
            string? selectedCamera = NativeEffectPresentationPolicies.Camera(this.resources, binding.Effect);
            NativeBattleEffectHeapAllocation? camera = selectedCamera switch
            {
                "fire" => new("fire-camera", NativeBattleEffectStaticResourcesReader.Read(ReadNativeMemory(), 0xDED5FC, 0x630)),
                "white-wind" => new("white-wind-camera", NativeBattleEffectStaticResourcesReader.Read(ReadNativeMemory(), 0x113555C, 0x70)),
                "zombie" => new("zombie-camera", NativeBattleEffectStaticResourcesReader.Read(ReadNativeMemory(), 0x12BD8D8, 0x95C)),
                _ => null
            };
            ImmutableArray<NativeBattleEffectTextureRoute> textureRoutes = NativeEffectPresentationPolicies.TextureRoutes(this.resources, binding.Effect)
                .Select(selector => new NativeBattleEffectTextureRoute(selector, new(selector.Texture, NativeBattleTelemetry.Immutable(1154, ReadNativeEffectResource(magic, selector.Texture))))).ToImmutableArray();
            if (selectedTexture is not null || camera is not null || !textureRoutes.IsEmpty)
            {
                NativeBattleEffectInitializerAsset? alternate = selectedTexture is { } texture ? new(texture.Texture, NativeBattleTelemetry.Immutable(1154, ReadNativeEffectResource(magic, texture.Texture))) : null;
                binding = binding with { PresentationVariant = new(alternate, selectedTexture?.Element, camera, selectedCamera == "zombie" ? (byte)64 : null) { TextureRoutes = textureRoutes } };
                catalog = catalog.SetItem(index, binding);
            }
            ImmutableArray<NativeBattleEffectInitializerResource> resources = NativeBattleEffectInitializerPolicy.Resources(binding);
            if (resources.IsEmpty)
            {
                throw new NotSupportedException($"Native effect{binding.Effect} initializer{binding.Initializer:X} has no proved straight-line571B80 resource loader.");
            }
            ImmutableArray<NativeBattleEffectInitializerAsset> supplied = NativeBattleEffectInitializerPolicy.Assets(binding);
            if (!supplied.IsEmpty)
            {
                continue;
            }
            ImmutableArray<NativeBattleEffectInitializerAsset> assets = resources.Select(resource => new NativeBattleEffectInitializerAsset(resource.Name, NativeBattleTelemetry.Immutable(1154, ReadNativeEffectResource(magic, resource.Name)))).ToImmutableArray();
            catalog = catalog.SetItem(index, binding.InitializerResources is null ? binding with { InitializerAsset = assets[0] } : binding with { InitializerAssets = assets });
        }
        return catalog;
    }

    private byte[] ReadNativeEffectResource(IFlArchive? magic, string name)
    {
        return magic is null ? Read("magic", name) : Read(magic, name);
    }
}
