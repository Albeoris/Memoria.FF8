using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Albeoris.Games.FF8.Msd;
using EvilForest.FF8;
using EvilForest.FieldScripts;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public sealed record FieldEditLocation(FieldScriptEdit Edit, int Start, int End, IReadOnlyList<int> ActionStarts);

public sealed record FieldScriptCompilation(byte[] Program, byte[] Messages, FieldScriptBindingTable? Bindings)
{
    public IReadOnlyList<FieldEditLocation> EditLocations { get; init; } = [];
    public IReadOnlyDictionary<int, string> TextOverlays { get; init; } = new Dictionary<int, string>();
    public IReadOnlyList<FieldScriptActorBinding> Actors { get; init; } = [];
    internal IReadOnlyDictionary<(string Package, string Text), int> MessageIds { get; init; } = new Dictionary<(string, string), int>();
}

public sealed record FieldScriptInstruction(int Operation, int ScriptPointer, string Opcode, int? Parameter, uint EncodedWord, int? BranchTarget);

public static partial class FieldScriptCompiler
{
    private sealed record ResolvedEdit(OwnedFieldScriptPatch Owner, FieldScriptEdit Edit, string Package);
    private sealed record BranchFixup(int Operation, int? BaselineTarget, Dictionary<string, int>? Labels, string? Label, int? HighByte);
    private sealed record PreparedPlan(ResolvedEdit[] Edits, IReadOnlyDictionary<(string Package, string Text), int> MessageIds, byte[] Messages, IReadOnlyDictionary<int, string> TextOverlays, FieldScriptBinding[] Bindings, ActorPlan Actors);

    public static string ExportSource(byte[] program, string fieldName, FieldHints? hints = null) => FieldScriptSource.Export(program, fieldName, hints);

    public static byte[] CompileSource(string source) => FieldScriptSource.Compile(source);

    public static IReadOnlyList<FieldScriptInstruction> ReadInstructions(byte[] program)
    {
        JsmFile file = ReadClassic(program);
        int owner = -1;
        FieldScriptInstruction[] instructions = new FieldScriptInstruction[file.Code.Length];
        for (int position = 0; position < file.Code.Length; position++)
        {
            while (owner + 1 < file.Scripts.Length && file.Scripts[owner + 1].Position <= position)
            {
                owner++;
            }
            Word word = file.Code[position];
            int? target = word.Opcode is Opcode.JMP or Opcode.JPF && word.Parameter is int relative ? Word.BranchTarget(position, relative) : null;
            instructions[position] = new(position, position < file.End.Position ? owner : -1, word.Opcode.ToString(), word.Parameter, word.Encode(), target);
        }
        return Array.AsReadOnly(instructions);
    }

    public static FieldScriptCompilation Compile(byte[] program, byte[] msd, int fieldId, string fieldName, string language, IReadOnlyList<OwnedFieldScriptPatch> patches, string? contentLanguage = null, Func<FieldScriptActorModel, int>? resolveActorModel = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(msd);
        ArgumentNullException.ThrowIfNull(patches);
        if (patches.Count == 0)
        {
            return new(program, msd, null);
        }
        string baseLanguage = GameResourceLanguages.Normalize(language) ?? throw new InvalidDataException("A native resource language is required.");
        string textLanguage = CanonicalLocale(contentLanguage) ?? baseLanguage;
        JsmFile file = ReadClassic(program);
        if (file.Code.Any(word => IsPrivateOperand(word)))
        {
            throw new InvalidDataException("The selected base field uses a reserved field-script binding operand.");
        }
        string hash = Convert.ToHexString(SHA256.HashData(program));
        PreparedPlan plan = PreparePlan(file, msd, fieldId, fieldName, baseLanguage, textLanguage, hash, patches, resolveActorModel);
        List<FieldEditLocation> locations = [];
        byte[] effective = Link(file, plan, locations);
        if (effective.AsSpan().SequenceEqual(file.Write()))
        {
            effective = program;
        }
        FieldScriptBindingTable? bindings = plan.Bindings.Length > 0 ? new(1, Convert.ToHexString(SHA256.HashData(effective)), plan.Bindings) : null;
        return new(effective, plan.Messages, bindings) { EditLocations = locations, TextOverlays = plan.TextOverlays, MessageIds = plan.MessageIds, Actors = plan.Actors.Bindings };
    }

