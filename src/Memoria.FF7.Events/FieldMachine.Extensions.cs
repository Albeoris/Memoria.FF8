namespace Memoria.FF7.Events;

public sealed partial class FieldMachine
{
    private readonly IFieldHost? host;
    private readonly Dictionary<(int Entity, int Priority, int Pc), FieldHostRequest> pendingRequests = [];

    public void CopyPendingRequestIds(HashSet<long> destination)
    {
        destination.Clear();
        foreach (FieldHostRequest request in pendingRequests.Values)
        {
            destination.Add(request.Id);
        }
    }
    private long nextRequestId = 1;

    private byte B(int id, int offset) => program.Read(entities[id].Pc + offset);
    private ushort W(int id, int offset) => (ushort)(B(id, offset) | B(id, offset + 1) << 8);
    private short S(int id, int offset) => unchecked((short)W(id, offset));
    private FieldBank Bank(int id, int half)
    {
        byte packed = B(id, 1 + (half - 1) / 2);
        return (FieldBank)((half & 1) == 1 ? packed >> 4 : packed & 15);
    }
    private byte R8(int id, int half, int offset) => Variables.ReadByte(Bank(id, half), B(id, offset));
    private short R16(int id, int half, int offset) => Variables.ReadWord(Bank(id, half), W(id, offset));
    private void Advance(int id, int length) => entities[id].Pc = unchecked((ushort)(entities[id].Pc + length));

    private bool Host(int id, FieldCommand command, int length, bool yieldAfter = false, bool firstCallYields = false, Action<int>? result = null, bool applyPendingResult = false, Action<FieldHostReply>? replyResult = null)
    {
        if (inspection is not null)
        {
            if (inspection.ActorReply is not null && command is FieldActorQuery query)
            {
                FieldHostReply answer = inspection.ActorReply(query);
                result?.Invoke(answer.Value);
                replyResult?.Invoke(answer);
                Advance(id, length);
                return false;
            }
            if (inspection.StopAtHost)
            {
                throw new InputInspectionBoundaryException();
            }
            inspection.Commands.Add(command);
            result?.Invoke(0);
            replyResult?.Invoke(new(true, Position: new(0, 0, 0, 0)));
            Advance(id, length);
            return false;
        }
        if (host is null)
        {
            throw new NotSupportedException($"Required FFVII host operation {command.GetType().Name} has no binding.");
        }
        var key = (id, entities[id].Priority, entities[id].Pc);
        bool first = !pendingRequests.TryGetValue(key, out FieldHostRequest? request);
        if (first)
        {
            request = new FieldHostRequest(checked(nextRequestId++), id, key.Priority, key.Pc, command);
            pendingRequests.Add(key, request);
        }
        FieldHostReply reply = host.Execute(request!);
        if (!reply.Completed || (first && firstCallYields))
        {
            if (applyPendingResult)
            {
                result?.Invoke(reply.Value);
            }
            return true;
        }
        result?.Invoke(reply.Value);
        replyResult?.Invoke(reply);
        pendingRequests.Remove(key);
        Advance(id, length);
        return yieldAfter;
    }

    private FieldMinigameCommand ReadMinigameCommand(int pc)
    {
        ushort Word(int offset) => (ushort)(program.Read(pc + offset) | program.Read(pc + offset + 1) << 8);
        if (program.Read(pc) != 0x20)
        {
            throw new InvalidDataException("A native minigame request requires its original MINIGAME instruction.");
        }
        return new(new(Word(1), unchecked((short)Word(3)), unchecked((short)Word(5)), Word(7), program.Read(pc + 9)), program.Read(pc + 10));
    }
    private FieldModelEffectCommand ReadModelEffectCommand(int pc)
    {
        int length = program.Read(pc + 1);
        if (program.Read(pc) != 0x28 || length < 3)
        {
            throw new InvalidDataException("A native model effect requires its original length and selector.");
        }
        byte[] payload = Enumerable.Range(3, length - 3).Select(offset => program.Read(pc + offset)).ToArray();
        return new(program.Read(pc + 2), payload.Length == 0 ? null : payload[0]) { Payload = payload };
    }

