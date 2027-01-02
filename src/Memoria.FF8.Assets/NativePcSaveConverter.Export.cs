using System.Buffers.Binary;
using System.Text.Json;
using Albeoris.Games.FF8.TextEncoding;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static partial class NativePcSaveConverter
{
    public static byte[] Export(GameState state, NativeCharacterVitals targetSource, bool allowGuardianForceLoss = false, short? originalPlaceId = null, bool allowBattleLoadoutLoss = false)
    {
        RequireBattleLoadoutExportConsent(state, allowBattleLoadoutLoss);
        NativeGuardianForceLegacyExportPlan plan = NativeGuardianForceLegacyCompatibility.Analyze(state, targetSource);
        if (plan.RequiresConfirmation && !allowGuardianForceLoss)
        {
            throw new NotSupportedException("Original FF8 export requires confirmation of GF configuration/progression losses: " + string.Join("; ", plan.Losses.Select(loss => loss.Description)));
        }
        return ExportCore(CompleteOpaqueExportState(plan.ProjectedState with { BattleLoadouts = null }, targetSource), originalPlaceId);
    }

    public static byte[] Export(GameState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        RequireBattleLoadoutExportConsent(state, false);
        if (state.CharacterVitals?.CaptureAdditionalGuardianForces().Length > 0)
        {
            throw new NotSupportedException("Exporting a modified Guardian Force roster requires a reviewed original-game projection and confirmation of discarded progress.");
        }
        if (state.CharacterVitals is { } vitals && (vitals.GuardianForceProfile is not null || vitals.GuardianForceRecoveryProfile is not null || !vitals.GuardianForceRecoveryProgression.IsDefaultOrEmpty || vitals.GuardianForceOpaqueBaseline || !vitals.MenuDefinitions.Templates.IsDefault || vitals.GuardianForces.Any(gf => gf.Progression is not null)))
        {
            if (vitals.MenuDefinitions.SourceTemplates.IsDefault)
            {
                throw new NotSupportedException("Original FF8 export requires declared target source GF definitions for this managed ability state.");
            }
            NativeCharacterVitals target = vitals with { MenuDefinitions = vitals.MenuDefinitions with { Templates = vitals.MenuDefinitions.SourceTemplates } };
            return Export(state, target);
        }
        return ExportCore(state with { CharacterVitals = state.CharacterVitals?.ForOriginalSaveExport() });
    }

    private static void RequireBattleLoadoutExportConsent(GameState state, bool allowLoss)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.BattleLoadouts?.Validate();
        if (!allowLoss && (state.BattleLoadouts?.Characters.Count > 0 || state.BattleLoadouts?.WeaponInstances is not null))
        {
            throw new NotSupportedException("Original FF8 export requires confirmation that weapon and Limit Break assignments will be omitted. The Memoria save retains these assignments.");
        }
    }

    private static GameState CompleteOpaqueExportState(GameState state, NativeCharacterVitals targetSource)
    {
        if (state.CharacterVitals is not { } current)
        {
            return state;
        }
        NativeCharacterVitals projected = current.DeepCopy();
        for (int row = 0; row < projected.Records.Length; row++)
        {
            projected.Records[row] = projected.Records[row] with { NativeByte90 = projected.Records[row].NativeByte90 ?? state.OriginalSave?.Block[Main + 1088 + row * 152 + 90] ?? targetSource.Records[row].NativeByte90 };
        }
        for (int id = 0; id < projected.GuardianForces.Length; id++)
        {
            int start = Main + id * 68;
            NativeGuardianForceOpaqueBytes? legacy = state.OriginalSave is { } original ? new(original.Block[start + 16], original.Block[start + 57], original.Block[start + 58], original.Block[start + 59]) : null;
            projected.GuardianForces[id] = projected.GuardianForces[id] with { NativeOpaqueBytes = projected.GuardianForces[id].NativeOpaqueBytes ?? legacy ?? targetSource.GuardianForces[id].NativeOpaqueBytes };
        }
        return state with { CharacterVitals = projected };
    }

    private static byte[] ExportCore(GameState state, short? originalPlaceId = null)
    {
        if (state.CharacterVitals is { } characters && !characters.MenuDefinitions.RemovedAbilities.IsDefault)
        {
            throw new NotSupportedException("The selected GF ability profile requires Memoria save format.");
        }
        if (state.ChocoboWorldJourney is not null)
        {
            throw new NotSupportedException("Exporting a Chocobo World journey requires a Classic or Remastered destination review.");
        }
        if (state.Ff8Completion is not null || state.CompletedGame is not null || state.NewGamePlus is not null || state.NewGamePlusRewards is not null || state.CharacterVitals is { MaximumCharacterLevel: not GameplayLevelRules.DefaultMaximumLevel })
        {
            throw new NotSupportedException("Completed games and New Game+ rules require Memoria format. Choose a Memoria destination to preserve them.");
        }
        ArgumentNullException.ThrowIfNull(state);
        if (state.CharacterVitals?.GuardianForces.Any(gf => gf.AlertDisabled || gf.MoveFindDisabled || gf.EncHalfDisabled || gf.EncNoneDisabled || gf.RareItemDisabled) == true)
        {
            throw new NotSupportedException("Original FF8 export requires a reviewed GF conversion to discard disabled passive ability preferences.");
        }
        if (state.Scene == SceneKind.Title || state.CharacterVitals is null || state.Economy is null)
        {
            throw new NotSupportedException("Original PC export requires an active game with initialized characters and inventory.");
        }
        state = ProjectNativeGameplay(state);
        if (state.CharacterVitals!.Records.Any(record => record.HitPoints.Minimum != record.HitPoints.Maximum))
        {
            throw new NotSupportedException("Original FF8 export requires exact current character HP values.");
        }
        if (state.ExamTimer is { } exactTimer && exactTimer.Alternatives.Select(alternative => alternative.Remaining).Distinct().Skip(1).Any())
        {
            throw new NotSupportedException("Original FF8 export requires one exact saved countdown value.");
        }
        byte[] block = state.NativeSaveInteroperability is null && state.OriginalSave is { } legacy ? legacy.Block.ToArray() : CreateDefaultBlock();
        state.NativeSaveInteroperability?.ApplyTo(block);
        if (NativeFfNxSaveImport.HasExtensionMarker(block))
        {
            throw new NotSupportedException("Exporting a save with retained FFNx extension data requires a reviewed original-format conversion. Use a Memoria save to preserve it.");
        }
        ExportRetainedSceneFacts(block, state.GameplaySceneFacts);
        void W(int offset, ushort value) => WriteWord(block, Main + offset, value);
        void D(int offset, uint value) => WriteDWord(block, Main + offset, value);
        void EW(int address, ushort value) => WriteWord(block, Event + address, value);
        void ED(int address, uint value) => WriteDWord(block, Event + address, value);
        void Copy(int offset, IEnumerable<byte> bytes) => bytes.ToArray().CopyTo(block, Main + offset);
        void EventCopy(int address, IEnumerable<byte> bytes) => bytes.ToArray().CopyTo(block, Event + address);
        foreach ((int address, NativeMemoryValue cell) in state.EventMemory.Cells)
        {
            if (address < 1408 && address + cell.Width > 1280)
            {
                throw new NotSupportedException("Original FF8 export cannot project generic event memory aliases into the native world state bank.");
            }
            if (address >= 1536 || address + cell.Width > 1536 || address is >= 1024 and < 1408)
            {
                continue;
            }
            if (!cell.Value.IsExact)
            {
                throw new NotSupportedException("Original FF8 export requires exact persistent event memory values.");
            }
            for (int index = 0; index < cell.Width; index++)
            {
                block[Event + address + index] = unchecked((byte)((uint)cell.Value.Values[0] >> (8 * index)));
            }
        }
        if (state.EventState is { } eventState && eventState.TryGetProperty("Scene", out JsonElement flagScene) && flagScene.TryGetProperty("NativeBattleFlagWrites", out JsonElement writes) && writes.ValueKind == JsonValueKind.Array && writes.GetArrayLength() != 0 && writes[writes.GetArrayLength() - 1].TryGetProperty("PersistentFlags", out JsonElement flagsValue) && flagsValue.TryGetUInt16(out ushort persistentFlags))
        {
            EW(182, persistentFlags);
        }
        if (state.CharacterVitals is { } vitals)
        {
            vitals.Validate();
            for (int row = 0; row < 8; row++)
            {
                NativeCharacterVital character = vitals.Records[row];
                BattleNativeCharacterGrowth growth = character.Growth;
                int start = 1088 + row * 152;
                W(start, character.HitPoints.Minimum);
                W(start + 2, growth.HitPointBonus);
                D(start + 4, character.Experience);
                block[Main + start + 8] = character.CharacterId;
                block[Main + start + 9] = character.Weapon;
                Copy(start + 10, growth.StatBonuses.ToArray());
                for (int slot = 0; slot < 32; slot++)
                {
                    block[Main + start + 16 + 2 * slot] = character.MagicInventory[slot].SpellId;
                    block[Main + start + 17 + 2 * slot] = character.MagicInventory[slot].Count;
                }
                D(start + 80, character.Junction.Commands);
                D(start + 84, character.Junction.Abilities);
                W(start + 88, checked((ushort)character.Junction.GuardianForces));
                block[Main + start + 90] = character.NativeByte90 ?? block[Main + start + 90];
                Copy(start + 92, character.Junction.MagicJunctions);
                for (int gf = 0; gf < 16; gf++)
                {
                    W(start + 112 + gf * 2, character.GuardianForceCompatibility?[gf] ?? 0);
                }
                W(start + 144, character.KillCount);
                W(start + 146, character.DeathCount ?? 0);
                W(start + 148, character.MemberFlags);
                W(start + 150, character.Status);
            }
            for (int id = 0; id < 16; id++)
            {
                NativeGuardianForceVital gf = vitals.GuardianForces[id];
                int start = Main + id * 68;
                WriteDWord(block, start + 12, gf.Experience);
                if (gf.NativeOpaqueBytes is { } opaque)
                {
                    block[start + 16] = opaque.Byte16;
                    block[start + 57] = opaque.Byte57;
                    block[start + 58] = opaque.Byte58;
                    block[start + 59] = opaque.Byte59;
                }
                block[start + 17] = gf.Flags;
                WriteWord(block, start + 18, gf.HitPoints);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(block.AsSpan(start + 20), gf.LearnedBank.Low);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(block.AsSpan(start + 28), gf.LearnedBank.High);
                if (gf.AbilityProgress.Length != 21)
                {
                    throw new NotSupportedException("Original FF8 GF AP storage requires a reviewed projection into exactly twenty-one bytes.");
                }
                gf.AbilityProgress.AsSpan().CopyTo(block.AsSpan(start + 36, 21));
                WriteWord(block, start + 60, gf.KillCount ?? 0);
                WriteWord(block, start + 62, gf.DeathCount ?? 0);
                block[start + 64] = gf.Learning;
                block[start + 65] = (byte)gf.ForgottenAbilities;
                block[start + 66] = (byte)(gf.ForgottenAbilities >> 8);
                block[start + 67] = (byte)(gf.ForgottenAbilities >> 16);
            }
            Copy(2724, vitals.CombatParty);
            Copy(2744, vitals.DreamWeapons);
            EventCopy(188, vitals.JunctionPartyBackup);
            block[Main + 3282] = (byte)((block[Main + 3282] & 0xFE) | (vitals.DreamEnabled ? 1 : 0));
        }
        if (state.CharacterAppearance is { } appearance)
        {
            for (int row = 0; row < 8; row++)
            {
                block[Main + 1088 + row * 152 + 91] = appearance.Records[row].Dress;
            }
        }
        if (state.Economy is { } economy)
        {
            economy.Validate();
            for (int slot = 0; slot < NativeEconomy.ItemSlotCount; slot++)
            {
                block[Main + 2804 + 2 * slot] = economy.Items[slot].ItemId;
                block[Main + 2805 + 2 * slot] = economy.Items[slot].Count;
            }
            Copy(2772, economy.ItemOrder ?? Enumerable.Range(0, 32).Select(rank => (byte)rank));
            D(2748, economy.Gil);
            D(2752, economy.PastGil);
            ED(72, economy.EventBankGil72);
            ED(76, economy.EventBankPastGil76);
        }
        if (state.CardInventory is { } cards)
        {
            Copy(4752, cards.Cards);
            Copy(4862, cards.ObtainedRareCards);
            block[Main + 4867] = cards.CollectionFlags ?? 0;
            W(4868, unchecked((ushort)(cards.TripleTriadStatistics?.Wins ?? 0)));
            W(4870, unchecked((ushort)(cards.TripleTriadStatistics?.Losses ?? 0)));
            W(4872, unchecked((ushort)(cards.TripleTriadStatistics?.Draws ?? 0)));
        }
        if (state.SeeD is { } seed)
        {
            ED(8, seed.SalaryMovementCounter);
            EW(16, seed.RankPoints);
            EW(18, seed.KillBaseline18);
            EW(184, seed.SalaryDisplayCountdown184);
            EW(186, seed.PreviousRank186);
            block[Main + 3299] = seed.TestLevel;
        }
        if (state.WorldControls is { } controls)
        {
            block[Event + 103] = controls.EventFlags103;
            ED(104, controls.EventFlags104);
            block[Event + 207] = controls.MusicKeep207;
            block[Event + 209] = controls.Menu209;
        }
        if (state.WorldEntryMemory is { } entry)
        {
            EventCopy(256, entry.Bytes);
        }
        if (state.EventRandom?.DrawPoints is { } draw)
        {
            EventCopy(116, draw.Depletion);
            EW(180, draw.RegenerationCounter180);
        }
        if (state.FieldFade is { } fade)
        {
            for (int index = 0; index < 12; index++)
            {
                EW(216 + 2 * index, unchecked((ushort)fade.Saved.At(index)));
            }
        }
        if (state.ExamTimer is { } timer)
        {
            D(3204, unchecked((uint)timer.Alternatives.Min(row => row.Remaining)));
            if (timer.Event182Mask4 is bool flag182)
            {
                block[Event + 182] = (byte)((block[Event + 182] & ~4) | (flag182 ? 4 : 0));
            }
            if (timer.Event183Mask1 is bool flag183)
            {
                block[Event + 183] = (byte)((block[Event + 183] & ~1) | (flag183 ? 1 : 0));
            }
        }
        if (state.WorldConfiguration is { } configuration)
        {
            block[Event + 86] = configuration.EntityByte;
        }
        block[Event + 204] = state.DiscProcess?.SavedDisc204 ?? 1;
        D(3200, state.Playtime?.Seconds ?? 0);
        if (state.BattleStatistics is { } statistics)
        {
            D(3212, statistics.Victories);
            W(3216, statistics.Defeats);
            W(3218, statistics.Escapes);
        }
        if (state.RandomEncounters is { } encounters)
        {
            block[Main + 3339] = encounters.Native.FieldIndex;
            block[Main + 3340] = encounters.Native.FieldOffset;
        }
        if (state.InputConfiguration is { } input)
        {
            D(2708, input.Options);
            Copy(2712, input.ButtonMap);
            block[Main + 2704] = input.NativeBattleSpeedByte ?? 0;
            block[Main + 2705] = input.BattleMessageSpeed ?? 0;
            block[Main + 2706] = input.FieldMessageSpeedByte ?? 0;
            block[Main + 2707] = input.SoundVolume ?? block[Main + 2707];
        }
        if (state.ShopHistory is { } shops)
        {
            Copy(2304, shops.Bytes);
        }
        D(2728, state.WeaponRecipes?.Bits ?? 0);
        block[Main + 2760] = state.ShotAvailability?.Flags770 ?? 0;
        if (state.LimitProgress is { } limits)
        {
            W(2756, limits.BlueMagicFlags);
            W(2758, limits.DuelFlags);
            block[Main + 2761] = limits.SpecialMagicFlags ?? 0;
            block[Main + 2762] = limits.AngeloFlags;
            block[Main + 2763] = limits.PetPalsFlags ?? 0;
            block[Main + 2747] = limits.TrainingSelection;
            Copy(2764, limits.TrainingCounters);
            W(3280, limits.Options978 ?? 0);
        }
        if (state.PocketStation is { } pocket)
        {
            Copy(4880, pocket.Raw);
            if (pocket.ChocoboName is { } name)
            {
                name.AsSpan().CopyTo(block.AsSpan(444));
            }
        }
        if (state.KnownMagic is { } known)
        {
            for (int index = 0; index < 2; index++)
            {
                D(3252 + index * 4, known.Words[index]);
            }
        }
        if (state.ScannedModels is { } scans)
        {
            var words = scans.ToVanillaWords();
            for (int index = 0; index < words.Length; index++)
            {
                D(ScanHistoryOffset + index * sizeof(uint), words[index]);
            }
        }
        if (state.SavedBattleFlags is { } flags)
        {
            block[Main + 3282] = (byte)((flags.Value & 0xFE) | (state.CharacterVitals?.DreamEnabled == true ? 1 : 0));
        }
        if (state.BattleVariables is { } battle)
        {
            for (int index = 0; index < 8; index++)
            {
                D(3220 + index * 4, battle.Values[index]);
            }
        }
        D(4876, state.GlobalRandom?.State ?? state.CardInventory?.TripleTriadRandomState ?? 1);
        ExportSavedWorld(block, state);
        ExportLocation(block, state);
        UpdatePreview(block, state);
        if (originalPlaceId is { } placeId)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(388), unchecked((ushort)placeId));
        }
        return NativePcSaveCodec.Encode(new NativePcSaveData(block));
    }

    private static byte[] CreateDefaultBlock()
    {
        byte[] block = new byte[NativePcSaveData.BlockSize];
        NativeSaveInteroperability.CreateDefaultMemoryCardHeader().CopyTo(block, 0);
        WriteWord(block, 386, 0x08FF);
        FF8Encoding encoding = FF8Encoding.CreateEuropean(FF8TextLanguage.EN);
        void Name(int offset, int subject)
        {
            byte[] bytes = encoding.GetBytes(GameNames.DefaultName(subject));
            bytes.AsSpan(0, Math.Min(11, bytes.Length)).CopyTo(block.AsSpan(offset, 12));
        }
        Name(408, 0);
        Name(420, 1);
        Name(432, 2);
        Name(444, GameNames.BokoSubject);
        Name(Main + 2732, GameNames.GrieverSubject);
        for (int gf = 0; gf < 16; gf++)
        {
            Name(Main + gf * 68, 16 + gf);
        }
        for (int row = 0; row < 8; row++)
        {
            block[Main + 1088 + row * 152 + 8] = (byte)row;
        }
        block[Main + 2725] = 255;
        block[Main + 2726] = 255;
        block[Main + 2727] = 255;
        for (int index = 0; index < 32; index++)
        {
            block[Main + 2772 + index] = (byte)index;
        }
        WriteDWord(block, Main + 2708, 0x00020001);
        for (int index = 0; index < 12; index++)
        {
            block[Main + 2712 + index] = (byte)(index + 1);
        }
        block[Event + 204] = 1;
        WriteDWord(block, Event + 108, uint.MaxValue);
        WriteDWord(block, Event + 112, uint.MaxValue);
        block.AsSpan(Event + 194, 3).Fill(255);
        block[Event + 199] = 255;
        block[Event + 200] = 255;
        block[Event + 202] = 255;
        WriteDWord(block, Event, 0x382D4646);
        return block;
    }

    private static bool HasUnallocatedOriginalField(GameState state)
    {
        if (state.Scene != SceneKind.Field || state.EventState is not null || state.NativeFieldLocation is not null || state.FieldLoadContext is not { Origin: NativeFieldLoadOrigin.OriginalSave } context || context.FieldId != state.FieldId)
        {
            return false;
        }
        if (state.OriginalSave is not { } original || BinaryPrimitives.ReadUInt16LittleEndian(original.Block.AsSpan(Main + 3314)) != state.FieldId)
        {
            return false;
        }
        FieldTransition savedArrival = new(state.FieldId, BinaryPrimitives.ReadInt16LittleEndian(original.Block.AsSpan(Main + 3318)), BinaryPrimitives.ReadInt16LittleEndian(original.Block.AsSpan(Main + 3324)), BinaryPrimitives.ReadUInt16LittleEndian(original.Block.AsSpan(Main + 3330)), original.Block[Main + 3336]);
        return state.FieldArrival == savedArrival;
    }

    private static void ExportRetainedSceneFacts(byte[] block, GameplaySaveSceneFacts? facts)
    {
        if (facts is null)
        {
            return;
        }
        facts.Validate();
        FF8Encoding encoding = FF8Encoding.CreateEuropean(FF8TextLanguage.EN);
        foreach ((int subject, string name) in facts.Names)
        {
            int offset = subject switch { 0 => 408, 1 => 420, 2 => 432, GameNames.BokoSubject => 444, GameNames.GrieverSubject => Main + 2732, >= 16 and <= 31 => Main + (subject - 16) * 68, _ => -1 };
            if (offset < 0)
            {
                continue;
            }
            block.AsSpan(offset, 12).Clear();
            byte[] encoded = encoding.GetBytes(name);
            encoded.AsSpan(0, Math.Min(encoded.Length, 11)).CopyTo(block.AsSpan(offset));
        }
        block.AsSpan(Main + 3283, 16).Clear();
        foreach (int tutorial in facts.UnlockedTutorials)
        {
            block[Main + 3283 + tutorial / 8] |= (byte)(1 << (tutorial & 7));
        }
        WriteWord(block, 388, unchecked((ushort)facts.PlaceId));
        if (facts.PersistentBattleMode is { } battleMode)
        {
            WriteWord(block, Event + 182, battleMode);
        }
        if (facts.Music is { } music)
        {
            foreach ((GameplaySaveMusicChannel? channel, int address, int musicAddress) in new[] { (music.PrimaryChannel, 108, 199), (music.SecondaryChannel, 112, 200) })
            {
                if (channel is not null)
                {
                    WriteDWord(block, Event + address, unchecked((uint)channel.ChannelId));
                    if (channel.MusicId is { } musicId)
                    {
                        block[Event + musicAddress] = musicId;
                    }
                }
            }
            if (music.BattleMusic is { } battle)
            {
                block[Event + 203] = battle;
            }
            if (music.MusicVolume is { } volume)
            {
                block[Event + 197] = volume;
            }
            if (music.SoundVolume is { } sound)
            {
                block[Event + 198] = sound;
            }
            if (music.WorldSelection is { } selection)
            {
                block[Event + 268] = selection;
            }
        }
        if (facts.RequestedMusic213 is { } requested)
        {
            block[Event + 213] = requested;
        }
        if (facts.CompletedMusic214 is { } completed)
        {
            block[Event + 214] = completed;
        }
        if (facts.DrawPointIndex242 is { } index)
        {
            block[Event + 242] = index;
        }
    }

    private static void ExportLocation(byte[] block, GameState state)
    {
        JsonElement? scene = state.EventState is { } snapshot && snapshot.TryGetProperty("Scene", out JsonElement savedScene) ? savedScene : null;
        if (scene is { } tutorialScene && tutorialScene.TryGetProperty("UnlockedTutorials", out JsonElement tutorials))
        {
            if (tutorials.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("Original save tutorial availability requires its current 128-bit owner.");
            }
            block.AsSpan(Main + 3283, 16).Clear();
            foreach (JsonElement tutorial in tutorials.EnumerateArray())
            {
                if (tutorial.ValueKind != JsonValueKind.Number || !tutorial.TryGetInt32(out int id) || id is < 0 or >= 128)
                {
                    throw new InvalidDataException("Original save tutorial availability exceeds its 128-bit owner.");
                }
                block[Main + 3283 + id / 8] |= (byte)(1 << (id & 7));
            }
        }
        bool originalAllocation = HasUnallocatedOriginalField(state);
        byte[] party = scene is { } current && current.TryGetProperty("Party", out JsonElement values) && values.GetArrayLength() >= 3 ? values.EnumerateArray().Take(3).Select(value => unchecked((byte)value.GetInt32())).ToArray() : state.GameplaySceneFacts?.FieldParty ?? (originalAllocation ? state.OriginalSave!.FieldParty : state.CharacterVitals?.CombatParty.Select(row => row == 255 ? (byte)255 : state.CharacterVitals.Records[row].CharacterId).ToArray() ?? state.OriginalSave?.FieldParty ?? [0, 255, 255]);
        party.CopyTo(block, Main + 3304);
        block[Main + 3307] = 255;
        int fieldId = state.Scene == SceneKind.Field ? state.FieldId : state.NativeFieldLocation?.FieldId ?? state.FieldArrival?.FieldId ?? state.FieldId;
        if (fieldId < 72 || fieldId > ushort.MaxValue)
        {
            throw new NotSupportedException("Original FF8 export requires a valid saved field location.");
        }
        WriteWord(block, Main + 3312, state.Scene == SceneKind.WorldMap ? (ushort)2 : (ushort)1);
        WriteWord(block, Main + 3314, (ushort)fieldId);
        WriteWord(block, Main + 3316, unchecked((ushort)(state.PreviousFieldId ?? fieldId)));
        WriteWord(block, Event + 84, unchecked((ushort)(state.PreviousFieldId ?? fieldId)));
        bool leaderPose = false;
        for (int slot = 0; slot < 3; slot++)
        {
            NativeFieldLocationPose? pose = null;
            if (scene is { } owned && owned.TryGetProperty("NativeFieldInitialization", out JsonElement initialization) && initialization.ValueKind == JsonValueKind.Object && initialization.TryGetProperty("Stage", out JsonElement stage) && (stage.ValueKind == JsonValueKind.String ? stage.GetString() == "Completed" : stage.GetInt32() == (int)NativeFieldInitializationStage.Completed) && state.EventState is { } actorsSnapshot && actorsSnapshot.TryGetProperty("Actors", out JsonElement actors))
            {
                int character = party[slot];
                JsonElement actor = actors.EnumerateArray().FirstOrDefault(actor => actor.TryGetProperty("CharacterId", out JsonElement identity) && identity.GetInt32() == character && character != 255 && actor.TryGetProperty("Active", out JsonElement active) && active.ValueKind == JsonValueKind.True && actor.TryGetProperty("WalkmeshTriangle", out JsonElement triangle) && triangle.TryGetInt32(out int index) && index is >= 0 and < ushort.MaxValue);
                if (actor.ValueKind == JsonValueKind.Object && actor.TryGetProperty("X", out JsonElement x) && actor.TryGetProperty("Y", out JsonElement y) && actor.TryGetProperty("WalkmeshTriangle", out JsonElement triangle) && actor.TryGetProperty("Direction", out JsonElement direction))
                {
                    pose = new NativeFieldLocationPose(unchecked((short)(int)Math.Floor(x.GetDouble())), unchecked((short)(int)Math.Floor(y.GetDouble())), unchecked((ushort)triangle.GetInt32()), unchecked((byte)(int)direction.GetDouble()));
                }
            }
            pose ??= state.NativeFieldLocation?.FieldId == fieldId ? state.NativeFieldLocation.Slots[slot].Pose : null;
            pose ??= state.GameplayFieldLocation?.FieldId == fieldId ? state.GameplayFieldLocation.PartyPositions[slot] : null;
            if (pose is null && originalAllocation)
            {
                byte[] savedBlock = state.OriginalSave!.Block;
                pose = new NativeFieldLocationPose(BinaryPrimitives.ReadInt16LittleEndian(savedBlock.AsSpan(Main + 3318 + 2 * slot)), BinaryPrimitives.ReadInt16LittleEndian(savedBlock.AsSpan(Main + 3324 + 2 * slot)), BinaryPrimitives.ReadUInt16LittleEndian(savedBlock.AsSpan(Main + 3330 + 2 * slot)), savedBlock[Main + 3336 + slot]);
            }
            if (pose is null && slot == 0 && state.FieldArrival is { } arrival && arrival.FieldId == fieldId)
            {
                pose = new NativeFieldLocationPose(unchecked((short)(int)Math.Floor(arrival.X)), unchecked((short)(int)Math.Floor(arrival.Y)), unchecked((ushort)arrival.Triangle), unchecked((byte)arrival.Direction));
            }
            if (pose is null)
            {
                if (state.Scene != SceneKind.WorldMap && slot == 0)
                {
                    throw new NotSupportedException("Original FF8 export requires a current field leader pose.");
                }
                // Native field loading restores only the leader pose. Unrecorded follower lanes
                // are dormant storage, including occupied party slots with no field actor.
                block.AsSpan(Main + 3318 + 2 * slot, 2).Clear();
                block.AsSpan(Main + 3324 + 2 * slot, 2).Clear();
                block.AsSpan(Main + 3330 + 2 * slot, 2).Clear();
                block[Main + 3336 + slot] = 0;
                continue;
            }
            leaderPose |= slot == 0;
            WriteWord(block, Main + 3318 + 2 * slot, unchecked((ushort)pose.X));
            WriteWord(block, Main + 3324 + 2 * slot, unchecked((ushort)pose.Y));
            WriteWord(block, Main + 3330 + 2 * slot, pose.Triangle);
            block[Main + 3336 + slot] = pose.Direction;
        }
        if (!leaderPose && state.Scene != SceneKind.WorldMap)
        {
            throw new NotSupportedException("Original FF8 export requires a current field leader pose.");
        }
        if (scene is { } source)
        {
            foreach ((string property, int address) in new[] { ("FieldLoadReasonByte87", 87), ("DrawPointEnabled", 240), ("DrawPointDisplayParameter", 241) })
            {
                if (source.TryGetProperty(property, out JsonElement value) && value.ValueKind != JsonValueKind.Null && value.TryGetByte(out byte number))
                {
                    block[Event + address] = number;
                }
            }
            foreach ((string property, int address, int musicAddress) in new[] { ("MusicChannel108", 108, 199), ("MusicChannel112", 112, 200) })
            {
                if (source.TryGetProperty(property, out JsonElement channel) && channel.ValueKind == JsonValueKind.Object)
                {
                    if (channel.TryGetProperty("ChannelId", out JsonElement channelId) && channelId.TryGetInt32(out int identity))
                    {
                        WriteDWord(block, Event + address, unchecked((uint)identity));
                    }
                    if (channel.TryGetProperty("MusicId", out JsonElement channelMusic) && channelMusic.ValueKind != JsonValueKind.Null && channelMusic.TryGetByte(out byte channelMusicByte))
                    {
                        block[Event + musicAddress] = channelMusicByte;
                    }
                }
            }
            if (source.TryGetProperty("PartyBindingMemory", out JsonElement bindings) && bindings.ValueKind == JsonValueKind.Object)
            {
                foreach ((string property, int slot) in new[] { ("First", 0), ("Second", 1), ("Third", 2) })
                {
                    if (bindings.TryGetProperty(property, out JsonElement value) && value.TryGetByte(out byte binding))
                    {
                        block[Event + 194 + slot] = binding;
                    }
                }
            }
            if (source.TryGetProperty("Names", out JsonElement names) && names.ValueKind == JsonValueKind.Object)
            {
                FF8Encoding encoding = FF8Encoding.CreateEuropean(FF8TextLanguage.EN);
                foreach (JsonProperty name in names.EnumerateObject())
                {
                    if (!int.TryParse(name.Name, out int subject) || name.Value.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }
                    int offset = subject switch { 0 => 408, 1 => 420, 2 => 432, GameNames.BokoSubject => 444, GameNames.GrieverSubject => Main + 2732, >= 16 and <= 31 => Main + (subject - 16) * 68, _ => -1 };
                    if (offset < 0)
                    {
                        continue;
                    }
                    byte[] encoded = encoding.GetBytes(name.Value.GetString()!);
                    block.AsSpan(offset, 12).Clear();
                    encoded.AsSpan(0, Math.Min(encoded.Length, 11)).CopyTo(block.AsSpan(offset));
                }
            }
            foreach ((string property, int offset) in new[] { ("NativeBattleMusic203", 203), ("SoundMusicVolume197", 197), ("SoundMusicVolume198", 198), ("DrawPointIndex", 242) })
            {
                if (source.TryGetProperty(property, out JsonElement value) && value.ValueKind != JsonValueKind.Null && value.TryGetByte(out byte number))
                {
                    block[Event + offset] = number;
                }
            }
            if (source.TryGetProperty("MusicProcess", out JsonElement process) && process.ValueKind == JsonValueKind.Object)
            {
                foreach ((string property, int address) in new[] { ("Requested213", 213), ("Complete214", 214), ("Bank201", 201), ("Bank202", 202) })
                {
                    if (process.TryGetProperty(property, out JsonElement value) && value.ValueKind != JsonValueKind.Null && value.TryGetByte(out byte number))
                    {
                        block[Event + address] = number;
                    }
                }
            }
            if (source.TryGetProperty("WorldMusicSelection", out JsonElement selection) && selection.ValueKind == JsonValueKind.Object && selection.TryGetProperty("Music", out JsonElement music) && music.ValueKind != JsonValueKind.Null && music.TryGetByte(out byte musicId))
            {
                block[Event + 268] = musicId;
            }
            if (source.TryGetProperty("PlaceId", out JsonElement place) && place.TryGetUInt16(out ushort placeId))
            {
                WriteWord(block, 388, placeId);
            }
        }
    }

    private static void ExportSavedWorld(byte[] block, GameState state)
    {
        if (state.SavedWorld?.OriginalAngleWords is { } originalAngles)
        {
            originalAngles.Validate();
            for (int slot = 0; slot < 8; slot++)
            {
                WriteWord(block, World + 12 * slot + 10, originalAngles.BodyWords[slot]);
            }
            WriteWord(block, World + 96, originalAngles.CameraWord);
        }
        void Pose(int offset, NativeSavedWorldPose pose)
        {
            ushort yaw = pose.Yaw;
            if (state.Scene != SceneKind.WorldMap && state.SavedWorld?.UnsupportedEntry is { } unsupported)
            {
                NativeSavedWorldPose original = unsupported.Poses[offset / 12];
                if (pose == (original with { Yaw = NativeSavedWorldAngleWords.Normalize(original.Yaw) }))
                {
                    yaw = original.Yaw;
                }
            }
            WriteDWord(block, World + offset, unchecked((uint)pose.X));
            WriteDWord(block, World + offset + 4, unchecked((uint)pose.RawZ));
            WriteWord(block, World + offset + 8, unchecked((ushort)pose.Height));
            WriteWord(block, World + offset + 10, yaw);
        }
        void Auxiliary(ushort camera, byte entity, byte animation, byte map)
        {
            WriteWord(block, World + 96, camera);
            block[World + 105] = entity;
            block[World + 108] = animation;
            block[World + 110] = map == 3 ? (byte)0 : map;
        }
        if (state.SavedWorld is { } saved)
        {
            if (saved.UnsupportedEntry is { } unsupported)
            {
                for (int slot = 0; slot < 8; slot++)
                {
                    Pose(slot * 12, unsupported.Poses[slot]);
                }
                WriteWord(block, World + 96, unsupported.CameraWord96);
                block[World + 104] = unsupported.EntryMode104;
                block[World + 105] = unsupported.EntityType105;
                block[World + 106] = unsupported.Channel106;
                block[World + 107] = unsupported.Channel107;
                block[World + 108] = unsupported.AnimationVariant108;
                block[World + 110] = unsupported.MapDisplayMode110;
            }
            if (saved.EntryMode104 is byte mode)
            {
                block[World + 104] = mode;
            }
            if (saved.TerrainFlags109 is { } terrain)
            {
                terrain.Validate();
                if ((terrain.KnownMask & 1) == 0 && state.NativeSaveInteroperability?.Terrain109Baseline is null && state.OriginalSave is null)
                {
                    throw new NotSupportedException("Original FF8 export requires a known terrain entrance flag or a retained terrain byte.");
                }
                // Only bit 0 has gameplay meaning. Preserve imported reserved bits when available;
                // otherwise reconstruct them from the native New Game template.
                byte baseline = state.NativeSaveInteroperability?.Terrain109Baseline ?? state.OriginalSave?.Block[World + 109] ?? block[World + 109];
                block[World + 109] = (byte)((baseline & ~terrain.KnownMask) | (terrain.Value & terrain.KnownMask));
            }
            Pose(48, saved.Slot4.Pose);
            Pose(60, saved.Slot5.Pose);
            block[World + 98] = saved.Slot4.ShapeId;
            block[World + 99] = saved.Slot5.ShapeId;
            if (saved.RagnarokPose2 is { } ragnarok)
            {
                Pose(24, ragnarok);
            }
            if (saved.GardenPose3 is { } garden)
            {
                Pose(36, garden);
            }
            if (saved.FootReturn is { } foot)
            {
                Pose(0, foot.Pose0);
                WriteWord(block, World + 96, foot.CameraYaw96);
                block[World + 105] = foot.EntityType105;
                block[World + 108] = foot.AnimationVariant108 ?? 0;
                block[World + 110] = foot.MapDisplayMode110 ?? 0;
            }
            if (saved.GardenReturn is { } gardenReturn)
            {
                Pose(36, gardenReturn.Pose3);
                WriteWord(block, World + 96, gardenReturn.CameraYaw96);
                block[World + 105] = gardenReturn.EntityType105;
                block[World + 108] = gardenReturn.AnimationVariant108;
                block[World + 110] = gardenReturn.MapDisplayMode110;
            }
            if (saved.RagnarokReturn is { } ragnarokReturn)
            {
                Pose(24, ragnarokReturn.Pose2);
                WriteWord(block, World + 96, ragnarokReturn.CameraYaw96);
                block[World + 105] = 50;
                block[World + 108] = ragnarokReturn.AnimationVariant108;
                block[World + 110] = ragnarokReturn.MapDisplayMode110;
            }
            if (saved.CarReturn is { } carReturn)
            {
                Pose(48, carReturn.Pose);
                Auxiliary(carReturn.CameraYaw96, carReturn.EntityType105, carReturn.AnimationVariant108, carReturn.MapDisplayMode110);
            }
            if (saved.ScriptedReturn is { } scriptedReturn)
            {
                Pose(0, scriptedReturn.Pose0);
                Auxiliary(scriptedReturn.CameraYaw96, scriptedReturn.EntityType105, scriptedReturn.AnimationVariant108, scriptedReturn.MapDisplayMode110);
            }
            if (saved.DormantScriptedReturn is { } dormant)
            {
                Pose(0, dormant.Pose);
                Auxiliary(dormant.CameraYaw, dormant.EntityType, dormant.AnimationVariant ?? 0, saved.ReadMapDisplayModeForFreshFootLoader());
            }
            WriteDWord(block, World + 112, saved.FuelDistance112 ?? 0);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(block.AsSpan(World + 116), saved.WorldEventFlags116?.Value ?? 0);
            block[World + 124] = saved.WorldEventVariable124 ?? 0;
            block[World + 125] = saved.WorldEventVariable125 ?? 0;
        }
        if (state.Scene == SceneKind.WorldMap && state.World is { } world)
        {
            if (world.NativeTrainRuntime is not null)
            {
                throw new NotSupportedException("Original FF8 export requires a stable field or supported world transport save boundary.");
            }
            if (world.NativeScriptedRuntime is { } scripted)
            {
                NativeSavedWorldScriptedReturn endpoint = scripted.Return ?? throw new NotSupportedException("Original FF8 export requires the scripted world's completed native save boundary.");
                Pose(0, endpoint.Pose0);
                Auxiliary(endpoint.CameraYaw96, endpoint.EntityType105, endpoint.AnimationVariant108, endpoint.MapDisplayMode110);
            }
            else
            {
                byte entity = world.NativeGardenRuntime is not null ? (byte)48 : world.NativeRagnarokRuntime is not null ? (byte)50 : world.NativeCarRuntime?.EntityType ?? world.NativeFootRuntime?.EntityType ?? 0;
                int offset = entity == 48 ? 36 : entity == 50 ? 24 : world.NativeCarRuntime is not null ? 48 : 0;
                Pose(offset, new NativeSavedWorldPose(world.X, world.Z, checked((short)world.NativeHeight), checked((ushort)world.BodyYaw)));
                if (world.NativeCarRuntime is not null)
                {
                    block[World + 98] = NativeCarWorldRuntimeState.ShapeForEntity(entity);
                }
                Auxiliary(checked((ushort)world.CameraYaw), entity, world.NativeFootRuntime?.AnimationVariant ?? world.NativeGardenRuntime?.AnimationVariant ?? world.NativeRagnarokRuntime?.AnimationVariant ?? world.NativeCarRuntime?.AnimationVariant ?? 0, world.NativeFootRuntime?.MapDisplayMode ?? world.NativeGardenRuntime?.MapDisplayMode ?? world.NativeRagnarokRuntime?.MapDisplayMode ?? world.NativeCarRuntime?.MapDisplayMode ?? 0);
            }
        }
        if (state.SavedWorld?.UnsupportedEntry is null || state.Scene == SceneKind.WorldMap)
        {
            block[World + 106] = 255;
            block[World + 107] = 255;
        }
        if (state.SavedWorld?.OriginalAngleWords is { } angles && state.SavedWorld.UnsupportedEntry is null)
        {
            for (int slot = 0; slot < 8; slot++)
            {
                int offset = World + 12 * slot + 10;
                WriteWord(block, offset, angles.ResolveBodyWord(slot, ReadWord(block, offset)));
            }
            WriteWord(block, World + 96, angles.ResolveCameraWord(ReadWord(block, World + 96)));
        }
    }

    private static void UpdatePreview(byte[] block, GameState state)
    {
        NativeCharacterVitals? vitals = state.CharacterVitals;
        byte leader = vitals?.CombatParty.FirstOrDefault(row => row != 255, (byte)0) ?? 0;
        if (vitals is not null)
        {
            NativeCharacterVital character = vitals.Records[leader];
            WriteWord(block, 390, character.HitPoints.Minimum);
            WriteWord(block, 392, vitals.Definitions.CharacterMaximum(character));
            block[404] = NativeStatDefinitions.Level(character.Experience, vitals.Definitions.Characters[character.CharacterId]);
            for (int slot = 0; slot < 3; slot++)
            {
                byte row = vitals.CombatParty[slot];
                block[405 + slot] = row == 255 ? (byte)255 : vitals.Records[row].CharacterId;
            }
        }
        WriteDWord(block, 396, vitals?.DreamEnabled == true ? state.Economy?.PastGil ?? 0 : state.Economy?.Gil ?? 0);
        WriteDWord(block, 400, state.Playtime?.Seconds ?? 0);
        block[456] = unchecked((byte)(state.DiscProcess?.CurrentDiscIndex ?? 0));
    }
}
