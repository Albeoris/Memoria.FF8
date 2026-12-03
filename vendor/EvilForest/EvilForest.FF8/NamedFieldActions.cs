using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace EvilForest.FF8;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class FieldActionAttribute(Opcode opcode) : Attribute
{
    internal Opcode Opcode { get; } = opcode;
}

public static class NamedFieldActions
{
    private sealed record Action(Opcode Opcode, string Name, string? Immediate, string[] StackArguments)
    {
        internal static Action Read(MethodInfo method, Opcode opcode)
        {
            ParameterInfo[] parameters = method.GetParameters();
            bool immediate = parameters.Length > 0 && parameters[0].ParameterType == typeof(int);
            return new Action(opcode, method.Name, immediate ? parameters[0].Name : null, parameters.Skip(immediate ? 1 : 0).Select(parameter => parameter.Name!).ToArray());
        }
    }

    private static readonly Action[] Definitions = typeof(FieldWriter).GetMethods()
        .Select(method => (Method: method, Native: method.GetCustomAttribute<FieldActionAttribute>()))
        .Where(pair => pair.Native != null)
        .Select(pair => Action.Read(pair.Method, pair.Native!.Opcode))
        .ToArray();

    private static readonly Dictionary<Opcode, Action> ByOpcode = Definitions.ToDictionary(action => action.Opcode);
    private static readonly Dictionary<string, Opcode> ByName = Definitions.ToDictionary(action => action.Name, action => action.Opcode, StringComparer.Ordinal);

    internal static Opcode FromMethod(string name)
    {
        return ByName[name];
    }

    internal static int? OperandCount(Opcode opcode)
    {
        return ByOpcode.TryGetValue(opcode, out var action) ? action.StackArguments.Length : null;
    }

    public static string? Signature(Opcode opcode)
    {
        if (!ByOpcode.TryGetValue(opcode, out var action))
        {
            return null;
        }
        IEnumerable<string> arguments = action.Immediate is string name ? action.StackArguments.Prepend(name) : action.StackArguments;
        return $"{action.Name}({string.Join(", ", arguments)})";
    }

    internal static bool TryFormat(Word word, string[] values, out string action)
    {
        action = string.Empty;
        if (!ByOpcode.TryGetValue(word.Opcode, out var definition) || values.Length != definition.StackArguments.Length || word.Parameter.HasValue != (definition.Immediate != null))
        {
            return false;
        }
        var arguments = definition.StackArguments.Zip(values, (name, value) => $"{name}: {value}");
        if (word.Parameter is int parameter)
        {
            arguments = arguments.Prepend($"{definition.Immediate}: {parameter.ToString(CultureInfo.InvariantCulture)}");
        }
        action = $"field.{definition.Name}({string.Join(", ", arguments)});";
        return true;
    }
}

public sealed partial class FieldWriter
{
    private void EmitAction(Value[] operands, [CallerMemberName] string caller = "")
    {
        Command(NamedFieldActions.FromMethod(caller), operands);
    }

    private void EmitParameterizedAction(int parameter, Value[] operands, [CallerMemberName] string caller = "")
    {
        Parameterized(NamedFieldActions.FromMethod(caller), parameter, operands);
    }