    private static PreparedPlan PreparePlan(JsmFile file, byte[] msd, int fieldId, string fieldName, string baseLanguage, string textLanguage, string hash, IReadOnlyList<OwnedFieldScriptPatch> patches, Func<FieldScriptActorModel, int>? resolveActorModel)
    {
        Dictionary<(string Package, string Text), int> messageIds = [];
        Dictionary<int, string> textOverlays = [];
        List<byte[]> messages = [];
        List<FieldScriptBinding> bindings = [];
        List<FieldScriptBinding> declarations = [];
        List<ResolvedEdit> edits = [];
        List<(OwnedFieldScriptPatch Owner, string Package, FieldScriptActor Actor)> actors = [];
        System.Text.Encoding encoding = NativeTextEncoding.CreateField(baseLanguage, fieldName);
        int messageCount = MsdFile.Read(msd, encoding).Texts.Count;
        foreach (OwnedFieldScriptPatch owner in patches.OrderBy(item => item.PackageId, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.RelativePath, StringComparer.Ordinal))
        {
            FieldScriptMods.Validate(owner);
            FieldScriptPatch patch = owner.Patch;
            if (patch.FieldId != fieldId || !patch.FieldName.Equals(fieldName, StringComparison.OrdinalIgnoreCase))
            {
                throw Problem(owner, $"Field ID and name must match the installed {fieldId}/{fieldName}.");
            }
            if (!FieldScriptMods.MatchesLanguage(patch.Languages, baseLanguage))
            {
                throw Problem(owner, $"No field script targets the {baseLanguage} resource language.");
            }
            if (!FieldScriptVariableState.TryGetPackage(owner.PackageId, out string package))
            {
                throw Problem(owner, "Expected a stable native Memoria package ID.");
            }
            declarations.AddRange(patch.Variables.OrderBy(variable => variable.Scope).ThenBy(variable => variable.Name, StringComparer.Ordinal).Select(variable => new FieldScriptBinding(package, variable.Name, variable.Scope, variable.Initial)));
            IReadOnlyList<FieldScriptEdit> selected = SelectEdits(owner, hash, baseLanguage);
            actors.AddRange(patch.Actors.OrderBy(actor => actor.Name, StringComparer.Ordinal).Select(actor => (owner, package, actor)));
            FieldScriptAction[] actions = selected.SelectMany(edit => edit.Actions).Concat(patch.Actors.SelectMany(ActorActions)).ToArray();
            foreach (FieldScriptEdit edit in selected)
            {
                ValidateAnchor(file, owner, edit);
                edits.Add(new(owner, edit, package));
            }
            foreach (string key in actions.Select(action => action.Text).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                if (!patch.Dialogue.TryGetValue(key, out Dictionary<string, string>? translations) || FindLocale(translations, baseLanguage) is not string baseline)
                {
                    throw Problem(owner, $"Authored message '{key}' requires {baseLanguage} text for its base resource.");
                }
                string nativeText = NormalizeMessage(baseline);
                byte[] encoded = EncodeDialogueCarrier(encoding, nativeText);
                int id = checked(messageCount + messages.Count);
                if (id > ushort.MaxValue || !messageIds.TryAdd((package, key), id))
                {
                    throw Problem(owner, "Authored message identifiers are duplicated or exceed the native message table.");
                }
                messages.Add(encoded);
                string visibleText = FindLocale(translations, textLanguage) is string translated ? NormalizeMessage(translated) : nativeText;
                // The native table supplies the message address. The selected resource carries the exact Unicode text when its base codepage or locale differs.
                if (encoding.GetString(encoded) != visibleText)
                {
                    textOverlays.Add(id, visibleText);
                }
            }
            foreach (FieldScriptVariableRef reference in actions.SelectMany(action => new[] { action.Read, action.Write }).OfType<FieldScriptVariableRef>().Distinct().OrderBy(reference => reference.Scope).ThenBy(reference => reference.Name, StringComparer.Ordinal))
            {
                FieldScriptVariableDeclaration declaration = patch.Variables.SingleOrDefault(value => value.Name == reference.Name && value.Scope == reference.Scope)
                    ?? throw Problem(owner, $"Named variable '{reference.Scope}:{reference.Name}' is missing from this package document.");
                bindings.Add(new(package, declaration.Name, declaration.Scope, declaration.Initial));
            }
        }
        // Keep the referenced operand indexes stable when package authors add presentation-only declarations.
        var referenced = bindings.Select(binding => (binding.Package, binding.Scope, binding.Name)).ToHashSet();
        bindings.AddRange(declarations.Where(binding => referenced.Add((binding.Package, binding.Scope, binding.Name))));
        if (bindings.Count >= FieldScriptBindingTable.OperandLimit - FieldScriptBindingTable.OperandBase)
        {
            throw new InvalidDataException("Field-script named variables exceed the operand domain.");
        }
        ResolvedEdit[] sorted = edits.OrderBy(edit => edit.Edit.Operation).ToArray();
        for (int index = 1; index < sorted.Length; index++)
        {
            ResolvedEdit previous = sorted[index - 1];
            ResolvedEdit next = sorted[index];
            if (next.Edit.Operation < previous.Edit.Operation + Math.Max(1, previous.Edit.Expect.Count))
            {
                throw Problem(next.Owner, $"Operation {next.Edit.Operation} overlaps an edit owned by {previous.Owner.PackageId}:{previous.Owner.RelativePath}.");
            }
        }
        return new(sorted, messageIds, AppendMessages(msd, messages, encoding), textOverlays, bindings.ToArray(), PlanActors(file, actors, resolveActorModel));
    }

