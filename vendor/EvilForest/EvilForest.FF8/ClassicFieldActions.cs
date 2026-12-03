namespace EvilForest.FF8;

public sealed partial class FieldWriter
{
    [FieldAction(Opcode.DEBUG)]
    public void RequestFieldDebug()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.HALT)]
    public void HaltScript(int nativeParameter)
    {
        EmitParameterizedAction(nativeParameter, []);
    }

    [FieldAction(Opcode.SET)]
    public void SetPositionOnWalkmesh(int triangle, Value x, Value y)
    {
        EmitParameterizedAction(triangle, [x, y]);
    }

    [FieldAction(Opcode.IDLOCK)]
    public void LockWalkmeshTriangle(int triangle)
    {
        EmitParameterizedAction(triangle, []);
    }

    [FieldAction(Opcode.IDUNLOCK)]
    public void UnlockWalkmeshTriangle(int triangle)
    {
        EmitParameterizedAction(triangle, []);
    }

    [FieldAction(Opcode.EFFECTPLAY2)]
    public void PlayFieldSound(int fieldSoundIndex, Value pan, Value volume, Value channel)
    {
        EmitParameterizedAction(fieldSoundIndex, [pan, volume, channel]);
    }

    [FieldAction(Opcode.FOOTSTEP)]
    public void SetFootstepSounds(int secondSoundId, Value firstSoundId)
    {
        EmitParameterizedAction(secondSoundId, [firstSoundId]);
    }

    [FieldAction(Opcode.JUMP)]
    public void JumpToWalkmesh(int triangle, Value x, Value y, Value duration)
    {
        EmitParameterizedAction(triangle, [x, y, duration]);
    }

    [FieldAction(Opcode.JUMP3)]
    public void JumpToPoint(int triangle, Value x, Value y, Value z, Value duration)
    {
        EmitParameterizedAction(triangle, [x, y, z, duration]);
    }

    [FieldAction(Opcode.LADDERUP)]
    public void ClimbLadderUp(int triangle, Value x, Value y, Value z, Value animationId)
    {
        EmitParameterizedAction(triangle, [x, y, z, animationId]);
    }

    [FieldAction(Opcode.LADDERDOWN)]
    public void ClimbLadderDown(int triangle, Value x, Value y, Value z, Value animationId)
    {
        EmitParameterizedAction(triangle, [x, y, z, animationId]);
    }

    [FieldAction(Opcode.LADDERUP2)]
    public void ClimbLadderUpBetween(int triangle, Value approachX, Value approachY, Value approachZ, Value endX, Value endY, Value endZ, Value exitX, Value exitY, Value exitZ)
    {
        EmitParameterizedAction(triangle, [approachX, approachY, approachZ, endX, endY, endZ, exitX, exitY, exitZ]);
    }

    [FieldAction(Opcode.LADDERDOWN2)]
    public void ClimbLadderDownBetween(int triangle, Value approachX, Value approachY, Value approachZ, Value endX, Value endY, Value endZ, Value exitX, Value exitY, Value exitZ)
    {
        EmitParameterizedAction(triangle, [approachX, approachY, approachZ, endX, endY, endZ, exitX, exitY, exitZ]);
    }

    [FieldAction(Opcode.MAPJUMP)]
    public void TransferToField(int triangle, Value fieldId, Value x, Value y, Value direction)
    {
        EmitParameterizedAction(triangle, [fieldId, x, y, direction]);
    }

    [FieldAction(Opcode.MAPJUMP3)]
    public void TransferToFieldWithHeight(int triangle, Value fieldId, Value x, Value y, Value z, Value direction)
    {
        EmitParameterizedAction(triangle, [fieldId, x, y, z, direction]);
    }

    [FieldAction(Opcode.LADDERANIME)]
    public void SetLadderAnimations(int startAnimation, Value endAnimation, Value loopAnimation)
    {
        EmitParameterizedAction(startAnimation, [endAnimation, loopAnimation]);
    }

    [FieldAction(Opcode.DISCJUMP)]
    public void TransferAcrossDiscs(int triangle, Value fieldId, Value x, Value y, Value z, Value entryMode)
    {
        EmitParameterizedAction(triangle, [fieldId, x, y, z, entryMode]);
    }

    [FieldAction(Opcode.SETLINE)]
    public void SetContactLine(Value startX, Value startY, Value startZ, Value endX, Value endY, Value endZ)
    {
        EmitAction([startX, startY, startZ, endX, endY, endZ]);
    }

    [FieldAction(Opcode.MOVEA)]
    public void MoveToActor(Value actorId, Value stopDistance)
    {
        EmitAction([actorId, stopDistance]);
    }

    [FieldAction(Opcode.PMOVEA)]
    public void MoveToPartyActor(Value partySlot, Value stopDistance)
    {
        EmitAction([partySlot, stopDistance]);
    }

    [FieldAction(Opcode.CMOVE)]
    public void CMOVE(Value x, Value y, Value z, Value stopDistance)
    {
        EmitAction([x, y, z, stopDistance]);
    }

    [FieldAction(Opcode.FMOVE)]
    public void FMOVE(Value x, Value y, Value z, Value stopDistance)
    {
        EmitAction([x, y, z, stopDistance]);
    }

    [FieldAction(Opcode.PJUMPA)]
    public void JumpToPartyActor(Value partySlot, Value duration)
    {
        EmitAction([partySlot, duration]);
    }

    [FieldAction(Opcode.ANIMESTOP)]
    public void StopAnimation()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MESVAR)]
    public void MESVAR(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.WINSIZE)]
    public void SetDialogueWindow(Value window, Value x, Value y, Value width, Value height)
    {
        EmitAction([window, x, y, width, height]);
    }

    [FieldAction(Opcode.DIRP)]
    public void DIRP(Value operand1, Value operand2, Value operand3)
    {
        EmitAction([operand1, operand2, operand3]);
    }

    [FieldAction(Opcode.DIRA)]
    public void SetDirectionToActor(Value actorId)
    {
        EmitAction([actorId]);
    }

    [FieldAction(Opcode.PDIRA)]
    public void SetDirectionToPartyActor(Value partySlot)
    {
        EmitAction([partySlot]);
    }

    [FieldAction(Opcode.SPUREADY)]
    public void SPUREADY(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.ISTOUCH)]
    public void ISTOUCH(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.MAPJUMPON)]
    public void EnableFieldTransfer()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MAPJUMPOFF)]
    public void DisableFieldTransfer()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SETMESSPEED)]
    public void SetMessageSpeed(Value window, Value speed)
    {
        EmitAction([window, speed]);
    }

    [FieldAction(Opcode.GETINFO)]
    public void GETINFO()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.BATTLE)]
    public void StartBattle(Value battleId, Value flags)
    {
        EmitAction([battleId, flags]);
    }

    [FieldAction(Opcode.BATTLERESULT)]
    public void ReadBattleResult()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.BATTLEON)]
    public void EnableEncounters()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.BATTLEOFF)]
    public void DisableEncounters()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.KEYSCAN)]
    public void CheckHeldButtons(Value mask)
    {
        EmitAction([mask]);
    }

    [FieldAction(Opcode.KEYON)]
    public void CheckPressedButtons(Value mask)
    {
        EmitAction([mask]);
    }

    [FieldAction(Opcode.PGETINFO)]
    public void ReadPartyActorInfo(Value partySlot)
    {
        EmitAction([partySlot]);
    }

    [FieldAction(Opcode.DSCROLL)]
    public void SetBackgroundScroll(Value x, Value y)
    {
        EmitAction([x, y]);
    }

    [FieldAction(Opcode.LSCROLL)]
    public void ScrollBackgroundLinearly(Value x, Value y, Value duration)
    {
        EmitAction([x, y, duration]);
    }

    [FieldAction(Opcode.CSCROLL)]
    public void ScrollBackgroundWithEasing(Value x, Value y, Value duration)
    {
        EmitAction([x, y, duration]);
    }

    [FieldAction(Opcode.DSCROLLA)]
    public void SetBackgroundScrollToActor(Value actorId)
    {
        EmitAction([actorId]);
    }

    [FieldAction(Opcode.LSCROLLA)]
    public void ScrollBackgroundToActorLinearly(Value actorId, Value duration)
    {
        EmitAction([actorId, duration]);
    }

    [FieldAction(Opcode.CSCROLLA)]
    public void ScrollBackgroundToActorWithEasing(Value actorId, Value duration)
    {
        EmitAction([actorId, duration]);
    }

    [FieldAction(Opcode.SCROLLSYNC)]
    public void WaitForBackgroundScroll()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.RMOVEA)]
    public void StartMoveToActor(Value actorId, Value stopDistance)
    {
        EmitAction([actorId, stopDistance]);
    }

    [FieldAction(Opcode.RPMOVEA)]
    public void StartMoveToPartyActor(Value partySlot, Value stopDistance)
    {
        EmitAction([partySlot, stopDistance]);
    }

    [FieldAction(Opcode.RCMOVE)]
    public void RCMOVE(Value x, Value y, Value z, Value stopDistance)
    {
        EmitAction([x, y, z, stopDistance]);
    }

    [FieldAction(Opcode.RFMOVE)]
    public void RFMOVE(Value x, Value y, Value z, Value stopDistance)
    {
        EmitAction([x, y, z, stopDistance]);
    }

    [FieldAction(Opcode.CLEAR)]
    public void ResetFieldData()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.DSCROLLP)]
    public void SetBackgroundScrollToPartyActor(Value partySlot)
    {
        EmitAction([partySlot]);
    }

    [FieldAction(Opcode.LSCROLLP)]
    public void ScrollBackgroundToPartyActorLinearly(Value partySlot, Value duration)
    {
        EmitAction([partySlot, duration]);
    }

    [FieldAction(Opcode.CSCROLLP)]
    public void ScrollBackgroundToPartyActorWithEasing(Value partySlot, Value duration)
    {
        EmitAction([partySlot, duration]);
    }

    [FieldAction(Opcode.LTURNR)]
    public void LTURNR(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.LTURNL)]
    public void LTURNL(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.CTURNR)]
    public void TurnRight(Value angle, Value frameDuration)
    {
        EmitAction([angle, frameDuration]);
    }

    [FieldAction(Opcode.CTURNL)]
    public void TurnLeft(Value angle, Value frameDuration)
    {
        EmitAction([angle, frameDuration]);
    }

    [FieldAction(Opcode.CHANGEPARTY)]
    public void CHANGEPARTY(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.REFRESHPARTY)]
    public void RefreshParty()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SETPARTY)]
    public void SetParty(Value character1, Value character2, Value character3)
    {
        EmitAction([character1, character2, character3]);
    }

    [FieldAction(Opcode.ADDMEMBER)]
    public void AddPlayableCharacter(Value characterId)
    {
        EmitAction([characterId]);
    }

    [FieldAction(Opcode.SUBMEMBER)]
    public void RemovePlayableCharacter(Value characterId)
    {
        EmitAction([characterId]);
    }

    [FieldAction(Opcode.ISMEMBER)]
    public void CheckPartyMembership(Value characterId)
    {
        EmitAction([characterId]);
    }

    [FieldAction(Opcode.LTURN)]
    public void LTURN(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.CTURN)]
    public void TurnToObject(Value targetObject, Value frameDuration)
    {
        EmitAction([targetObject, frameDuration]);
    }

    [FieldAction(Opcode.PLTURN)]
    public void PLTURN(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.PCTURN)]
    public void TurnToPlayer(Value operand1, Value frameDuration)
    {
        EmitAction([operand1, frameDuration]);
    }

    [FieldAction(Opcode.JOIN)]
    public void RejoinParty()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MESFORCUS)]
    public void MESFORCUS(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.BGANIME)]
    public void AnimateBackground(Value firstFrame, Value lastFrame)
    {
        EmitAction([firstFrame, lastFrame]);
    }

    [FieldAction(Opcode.RBGANIME)]
    public void StartBackgroundAnimation(Value firstFrame, Value lastFrame)
    {
        EmitAction([firstFrame, lastFrame]);
    }

    [FieldAction(Opcode.RBGANIMELOOP)]
    public void RepeatBackgroundAnimation(Value firstFrame, Value lastFrame)
    {
        EmitAction([firstFrame, lastFrame]);
    }

    [FieldAction(Opcode.SETTIMER)]
    public void SetTimer(Value remaining)
    {
        EmitAction([remaining]);
    }

    [FieldAction(Opcode.DISPTIMER)]
    public void ShowTimer(Value x, Value y)
    {
        EmitAction([x, y]);
    }

    [FieldAction(Opcode.SHADETIMER)]
    public void SetTimerIntensity(Value intensity)
    {
        EmitAction([intensity]);
    }

    [FieldAction(Opcode.SETGETA)]
    public void SETGETA(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.SETROOTTRANS)]
    public void SetRootTranslationZ(Value z)
    {
        EmitAction([z]);
    }

    [FieldAction(Opcode.SETVIBRATE)]
    public void StartVibration(Value priority, Value patternId)
    {
        EmitAction([priority, patternId]);
    }

    [FieldAction(Opcode.STOPVIBRATE)]
    public void STOPVIBRATE()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.GETTIMER)]
    public void ReadTimer()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FADEIN)]
    public void FadeIn()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FADEOUT)]
    public void FadeOut()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FADESYNC)]
    public void WaitForFade()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SHAKE)]
    public void StartCameraShake(Value xAmplitude, Value xDuration, Value yAmplitude, Value yDuration)
    {
        EmitAction([xAmplitude, xDuration, yAmplitude, yDuration]);
    }

    [FieldAction(Opcode.SHAKEOFF)]
    public void StopCameraShake()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FADEBLACK)]
    public void FADEBLACK()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.GAMEOVER)]
    public void RequestGameOver()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.ENDING)]
    public void ENDING()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SHADELEVEL)]
    public void SetShadowLevel(Value level)
    {
        EmitAction([level]);
    }

    [FieldAction(Opcode.SHADEFORM)]
    public void SHADEFORM(Value operand1, Value operand2, Value operand3, Value operand4, Value operand5, Value operand6, Value operand7, Value operand8)
    {
        EmitAction([operand1, operand2, operand3, operand4, operand5, operand6, operand7, operand8]);
    }

    [FieldAction(Opcode.FMOVEA)]
    public void ForceMoveToActor(Value actorId, Value stopDistance)
    {
        EmitAction([actorId, stopDistance]);
    }

    [FieldAction(Opcode.FMOVEP)]
    public void ForceMoveToPartyActor(Value partySlot, Value stopDistance)
    {
        EmitAction([partySlot, stopDistance]);
    }

    [FieldAction(Opcode.SHADESET)]
    public void SHADESET(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.MUSICCHANGE)]
    public void PlayFieldMusic()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FADENONE)]
    public void FADENONE()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.POLYCOLOR)]
    public void POLYCOLOR(Value operand1, Value operand2, Value operand3)
    {
        EmitAction([operand1, operand2, operand3]);
    }

    [FieldAction(Opcode.POLYCOLORALL)]
    public void POLYCOLORALL(Value operand1, Value operand2, Value operand3)
    {
        EmitAction([operand1, operand2, operand3]);
    }

    [FieldAction(Opcode.KILLTIMER)]
    public void HideTimer()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.CROSSMUSIC)]
    public void CROSSMUSIC(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.DUALMUSIC)]
    public void DUALMUSIC(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.EFFECTPLAY)]
    public void PlayGlobalSound(Value effectId, Value channelMask, Value pan, Value volume)
    {
        EmitAction([effectId, channelMask, pan, volume]);
    }

    [FieldAction(Opcode.EFFECTLOAD)]
    public void LoadFieldSoundBank(Value bankId)
    {
        EmitAction([bankId]);
    }

    [FieldAction(Opcode.LOADSYNC)]
    public void WaitForFieldSoundBank()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MUSICSTOP)]
    public void StopMusic(Value slot)
    {
        EmitAction([slot]);
    }

    [FieldAction(Opcode.MUSICVOL)]
    public void ChangeMusicVolume(Value slot, Value volume)
    {
        EmitAction([slot, volume]);
    }

    [FieldAction(Opcode.MUSICVOLTRANS)]
    public void TransitionMusicVolume(Value slot, Value duration, Value volume)
    {
        EmitAction([slot, duration, volume]);
    }

    [FieldAction(Opcode.MUSICVOLFADE)]
    public void FadeMusicVolume(Value slot, Value duration, Value initialVolume, Value targetVolume)
    {
        EmitAction([slot, duration, initialVolume, targetVolume]);
    }

    [FieldAction(Opcode.ALLSEVOL)]
    public void SetAllSoundVolume(Value volume)
    {
        EmitAction([volume]);
    }

    [FieldAction(Opcode.ALLSEVOLTRANS)]
    public void TransitionAllSoundVolume(Value duration, Value volume)
    {
        EmitAction([duration, volume]);
    }

    [FieldAction(Opcode.ALLSEPOS)]
    public void SetAllSoundPan(Value pan)
    {
        EmitAction([pan]);
    }

    [FieldAction(Opcode.ALLSEPOSTRANS)]
    public void TransitionAllSoundPan(Value duration, Value pan)
    {
        EmitAction([duration, pan]);
    }

    [FieldAction(Opcode.SEVOL)]
    public void SetSoundVolume(Value channelMask, Value volume)
    {
        EmitAction([channelMask, volume]);
    }

    [FieldAction(Opcode.SEVOLTRANS)]
    public void TransitionSoundVolume(Value channelMask, Value duration, Value volume)
    {
        EmitAction([channelMask, duration, volume]);
    }

    [FieldAction(Opcode.SEPOS)]
    public void SetSoundPan(Value channelMask, Value pan)
    {
        EmitAction([channelMask, pan]);
    }

    [FieldAction(Opcode.SEPOSTRANS)]
    public void TransitionSoundPan(Value channelMask, Value duration, Value pan)
    {
        EmitAction([channelMask, duration, pan]);
    }

    [FieldAction(Opcode.BATTLEMODE)]
    public void BATTLEMODE(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.SESTOP)]
    public void StopSound(Value channelMask)
    {
        EmitAction([channelMask]);
    }

    [FieldAction(Opcode.BGANIMEFLAG)]
    public void SetBackgroundAnimationFlags(Value flags)
    {
        EmitAction([flags]);
    }

    [FieldAction(Opcode.INITSOUND)]
    public void InitializeFieldSound()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.BGSHADE)]
    public void ShadeBackground(Value duration, Value startRed, Value startGreen, Value startBlue, Value endRed, Value endGreen, Value endBlue)
    {
        EmitAction([duration, startRed, startGreen, startBlue, endRed, endGreen, endBlue]);
    }

    [FieldAction(Opcode.BGSHADESTOP)]
    public void BGSHADESTOP()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.RBGSHADELOOP)]
    public void RBGSHADELOOP(Value operand1, Value operand2, Value operand3, Value operand4, Value operand5, Value operand6, Value operand7, Value operand8, Value operand9, Value operand10)
    {
        EmitAction([operand1, operand2, operand3, operand4, operand5, operand6, operand7, operand8, operand9, operand10]);
    }

    [FieldAction(Opcode.DSCROLL2)]
    public void SetLayerScroll(Value layer, Value x, Value y)
    {
        EmitAction([layer, x, y]);
    }

    [FieldAction(Opcode.LSCROLL2)]
    public void ScrollLayerLinearly(Value layer, Value x, Value y, Value duration)
    {
        EmitAction([layer, x, y, duration]);
    }

    [FieldAction(Opcode.CSCROLL2)]
    public void ScrollLayerWithEasing(Value layer, Value x, Value y, Value duration)
    {
        EmitAction([layer, x, y, duration]);
    }

    [FieldAction(Opcode.DSCROLLA2)]
    public void SetLayerScrollToActor(Value layer, Value actorId)
    {
        EmitAction([layer, actorId]);
    }

    [FieldAction(Opcode.LSCROLLA2)]
    public void ScrollLayerToActorLinearly(Value layer, Value actorId, Value duration)
    {
        EmitAction([layer, actorId, duration]);
    }

    [FieldAction(Opcode.CSCROLLA2)]
    public void ScrollLayerToActorWithEasing(Value layer, Value actorId, Value duration)
    {
        EmitAction([layer, actorId, duration]);
    }

    [FieldAction(Opcode.DSCROLLP2)]
    public void SetLayerScrollToPartyActor(Value layer, Value partySlot)
    {
        EmitAction([layer, partySlot]);
    }

    [FieldAction(Opcode.LSCROLLP2)]
    public void ScrollLayerToPartyActorLinearly(Value layer, Value partySlot, Value duration)
    {
        EmitAction([layer, partySlot, duration]);
    }

    [FieldAction(Opcode.CSCROLLP2)]
    public void ScrollLayerToPartyActorWithEasing(Value layer, Value partySlot, Value duration)
    {
        EmitAction([layer, partySlot, duration]);
    }

    [FieldAction(Opcode.SCROLLSYNC2)]
    public void WaitForLayerScroll(Value layer)
    {
        EmitAction([layer]);
    }

    [FieldAction(Opcode.SCROLLMODE2)]
    public void SCROLLMODE2(Value operand1, Value operand2, Value operand3, Value operand4, Value operand5)
    {
        EmitAction([operand1, operand2, operand3, operand4, operand5]);
    }

    [FieldAction(Opcode.MENUENABLE)]
    public void EnableMenu()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MENUDISABLE)]
    public void DisableMenu()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FOOTSTEPOFFALL)]
    public void DisableAllFootsteps()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FOOTSTEPCUT)]
    public void FOOTSTEPCUT()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.PREMAPJUMP)]
    public void PrepareFieldTransfer(Value fieldId, Value operand2, Value operand3, Value operand4)
    {
        EmitAction([fieldId, operand2, operand3, operand4]);
    }

    [FieldAction(Opcode.SPLIT)]
    public void SplitParty(Value firstX, Value firstY, Value firstZ, Value secondX, Value secondY, Value secondZ, Value thirdX, Value thirdY, Value thirdZ)
    {
        EmitAction([firstX, firstY, firstZ, secondX, secondY, secondZ, thirdX, thirdY, thirdZ]);
    }

    [FieldAction(Opcode.RND)]
    public void RND()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.DCOLADD)]
    public void AddFieldColor(Value red, Value green, Value blue)
    {
        EmitAction([red, green, blue]);
    }

    [FieldAction(Opcode.DCOLSUB)]
    public void SubtractFieldColor(Value red, Value green, Value blue)
    {
        EmitAction([red, green, blue]);
    }

    [FieldAction(Opcode.TCOLADD)]
    public void TransitionAddFieldColor(Value red, Value green, Value blue, Value duration)
    {
        EmitAction([red, green, blue, duration]);
    }

    [FieldAction(Opcode.TCOLSUB)]
    public void TransitionSubtractFieldColor(Value red, Value green, Value blue, Value duration)
    {
        EmitAction([red, green, blue, duration]);
    }

    [FieldAction(Opcode.FCOLADD)]
    public void InterpolateAddedFieldColor(Value startRed, Value startGreen, Value startBlue, Value endRed, Value endGreen, Value endBlue, Value duration)
    {
        EmitAction([startRed, startGreen, startBlue, endRed, endGreen, endBlue, duration]);
    }

    [FieldAction(Opcode.FCOLSUB)]
    public void InterpolateSubtractedFieldColor(Value startRed, Value startGreen, Value startBlue, Value endRed, Value endGreen, Value endBlue, Value duration)
    {
        EmitAction([startRed, startGreen, startBlue, endRed, endGreen, endBlue, duration]);
    }

    [FieldAction(Opcode.COLSYNC)]
    public void WaitForColor()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.DOFFSET)]
    public void SetDisplayOffset(Value x, Value y, Value z)
    {
        EmitAction([x, y, z]);
    }

    [FieldAction(Opcode.LOFFSETS)]
    public void InterpolateDisplayOffsetLinearly(Value startX, Value startY, Value startZ, Value x, Value y, Value z, Value duration)
    {
        EmitAction([startX, startY, startZ, x, y, z, duration]);
    }

    [FieldAction(Opcode.COFFSETS)]
    public void InterpolateDisplayOffsetWithEasing(Value startX, Value startY, Value startZ, Value x, Value y, Value z, Value duration)
    {
        EmitAction([startX, startY, startZ, x, y, z, duration]);
    }

    [FieldAction(Opcode.LOFFSET)]
    public void ChangeDisplayOffsetLinearly(Value x, Value y, Value z, Value duration)
    {
        EmitAction([x, y, z, duration]);
    }

    [FieldAction(Opcode.COFFSET)]
    public void ChangeDisplayOffsetWithEasing(Value x, Value y, Value z, Value duration)
    {
        EmitAction([x, y, z, duration]);
    }

    [FieldAction(Opcode.RUNENABLE)]
    public void EnableRunning()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.RUNDISABLE)]
    public void DisableRunning()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.INITTRACE)]
    public void INITTRACE()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SETDRESS)]
    public void SetCostume(Value characterId, Value costume)
    {
        EmitAction([characterId, costume]);
    }

    [FieldAction(Opcode.GETDRESS)]
    public void ReadCostume(Value characterId)
    {
        EmitAction([characterId]);
    }

    [FieldAction(Opcode.FACEDIR)]
    public void FacePoint(Value x, Value y, Value z, Value duration)
    {
        EmitAction([x, y, z, duration]);
    }

    [FieldAction(Opcode.FACEDIRA)]
    public void FACEDIRA(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.FACEDIRP)]
    public void FACEDIRP(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.FACEDIRLIMIT)]
    public void FACEDIRLIMIT(Value operand1, Value operand2, Value operand3)
    {
        EmitAction([operand1, operand2, operand3]);
    }

    [FieldAction(Opcode.FACEDIROFF)]
    public void FACEDIROFF(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.SARALYOFF)]
    public void SARALYOFF()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SARALYON)]
    public void SARALYON()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SARALYDISPOFF)]
    public void SARALYDISPOFF()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SARALYDISPON)]
    public void SARALYDISPON()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MESMODE)]
    public void MESMODE(Value operand1, Value operand2, Value operand3)
    {
        EmitAction([operand1, operand2, operand3]);
    }

    [FieldAction(Opcode.FACEDIRINIT)]
    public void FACEDIRINIT()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FACEDIRI)]
    public void SetFacingAngles(Value pitch, Value baseline, Value yaw, Value duration)
    {
        EmitAction([pitch, baseline, yaw, duration]);
    }

    [FieldAction(Opcode.JUNCTION)]
    public void JUNCTION(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.SETCAMERA)]
    public void SetCamera(Value cameraId)
    {
        EmitAction([cameraId]);
    }

    [FieldAction(Opcode.BATTLECUT)]
    public void BATTLECUT()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FOOTSTEPCOPY)]
    public void FOOTSTEPCOPY()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.WORLDMAPJUMP)]
    public void TransferToWorldMap(Value entryIndex, Value mode, Value extra)
    {
        EmitAction([entryIndex, mode, extra]);
    }

    [FieldAction(Opcode.RFACEDIRI)]
    public void StartFacingAngles(Value pitch, Value baseline, Value yaw, Value duration)
    {
        EmitAction([pitch, baseline, yaw, duration]);
    }

    [FieldAction(Opcode.RFACEDIR)]
    public void StartFacingPoint(Value x, Value y, Value z, Value duration)
    {
        EmitAction([x, y, z, duration]);
    }

    [FieldAction(Opcode.RFACEDIRA)]
    public void RFACEDIRA(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.RFACEDIRP)]
    public void RFACEDIRP(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.RFACEDIROFF)]
    public void RFACEDIROFF(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.FACEDIRSYNC)]
    public void WaitForFacing()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.COPYINFO)]
    public void CopyActorPosition(Value actorId)
    {
        EmitAction([actorId]);
    }

    [FieldAction(Opcode.PCOPYINFO)]
    public void CopyPartyActorPosition(Value partySlot)
    {
        EmitAction([partySlot]);
    }

    [FieldAction(Opcode.BGSHADEOFF)]
    public void BGSHADEOFF()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.AXIS)]
    public void AXIS(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.AXISSYNC)]
    public void WaitForAxis()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MENUNORMAL)]
    public void OpenMenu()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MENUPHS)]
    public void OpenPartyMenu()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.BGCLEAR)]
    public void SetBackgroundClearValue(Value clearValue)
    {
        EmitAction([clearValue]);
    }

    [FieldAction(Opcode.GETPARTY)]
    public void ReadPartyMember(Value partySlot)
    {
        EmitAction([partySlot]);
    }

    [FieldAction(Opcode.MENUSHOP)]
    public void OpenShop(Value shopId)
    {
        EmitAction([shopId]);
    }

    [FieldAction(Opcode.DISC)]
    public void SetDisc(Value disc)
    {
        EmitAction([disc]);
    }

    [FieldAction(Opcode.DSCROLL3)]
    public void SetLayerScrollAndClearInterpolation(Value layer, Value x, Value y)
    {
        EmitAction([layer, x, y]);
    }

    [FieldAction(Opcode.LSCROLL3)]
    public void InterpolateLayerScrollLinearly(Value layer, Value startX, Value startY, Value x, Value y, Value duration)
    {
        EmitAction([layer, startX, startY, x, y, duration]);
    }

    [FieldAction(Opcode.CSCROLL3)]
    public void InterpolateLayerScrollWithEasing(Value layer, Value startX, Value startY, Value x, Value y, Value duration)
    {
        EmitAction([layer, startX, startY, x, y, duration]);
    }

    [FieldAction(Opcode.MACCEL)]
    public void MACCEL(Value operand1, Value operand2, Value operand3, Value operand4, Value operand5)
    {
        EmitAction([operand1, operand2, operand3, operand4, operand5]);
    }

    [FieldAction(Opcode.MLIMIT)]
    public void MLIMIT(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.ADDITEM)]
    public void AddItem(Value count, Value itemId)
    {
        EmitAction([count, itemId]);
    }

    [FieldAction(Opcode.SETWITCH)]
    public void SETWITCH(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.SETODIN)]
    public void SETODIN()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.RESETGF)]
    public void RESETGF(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.MENUNAME)]
    public void OpenNamingMenu(Value entityName)
    {
        EmitAction([entityName]);
    }

    [FieldAction(Opcode.REST)]
    public void RestParty()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MOVECANCEL)]
    public void CancelActorMovement(Value actorId)
    {
        EmitAction([actorId]);
    }

    [FieldAction(Opcode.PMOVECANCEL)]
    public void CancelPartyActorMovement(Value partySlot)
    {
        EmitAction([partySlot]);
    }

    [FieldAction(Opcode.ACTORMODE)]
    public void ACTORMODE(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.MENUSAVE)]
    public void OpenSaveMenu()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SAVEENABLE)]
    public void SetSaveEnabled(Value enabled)
    {
        EmitAction([enabled]);
    }

    [FieldAction(Opcode.PHSENABLE)]
    public void SetPartySwitchingEnabled(Value enabled)
    {
        EmitAction([enabled]);
    }

    [FieldAction(Opcode.HOLD)]
    public void SetCharacterAvailability(Value characterId, Value isSwitchable, Value isSelectable)
    {
        EmitAction([characterId, isSwitchable, isSelectable]);
    }

    [FieldAction(Opcode.MOVIECUT)]
    public void MOVIECUT()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SETDCAMERA)]
    public void SetDirectCamera(Value cameraId)
    {
        EmitAction([cameraId]);
    }

    [FieldAction(Opcode.CHOICEMUSIC)]
    public void CHOICEMUSIC(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.GETCARD)]
    public void AddCard(Value cardId)
    {
        EmitAction([cardId]);
    }

    [FieldAction(Opcode.DRAWPOINT)]
    public void UseDrawPoint(Value drawPointId)
    {
        EmitAction([drawPointId]);
    }

    [FieldAction(Opcode.PHSPOWER)]
    public void SetPartySwitchPower(Value isPartySwitchEnabled)
    {
        EmitAction([isPartySwitchEnabled]);
    }

    [FieldAction(Opcode.KEY)]
    public void KEY(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.CARDGAME)]
    public void CARDGAME(Value operand1, Value operand2, Value operand3, Value operand4, Value operand5, Value operand6, Value operand7)
    {
        EmitAction([operand1, operand2, operand3, operand4, operand5, operand6, operand7]);
    }

    [FieldAction(Opcode.SETBAR)]
    public void SETBAR(Value operand1, Value operand2)
    {
        EmitAction([operand1, operand2]);
    }

    [FieldAction(Opcode.DISPBAR)]
    public void DISPBAR(Value operand1, Value operand2, Value operand3, Value operand4, Value operand5, Value operand6, Value operand7)
    {
        EmitAction([operand1, operand2, operand3, operand4, operand5, operand6, operand7]);
    }

    [FieldAction(Opcode.KILLBAR)]
    public void HideBar(Value barId)
    {
        EmitAction([barId]);
    }

    [FieldAction(Opcode.SCROLLRATIO2)]
    public void SCROLLRATIO2(Value operand1, Value operand2, Value operand3)
    {
        EmitAction([operand1, operand2, operand3]);
    }

    [FieldAction(Opcode.WHOAMI)]
    public void FindCharacterRow(Value characterId)
    {
        EmitAction([characterId]);
    }

    [FieldAction(Opcode.MUSICSTATUS)]
    public void ReadMusicStatus()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MUSICREPLAY)]
    public void ReplayMusic()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MUSICSKIP)]
    public void MUSICSKIP(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.DYING)]
    public void DYING()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SETHP)]
    public void SetHitPoints(Value characterId, Value hitPoints)
    {
        EmitAction([characterId, hitPoints]);
    }

    [FieldAction(Opcode.GETHP)]
    public void ReadHitPoints(Value characterId)
    {
        EmitAction([characterId]);
    }

    [FieldAction(Opcode.MOVEFLUSH)]
    public void MOVEFLUSH()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MUSICVOLSYNC)]
    public void SyncMusicVolume()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.PUSHANIME)]
    public void PUSHANIME()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.POPANIME)]
    public void POPANIME()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.KEYSCAN2)]
    public void CheckRawHeldButtons(Value mask)
    {
        EmitAction([mask]);
    }

    [FieldAction(Opcode.KEYON2)]
    public void CheckRawPressedButtons(Value mask)
    {
        EmitAction([mask]);
    }

    [FieldAction(Opcode.PARTICLEON)]
    public void EnableParticleEffect(Value effectId)
    {
        EmitAction([effectId]);
    }

    [FieldAction(Opcode.PARTICLEOFF)]
    public void DisableParticleEffect(Value effectId)
    {
        EmitAction([effectId]);
    }

    [FieldAction(Opcode.KEYSIGHNCHANGE)]
    public void KEYSIGHNCHANGE(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.ADDSEEDLEVEL)]
    public void AddSeeDRank(Value amount)
    {
        EmitAction([amount]);
    }

    [FieldAction(Opcode.PARTICLESET)]
    public void SetParticleEffect(Value effectId)
    {
        EmitAction([effectId]);
    }

    [FieldAction(Opcode.SETDRAWPOINT)]
    public void SetDrawPoint(Value drawPointId)
    {
        EmitAction([drawPointId]);
    }

    [FieldAction(Opcode.MENUTIPS)]
    public void OpenTips(Value tipId)
    {
        EmitAction([tipId]);
    }

    [FieldAction(Opcode.LASTIN)]
    public void LASTIN(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.LASTOUT)]
    public void LASTOUT()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SEALEDOFF)]
    public void SEALEDOFF(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.MENUTUTO)]
    public void MENUTUTO()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.OPENEYES)]
    public void OpenEyes()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.CLOSEEYES)]
    public void CloseEyes()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.BLINKEYES)]
    public void SetEyeBlinkParameter(Value blinkParameter)
    {
        EmitAction([blinkParameter]);
    }

    [FieldAction(Opcode.SETCARD)]
    public void SetCardLocation(Value location, Value cardId)
    {
        EmitAction([location, cardId]);
    }

    [FieldAction(Opcode.ADDMAGIC)]
    public void AddMagic(Value characterId, Value magicId, Value count)
    {
        EmitAction([characterId, magicId, count]);
    }

    [FieldAction(Opcode.SWAP)]
    public void SWAP()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SETPARTY2)]
    public void SETPARTY2()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SPUSYNC)]
    public void SPUSYNC(Value operand1)
    {
        EmitAction([operand1]);
    }

    [FieldAction(Opcode.BROKEN)]
    public void BROKEN(Value operand1, Value operand2, Value operand3, Value operand4, Value operand5, Value operand6, Value operand7, Value operand8)
    {
        EmitAction([operand1, operand2, operand3, operand4, operand5, operand6, operand7, operand8]);
    }

    [FieldAction(Opcode.MODELDOOROPEN)]
    public void OpenModelDoor(Value side)
    {
        EmitAction([side]);
    }

    [FieldAction(Opcode.MODELDOORCLOSE)]
    public void CloseModelDoor(Value side)
    {
        EmitAction([side]);
    }

    [FieldAction(Opcode.PREMAPJUMP2)]
    public void PrepareFieldTransferById(Value fieldId)
    {
        EmitAction([fieldId]);
    }

    [FieldAction(Opcode.TUTO)]
    public void TUTO(Value operand1)
    {
        EmitAction([operand1]);
    }
}