    [FieldAction(Opcode.NOP)]
    public void NoOperation()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MOVE)]
    public void MoveTo(Value x, Value y, Value z, Value stopDistance)
    {
        EmitAction([x, y, z, stopDistance]);
    }

    [FieldAction(Opcode.RMOVE)]
    public void StartMoveTo(Value x, Value y, Value z, Value stopDistance)
    {
        EmitAction([x, y, z, stopDistance]);
    }

    [FieldAction(Opcode.MOVESYNC)]
    public void WaitForMovement()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MSPEED)]
    public void SetMovementSpeed(Value speed)
    {
        EmitAction([speed]);
    }

    [FieldAction(Opcode.DIR)]
    public void SetDirection(Value angle256)
    {
        EmitAction([angle256]);
    }

    [FieldAction(Opcode.ANIMESYNC)]
    public void WaitForAnimation()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.OFFSETSYNC)]
    public void WaitForDisplayOffset()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SHOW)]
    public void ShowActor()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.HIDE)]
    public void HideActor()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.USE)]
    public void ActivateActor()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.UNUSE)]
    public void DeactivateActor()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.SETPC)]
    public void BindPartyCharacter(Value characterId)
    {
        EmitAction([characterId]);
    }

    [FieldAction(Opcode.ISPARTY)]
    public void FindPartySlot(Value characterId)
    {
        EmitAction([characterId]);
    }

    [FieldAction(Opcode.THROUGHON)]
    public void DisableCollision()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.THROUGHOFF)]
    public void EnableCollision()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.TALKON)]
    public void EnableTalk()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.TALKOFF)]
    public void DisableTalk()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.PUSHON)]
    public void EnablePush()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.PUSHOFF)]
    public void DisablePush()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.TALKRADIUS)]
    public void SetTalkRadius(Value radius)
    {
        EmitAction([radius]);
    }

    [FieldAction(Opcode.PUSHRADIUS)]
    public void SetPushRadius(Value radius)
    {
        EmitAction([radius]);
    }

    [FieldAction(Opcode.LINEON)]
    public void EnableLine()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.LINEOFF)]
    public void DisableLine()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.DOORLINEON)]
    public void EnableDoorLine()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.DOORLINEOFF)]
    public void DisableDoorLine()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FOOTSTEPON)]
    public void EnableFootsteps()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FOOTSTEPOFF)]
    public void DisableFootsteps()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FOLLOWON)]
    public void EnablePartyFollow()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.FOLLOWOFF)]
    public void DisablePartyFollow()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.BGDRAW)]
    public void DisplayBackgroundFrame(Value frame)
    {
        EmitAction([frame]);
    }

    [FieldAction(Opcode.BGOFF)]
    public void HideBackground()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.BGANIMESPEED)]
    public void SetBackgroundAnimationSpeed(Value speed)
    {
        EmitAction([speed]);
    }

    [FieldAction(Opcode.BGANIMESYNC)]
    public void WaitForBackgroundAnimation()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.ANIMESPEED)]
    public void SetAnimationSpeed(Value speed)
    {
        EmitAction([speed]);
    }

    [FieldAction(Opcode.MESSYNC)]
    public void WaitForMessage(Value window)
    {
        EmitAction([window]);
    }

    [FieldAction(Opcode.WINCLOSE)]
    public void CloseMessageWindow(Value window)
    {
        EmitAction([window]);
    }

    [FieldAction(Opcode.MAPFADEON)]
    public void EnableMapFade()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.MAPFADEOFF)]
    public void DisableMapFade()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.ADDPARTY)]
    public void AddPartyCharacter(Value characterId)
    {
        EmitAction([characterId]);
    }

    [FieldAction(Opcode.SUBPARTY)]
    public void RemovePartyCharacter(Value characterId)
    {
        EmitAction([characterId]);
    }

    [FieldAction(Opcode.WHERECARD)]
    public void FindCardLocation(Value cardId)
    {
        EmitAction([cardId]);
    }

    [FieldAction(Opcode.HOWMANYCARD)]
    public void CountCards(Value cardId)
    {
        EmitAction([cardId]);
    }

    [FieldAction(Opcode.ADDGIL)]
    public void AddGil(Value amount)
    {
        EmitAction([amount]);
    }

    [FieldAction(Opcode.ADDPASTGIL)]
    public void AddPastGil(Value amount)
    {
        EmitAction([amount]);
    }

    [FieldAction(Opcode.SETBATTLEMUSIC)]
    public void SetBattleMusic(Value musicId)
    {
        EmitAction([musicId]);
    }

    [FieldAction(Opcode.SETPLACE)]
    public void SetPlace(Value placeId)
    {
        EmitAction([placeId]);
    }

    [FieldAction(Opcode.Unknown1)]
    public void SetSavedBattleFlagBit4(Value value)
    {
        EmitAction([value]);
    }

    [FieldAction(Opcode.Unknown4)]
    public void SetFacingHold(Value value)
    {
        EmitAction([value]);
    }

    [FieldAction(Opcode.Unknown5)]
    public void QueryItemPresence(Value itemId)
    {
        EmitAction([itemId]);
    }

    [FieldAction(Opcode.Unknown6)]
    public void TurnLinearNegative(Value angle256, Value frames)
    {
        EmitAction([angle256, frames]);
    }

    [FieldAction(Opcode.Unknown7)]
    public void TurnLinearPositive(Value angle256, Value frames)
    {
        EmitAction([angle256, frames]);
    }

    [FieldAction(Opcode.Unknown8)]
    public void TurnCosineNegative(Value angle256, Value frames)
    {
        EmitAction([angle256, frames]);
    }

    [FieldAction(Opcode.Unknown9)]
    public void TurnCosinePositive(Value angle256, Value frames)
    {
        EmitAction([angle256, frames]);
    }

    [FieldAction(Opcode.Unknown10)]
    public void ReadMusicPosition()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.Unknown11)]
    public void StartCosineTurnTowardPartySlot(Value partySlot, Value frames)
    {
        EmitAction([partySlot, frames]);
    }

    [FieldAction(Opcode.Unknown12)]
    public void WaitForTurnCompletion()
    {
        EmitAction([]);
    }

    [FieldAction(Opcode.Unknown13)]
    public void QuerySoundEffectAttribute(Value effectId)
    {
        EmitAction([effectId]);
    }

    [FieldAction(Opcode.Unknown14)]
    public void SetSoundStopExclusionMask(Value mask)
    {
        EmitAction([mask]);
    }

    [FieldAction(Opcode.Unknown15)]
    public void SetLadderSpeed(Value speed)
    {
        EmitAction([speed]);
    }

    [FieldAction(Opcode.Unknown16)]
    public void SelectDrawPoint(Value oneBasedIndex)
    {
        EmitAction([oneBasedIndex]);
    }
}