    private static IReadOnlyList<FieldScriptEdit> SelectEdits(OwnedFieldScriptPatch owner, string hash, string language)
    {
        FieldScriptPatch patch = owner.Patch;
        if (patch.Variants.Count == 0)
        {
            if (patch.BaseProgramSha256 is string expected && !expected.Equals(hash, StringComparison.OrdinalIgnoreCase))
            {
                throw Problem(owner, $"Base program fingerprint differs from selected {language} {hash}.");
            }
            return patch.Edits;
        }
        FieldScriptVariant[] variants = patch.Variants.Where(variant => FieldScriptMods.MatchesVariant(variant, hash, language)).ToArray();
        return variants is [FieldScriptVariant variant] ? variant.Edits : throw Problem(owner, $"Expected exactly one variant for selected {language} program {hash}.");
    }

    private static void ValidateAnchor(JsmFile file, OwnedFieldScriptPatch owner, FieldScriptEdit edit)
    {
        if ((uint)edit.ScriptPointer >= file.Scripts.Length)
        {
            throw Problem(owner, $"Script pointer {edit.ScriptPointer} is absent.");
        }
        int start = file.Scripts[edit.ScriptPointer].Position;
        int end = edit.ScriptPointer + 1 < file.Scripts.Length ? file.Scripts[edit.ScriptPointer + 1].Position : file.End.Position;
        if (edit.Operation <= start || edit.Operation >= end || edit.Expect.Count > end - edit.Operation)
        {
            throw Problem(owner, $"Operation {edit.Operation} must be inside script pointer {edit.ScriptPointer} after its entry label.");
        }
        if (edit.Anchor is uint anchor && file.Code[edit.Operation].Encode() != anchor)
        {
            throw Problem(owner, $"Insertion anchor differs at operation {edit.Operation}.");
        }
        for (int index = 0; index < edit.Expect.Count; index++)
        {
            if (file.Code[edit.Operation + index].Encode() != edit.Expect[index])
            {
                throw Problem(owner, $"Expected original instruction differs at operation {edit.Operation + index}.");
            }
        }
    }