    private void RestoreHostRequests(FieldVmSnapshot snapshot)
    {
        if (snapshot.NextRequestId < 1)
        {
            throw new InvalidDataException("Invalid FFVII next host request ID.");
        }
        nextRequestId = snapshot.NextRequestId;
        HashSet<long> ids = [];
        foreach (FieldHostRequest request in snapshot.PendingRequests ?? [])
        {
            if (request is null || request.Command is null || request.Id < 1 || request.Id >= nextRequestId || !ids.Add(request.Id) || request.Entity < 0 || request.Entity >= entities.Length || request.Priority is < 0 or > 7 || request.ProgramCounter < 0 || request.ProgramCounter >= program.Length)
            {
                throw new InvalidDataException("Invalid FFVII pending host request.");
            }
            FieldHostRequest restored = request;
            if (request.Command is FieldModelEffectCommand { Wait: false, Payload: null } legacyEffect)
            {
                FieldModelEffectCommand decoded = ReadModelEffectCommand(request.ProgramCounter);
                if (decoded.Operation != legacyEffect.Operation || decoded.Mode != legacyEffect.Mode)
                {
                    throw new InvalidDataException("The saved model-effect request differs from its original script operands.");
                }
                restored = request with { Command = decoded };
            }
            if (request.Command is FieldMinigameCommand minigame && minigame != ReadMinigameCommand(request.ProgramCounter))
            {
                throw new InvalidDataException("The saved minigame request differs from its original script operands.");
            }
            if (!pendingRequests.TryAdd((request.Entity, request.Priority, request.ProgramCounter), restored))
            {
                throw new InvalidDataException("Duplicate FFVII pending host request owner.");
            }
            Entity entity = entities[request.Entity];
            if (!HasHostWaitOwner(entity, request.Priority, request.ProgramCounter))
            {
                throw new InvalidDataException("FFVII pending host request has no active or suspended script owner.");
            }
        }
    }

    private static bool HasHostWaitOwner(Entity entity, int priority, int pc)
    {
        return entity.Priority == priority ? entity.Pc == pc : entity.Priority < priority && entity.Saved[priority] == pc;
    }

    private void RetireReplacedHostWaits(int id)
    {
        Entity entity = entities[id];
        foreach (var key in pendingRequests.Keys.Where(key => key.Entity == id && !HasHostWaitOwner(entity, key.Priority, key.Pc)).ToArray())
        {
            pendingRequests.Remove(key);
        }
    }

    private void CancelPreemptedMovement(int id)
    {
        var key = (id, entities[id].Priority, entities[id].Pc);
        if (pendingRequests.TryGetValue(key, out FieldHostRequest? request) && request.Command is FieldActorMove or FieldActorJump or FieldActorLadder)
        {
            if (host is null)
            {
                throw new NotSupportedException("Restored pending motion requires its FFVII host before preemption.");
            }
            host.Cancel(request);
            pendingRequests.Remove(key);
        }
    }

    private bool Compare(int left, int right, int operation)
    {
        const int mask = 255;
        return operation switch
        {
            0 => left == right,
            1 => left != right,
            2 => left > right,
            3 => left < right,
            4 => left >= right,
            5 => left <= right,
            6 => ((left & right) & mask) != 0,
            7 => ((left ^ right) & mask) != 0,
            8 => ((left | right) & mask) != 0,
            9 when right is >= 0 and < 32 => ((left & (1 << right)) & mask) != 0,
            10 when right is >= 0 and < 32 => ((left & (1 << right)) & mask) == 0,
            _ => throw new NotSupportedException($"Unsupported FFVII comparison operation {operation} or bit index {right}.")
        };
    }

    private readonly record struct FieldConditional(int Left, int Right, int Operation, FieldVariableRead LeftSource, FieldVariableRead RightSource, ushort MatchedPc, ushort UnmatchedPc);

    private FieldConditional ReadConditional(int id, byte opcode)
    {
        bool word = opcode >= 0x16;
        bool unsigned = opcode >= 0x18;
        bool longBranch = (opcode & 1) != 0;
        int left = word ? R16(id, 1, 2) : R8(id, 1, 2);
        int right = word ? R16(id, 2, 4) : R8(id, 2, 3);
        if (unsigned)
        {
            left = (ushort)left;
            right = (ushort)right;
        }
        int branchOffset = word ? 7 : 5;
        int length = branchOffset + (longBranch ? 2 : 1);
        int distance = longBranch ? S(id, branchOffset) : B(id, branchOffset);
        int pc = entities[id].Pc;
        return new(left, right, B(id, word ? 6 : 4), new(Bank(id, 1), word ? W(id, 2) : B(id, 2), word), new(Bank(id, 2), word ? W(id, 4) : B(id, 3), word), unchecked((ushort)(pc + length)), unchecked((ushort)(pc + branchOffset + distance)));
    }