    private static byte[] Link(JsmFile file, PreparedPlan plan, List<FieldEditLocation>? locations = null)
    {
        List<Word> words = [];
        List<BranchFixup> branches = [];
        int[] positions = Enumerable.Repeat(-1, file.Code.Length + 1).ToArray();
        var bindingOperands = plan.Bindings.Select((binding, index) => (Key: (binding.Package, binding.Scope, binding.Name), Operand: index + FieldScriptBindingTable.OperandBase)).ToDictionary(item => item.Key, item => item.Operand);
        Dictionary<string, Dictionary<string, int>> packageLabels = new(StringComparer.Ordinal);
        int nextEdit = 0;
        int position = 0;
        List<ScriptPointer> appendedPointers = [];
        ScriptPointer? appendedEnd = null;
        while (position < file.Code.Length)
        {
            if (position == file.End.Position && plan.Actors.Additions.Length > 0)
            {
                AppendActorScripts(plan, words, branches, bindingOperands, appendedPointers);
                appendedEnd = file.End with { Position = words.Count };
            }
            positions[position] = words.Count;
            if (nextEdit < plan.Edits.Length && plan.Edits[nextEdit].Edit.Operation == position)
            {
                ResolvedEdit selected = plan.Edits[nextEdit++];
                if (!packageLabels.TryGetValue(selected.Package, out Dictionary<string, int>? labels))
                {
                    labels = new(StringComparer.Ordinal);
                    packageLabels.Add(selected.Package, labels);
                }
                List<int>? starts = locations is null ? null : new(selected.Edit.Actions.Count);
                foreach (FieldScriptAction action in selected.Edit.Actions)
                {
                    if (action.Label is string label && (!ValidLabel(label) || !labels.TryAdd(label, words.Count)))
                    {
                        throw Problem(selected.Owner, $"Invalid or duplicate label '{label}' at original operation {position}.");
                    }
                    starts?.Add(words.Count);
                    AddAction(words, branches, labels, selected.Owner, selected.Package, action, bindingOperands, plan, file.Scripts.Length);
                }
                locations?.Add(new(selected.Edit, positions[position], words.Count, starts!));
                if (selected.Edit.Expect.Count > 0)
                {
                    position += selected.Edit.Expect.Count;
                    continue;
                }
            }
            Word original = file.Code[position];
            if (original.Opcode is Opcode.JMP or Opcode.JPF && original.Parameter is int displacement)
            {
                int target = Word.BranchTarget(position, displacement);
                branches.Add(new(words.Count, target, null, null, NoncanonicalHighByte(displacement)));
            }
            words.Add(original);
            position++;
        }
        if (file.End.Position == file.Code.Length && plan.Actors.Additions.Length > 0)
        {
            AppendActorScripts(plan, words, branches, bindingOperands, appendedPointers);
            appendedEnd = file.End with { Position = words.Count };
        }
        positions[^1] = words.Count;
        foreach (BranchFixup branch in branches)
        {
            int target = branch.BaselineTarget is int baseline ? ResolvePosition(positions, baseline) : branch.Labels!.TryGetValue(branch.Label!, out int local) ? local : -1;
            if ((uint)target >= words.Count)
            {
                throw new InvalidDataException($"Linked branch at operation {branch.Operation} reaches a missing or removed instruction.");
            }
            short displacement = unchecked((short)(target - branch.Operation));
            int parameter = branch.HighByte is int high ? (((high << 16) | (ushort)displacement) << 8) >> 8 : displacement;
            words[branch.Operation] = words[branch.Operation] with { Parameter = parameter };
        }
        ScriptPointer[] pointers = file.Scripts.Select(pointer => pointer with { Position = ResolvePosition(positions, pointer.Position) }).Concat(appendedPointers).ToArray();
        ScriptPointer end = appendedEnd ?? file.End with { Position = ResolvePosition(positions, file.End.Position) };
        if (pointers.Where((pointer, index) => pointer.Position >= (index + 1 < pointers.Length ? pointers[index + 1].Position : end.Position)).Any())
        {
            throw new InvalidDataException("Edited scripts must retain nonempty native bodies.");
        }
        return (file with { Code = words.ToArray(), Scripts = pointers, End = end, Groups = file.Groups.Concat(plan.Actors.Additions.Select(actor => actor.Group)).ToArray() }).Write();
    }

    private static void AddAction(List<Word> words, List<BranchFixup> branches, Dictionary<string, int> labels, OwnedFieldScriptPatch owner, string package, FieldScriptAction action,
        IReadOnlyDictionary<(string Package, FieldScriptVariableScope Scope, string Name), int> bindingOperands, PreparedPlan plan, int scriptCount)
    {
        int forms = (action.Opcode is null ? 0 : 1) + (action.Read is null ? 0 : 1) + (action.Write is null ? 0 : 1) + (action.Text is null ? 0 : 1);
        if (forms > 1 || action.Opcode is null && (action.Parameter is not null || action.Target is not null || action.BranchHighByte is not null))
        {
            throw Problem(owner, "An action must be a label or use exactly one operation form.");
        }
        if (action.Call is not null)
        {
            AddCall(words, owner, package, action, plan.Actors);
            return;
        }
        if ((action.Read ?? action.Write) is FieldScriptVariableRef reference)
        {
            int operand = bindingOperands[(package, reference.Scope, reference.Name)];
            words.Add(new(action.Read is not null ? Opcode.PSHM_L : Opcode.POPM_L, operand));
            return;
        }
        if (action.Text is string key)
        {
            words.Add(new(Opcode.PSHN_L, plan.MessageIds[(package, key)]));
            return;
        }
        if (action.Opcode is null)
        {
            if (action.Label is null)
            {
                throw Problem(owner, "An action without an operation requires a label.");
            }
            return;
        }
        if (!Enum.TryParse(action.Opcode, false, out Opcode opcode) || !Enum.IsDefined(opcode) || opcode == Opcode.LBL || !opcode.ToString().Equals(action.Opcode, StringComparison.Ordinal))
        {
            throw Problem(owner, $"Unsupported authored opcode '{action.Opcode}'.");
        }
        if (opcode is Opcode.JMP or Opcode.JPF)
        {
            if (action.Target is not string target || action.Parameter is not null || action.BranchHighByte is < 0 or > 255)
            {
                throw Problem(owner, "Relative jumps require a symbolic target and an optional branch high byte.");
            }
            branches.Add(TryReadBaseline(target, out int baseline)
                ? new BranchFixup(words.Count, baseline, null, null, action.BranchHighByte)
                : new BranchFixup(words.Count, null, labels, target, action.BranchHighByte));
            words.Add(new(opcode, 0));
            return;
        }
        if (opcode == Opcode.GJMP)
        {
            if (action.Parameter is not null || action.BranchHighByte is not null || !TryReadBaseline(action.Target, out int pointer) || (uint)pointer >= scriptCount)
            {
                throw Problem(owner, "Global jumps require an @scriptPointer target.");
            }
            words.Add(new(opcode, pointer));
            return;
        }
        if (opcode is Opcode.REQ or Opcode.REQSW or Opcode.REQEW && (action.Parameter is not int raw || !plan.Actors.OriginalCalls.ContainsKey((raw, 0))))
        {
            throw Problem(owner, "Numeric requests must address an original object. Use a symbolic call for an authored actor.");
        }
        var word = new Word(opcode, action.Parameter);
        if (action.Target is not null || action.BranchHighByte is not null || IsPrivateOperand(word))
        {
            throw Problem(owner, "Only branches accept symbolic targets and private memory operands require a declared variable.");
        }
        _ = word.Encode();
        words.Add(word);
    }