    private bool ExecuteExtended(int id, byte opcode)
    {
        switch (opcode)
        {
            case 0x30:
            case 0x31:
            case 0x32:
            {
                bool mapped = (B(id, 2) & 2) != 0;
                ushort keys = opcode switch
                {
                    0x30 => mapped ? Input.Held : Input.RawHeld,
                    0x31 => mapped ? Input.Pressed : Input.RawPressed,
                    _ => mapped ? Input.Released : Input.RawReleased
                };
                Advance(id, (keys & W(id, 1)) != 0 ? 4 : B(id, 3) + 3);
                return false;
            }
            case 0x76:
            case 0x78:
            {
                int left = R8(id, 1, 2);
                int right = R8(id, 2, 3);
                int value = opcode == 0x76 ? Math.Min(255, left + right) : Math.Max(0, left - right);
                Variables.WriteByte(Bank(id, 1), B(id, 2), (byte)value);
                Advance(id, 4);
                return false;
            }
            case 0x7A:
                Variables.WriteByte(Bank(id, 2), B(id, 2), (byte)Math.Min(255, R8(id, 2, 2) + 1));
                Advance(id, 3);
                return false;
            case 0x7C:
                Variables.WriteByte(Bank(id, 2), B(id, 2), (byte)Math.Max(0, R8(id, 2, 2) - 1));
                Advance(id, 3);
                return false;
            case 0x77:
            {
                int value = Math.Min(short.MaxValue, R16(id, 1, 2) + R16(id, 2, 3));
                Variables.WriteWord(Bank(id, 1), B(id, 2), unchecked((short)value));
                Advance(id, 5);
                return false;
            }
            case >= 0x82 and <= 0x84:
            {
                int bit = R8(id, 2, 3);
                if (bit >= 32)
                {
                    throw new NotSupportedException("Bit index exceeds the proved 32-bit shift contract.");
                }
                int value = R8(id, 1, 2);
                int mask = 1 << bit;
                value = opcode == 0x82 ? value | mask : opcode == 0x83 ? value & ~mask : value ^ mask;
                Variables.WriteByte(Bank(id, 1), B(id, 2), unchecked((byte)value));
                Advance(id, 4);
                return false;
            }
            case 0x85:
            case 0x86:
            case 0x87:
            case 0x88:
            case 0x89:
            case 0x8A:
            case 0x8B:
            case 0x8D:
            case 0x8E:
            case 0x8F:
            case 0x90:
            case 0x91:
            case 0x92:
            case 0x93:
            case 0x94:
            {
                bool word = (opcode & 1) == 0;
                int left = word ? R16(id, 1, 2) : R8(id, 1, 2);
                int right = word ? R16(id, 2, 3) : R8(id, 2, 3);
                int value = opcode switch
                {
                    0x85 or 0x86 => left + right,
                    0x87 or 0x88 => left - right,
                    0x89 or 0x8A => left * right,
                    0x8B => right == 0 ? throw new InvalidDataException("FFVII division divisor is zero.") : left / right,
                    0x8D or 0x8E => right == 0 ? throw new InvalidDataException("FFVII remainder divisor is zero.") : left % right,
                    0x8F or 0x90 => left & right,
                    0x91 or 0x92 => left | right,
                    _ => left ^ right
                };
                if (word)
                {
                    Variables.WriteWord(Bank(id, 1), B(id, 2), unchecked((short)value));
                }
                else
                {
                    Variables.WriteByte(Bank(id, 1), B(id, 2), unchecked((byte)value));
                }
                Advance(id, word ? 5 : 4);
                return false;
            }
            case >= 0x95 and <= 0x98:
            {
                bool word = (opcode & 1) == 0;
                int delta = opcode < 0x97 ? 1 : -1;
                if (word)
                {
                    Variables.WriteWord(Bank(id, 2), B(id, 2), unchecked((short)(R16(id, 2, 2) + delta)));
                }
                else
                {
                    Variables.WriteByte(Bank(id, 2), B(id, 2), unchecked((byte)(R8(id, 2, 2) + delta)));
                }
                Advance(id, 3);
                return false;
            }
            case >= 0x14 and <= 0x19:
            {
                FieldConditional condition = ReadConditional(id, opcode);
                entities[id].Pc = Compare(condition.Left, condition.Right, condition.Operation) ? condition.MatchedPc : condition.UnmatchedPc;
                return false;
            }
            default:
                return ExecuteHostOpcode(id, opcode);
        }
    }
}