    private static byte[] AppendMessages(byte[] source, IReadOnlyList<byte[]> messages, System.Text.Encoding encoding)
    {
        if (messages.Count == 0)
        {
            return source;
        }
        int tableSize = source.Length == 0 ? 0 : BinaryPrimitives.ReadInt32LittleEndian(source);
        int addedTableBytes = checked(messages.Count * sizeof(int));
        byte[] result = new byte[checked(source.Length + addedTableBytes + messages.Sum(message => message.Length))];
        for (int offset = 0; offset < tableSize; offset += sizeof(int))
        {
            int original = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(offset));
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(offset), checked(original + addedTableBytes));
        }
        source.AsSpan(tableSize).CopyTo(result.AsSpan(tableSize + addedTableBytes));
        int position = source.Length + addedTableBytes;
        for (int index = 0; index < messages.Count; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(tableSize + index * sizeof(int)), position);
            messages[index].CopyTo(result.AsSpan(position));
            position += messages[index].Length;
        }
        _ = MsdFile.Read(result, encoding);
        return result;
    }

    private static JsmFile ReadClassic(byte[] program)
    {
        JsmFile file = JsmFile.Read(program);
        if (!file.HasClassicOpcodeProfile)
        {
            throw new NotSupportedException("Field scripts require the Classic PC packed JSM instruction profile.");
        }
        return file;
    }

    private static InvalidDataException Problem(OwnedFieldScriptPatch owner, string details) => new($"{owner.PackageId}:{owner.RelativePath}: {details}");

    private static bool IsPrivateOperand(Word word) => word.Opcode is Opcode.PSHM_L or Opcode.POPM_L && word.Parameter is int operand && FieldScriptBindingTable.IsBindingOperand(operand);

    private static bool ValidLabel(string label) => label is { Length: > 0 and <= 80 } && label.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

    private static bool TryReadBaseline(string? target, out int value)
    {
        value = -1;
        return target is { Length: > 1 } && target[0] == '@' && int.TryParse(target.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static int? NoncanonicalHighByte(int parameter) => parameter == unchecked((short)parameter) ? null : (parameter >> 16) & 255;

    private static int ResolvePosition(int[] positions, int oldPosition) => (uint)oldPosition < positions.Length && positions[oldPosition] >= 0 ? positions[oldPosition] : throw new InvalidDataException($"Referenced original operation {oldPosition} is inside an edited span and no longer has a boundary.");

    private static string? CanonicalLocale(string? locale) => locale?.ToLowerInvariant() switch { "jp" => "ja", var value => value };

    private static string? FindLocale(IReadOnlyDictionary<string, string> entries, string locale) => entries.FirstOrDefault(pair => CanonicalLocale(pair.Key) == locale).Value;

    private static byte[] EncodeDialogueCarrier(System.Text.Encoding encoding, string text)
    {
        try
        {
            return encoding.GetBytes(text);
        }
        catch (FormatException)
        {
            // Fields with a restricted codepage still retain the original authored Unicode through their text overlay.
            var boundaries = System.Text.RegularExpressions.Regex.Matches(text, @"\{(?:Line|Next|End)\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            return encoding.GetBytes(string.Concat(boundaries.Select(boundary => boundary.Value)));
        }
    }

    private static string NormalizeMessage(string text)
    {
        string normalized = text.Replace("\r\n", "{Line}", StringComparison.Ordinal).Replace("\r", "{Line}", StringComparison.Ordinal).Replace("\n", "{Line}", StringComparison.Ordinal);
        int end = normalized.IndexOf("{End}", StringComparison.Ordinal);
        if (end >= 0 && end != normalized.Length - "{End}".Length)
        {
            throw new InvalidDataException("An authored message has text after its native end tag.");
        }
        return end < 0 ? normalized + "{End}" : normalized;
    }
}
