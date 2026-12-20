using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace EvilForest.FF8;

internal sealed class CSharpFieldReader
{
    private static readonly IReadOnlyDictionary<string, MethodInfo> Methods = typeof(FieldWriter)
        .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
        .Where(method => method.Name != nameof(FieldWriter.Build))
        .ToDictionary(method => method.Name, StringComparer.Ordinal);

    private readonly FieldWriter _field = new();
    private List<FieldSourceLocation>? _locations;
    private readonly Dictionary<string, Group> _groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MethodDeclarationSyntax> _helpers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _usedHelpers = new(StringComparer.Ordinal);
    private Dictionary<string, Group>? _helperGroups;
    private readonly string _receiver;

    private CSharpFieldReader(string receiver)
    {
        _receiver = receiver;
    }

    public static byte[] Compile(string source, List<FieldSourceLocation>? locations = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12)).GetCompilationUnitRoot();
        Diagnostic? error = root.GetDiagnostics().FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        if (error is not null)
        {
            throw new InvalidDataException(error.ToString());
        }
        if (root.ContainsDirectives || root.AttributeLists.Count != 0 || root.Externs.Count != 0
            || root.Usings.Count != 2 || !MatchesUsing(root.Usings[0], "EvilForest.FF8", false)
            || !MatchesUsing(root.Usings[1], "EvilForest.FF8.Values", true)
            || root.Members is not [ClassDeclarationSyntax declaration] || declaration.AttributeLists.Count != 0 || declaration.TypeParameterList is not null
            || declaration.BaseList is not null || !HasModifiers(new SyntaxTokenList(declaration.Modifiers.Where(token => !token.IsKind(SyntaxKind.PartialKeyword))), SyntaxKind.PublicKeyword))
        {
            throw Error(root, "Expected the generated C# field class and its public static void Define(FieldWriter field) declaration.");
        }
        MethodDeclarationSyntax[] entries = declaration.Members.OfType<MethodDeclarationSyntax>().Where(member => member.Identifier.ValueText == "Define").ToArray();
        if (entries is not [MethodDeclarationSyntax method] || method.AttributeLists.Count != 0
            || !HasModifiers(method.Modifiers, SyntaxKind.PublicKeyword) || method.ReturnType.ToString() != "void" || method.Identifier.ValueText != "Define"
            || method.TypeParameterList is not null || method.Body is null || method.ParameterList.Parameters is not [ParameterSyntax parameter]
            || parameter.Type?.ToString() != "FieldWriter" || parameter.Modifiers.Count != 0 || parameter.AttributeLists.Count != 0 || parameter.Default is not null)
        {
            throw Error(root, "Expected the generated C# field class and its public static void Define(FieldWriter field) declaration.");
        }

        var compiler = new CSharpFieldReader(parameter.Identifier.ValueText) { _locations = locations };
        foreach (MemberDeclarationSyntax member in declaration.Members.Where(member => member != method))
        {
            compiler.RegisterHelper(member);
        }
        compiler.Run(method.Body, true);
        if (compiler._usedHelpers.Count != compiler._helpers.Count)
        {
            string unused = compiler._helpers.Keys.First(name => !compiler._usedHelpers.Contains(name));
            throw Error(compiler._helpers[unused], $"Cutscene helper '{unused}' has no native placement.");
        }
        return compiler._field.Build();
    }

    private static bool HasModifiers(SyntaxTokenList modifiers, SyntaxKind visibility)
    {
        return modifiers.Count == 2 && modifiers.Any(visibility) && modifiers.Any(SyntaxKind.StaticKeyword);
    }

    private static bool MatchesUsing(UsingDirectiveSyntax directive, string name, bool isStatic)
    {
        return directive.Alias is null && directive.Name is { } actual && directive.GlobalKeyword.RawKind == 0
            && directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) == isStatic
            && string.Concat(actual.DescendantTokens().Select(token => token.ValueText)) == name;
    }

    private void RegisterHelper(MemberDeclarationSyntax member)
    {
        if (member is not MethodDeclarationSyntax method || method.AttributeLists.Count != 0 || !HasModifiers(method.Modifiers, SyntaxKind.PrivateKeyword)
            || method.ReturnType.ToString() != "void" || !method.Identifier.ValueText.StartsWith("Cutscene_", StringComparison.Ordinal)
            || method.TypeParameterList is not null || method.Body is null || method.ParameterList.Parameters.Count == 0)
        {
            throw Error(member, "Expected a private static Cutscene_* method with a command body.");
        }
        SeparatedSyntaxList<ParameterSyntax> parameters = method.ParameterList.Parameters;
        if (parameters[0].Type?.ToString() != "FieldWriter" || parameters[0].Identifier.ValueText != _receiver
            || parameters.Skip(1).Any(parameter => parameter.Type?.ToString() != "Group")
            || parameters.Select(parameter => parameter.Identifier.ValueText).Distinct(StringComparer.Ordinal).Count() != parameters.Count
            || parameters.Any(parameter => parameter.Modifiers.Count != 0 || parameter.AttributeLists.Count != 0 || parameter.Default is not null)
            || !_helpers.TryAdd(method.Identifier.ValueText, method))
        {
            throw Error(member, "A cutscene helper must be unique and take the field writer followed by its named group arguments.");
        }
    }

    private void RunHelper(InvocationExpressionSyntax invocation)
    {
        if (_helperGroups is not null || invocation.Expression is not IdentifierNameSyntax identifier
            || !_helpers.TryGetValue(identifier.Identifier.ValueText, out MethodDeclarationSyntax? helper) || !_usedHelpers.Add(identifier.Identifier.ValueText))
        {
            throw Error(invocation, "A cutscene helper must have exactly one native placement.");
        }
        SeparatedSyntaxList<ArgumentSyntax> arguments = invocation.ArgumentList.Arguments;
        SeparatedSyntaxList<ParameterSyntax> parameters = helper.ParameterList.Parameters;
        if (arguments.Count != parameters.Count || arguments[0].RefKindKeyword.RawKind != 0 || arguments[0].NameColon is not null
            || arguments[0].Expression is not IdentifierNameSyntax writer || writer.Identifier.ValueText != _receiver)
        {
            throw Error(invocation, "Pass the live field writer followed by the helper's group arguments.");
        }
        var boundGroups = new Dictionary<string, Group>(StringComparer.Ordinal);
        for (int index = 1; index < arguments.Count; index++)
        {
            string name = parameters[index].Identifier.ValueText;
            boundGroups.Add(name, (Group)ReadArgument(arguments[index], name, typeof(Group))!);
        }
        _helperGroups = boundGroups;
        Run(helper.Body!, false);
        _helperGroups = null;
    }

    private void Run(BlockSyntax block, bool topLevel)
    {
        foreach (StatementSyntax statement in block.Statements)
        {
            if (topLevel && statement is LocalDeclarationStatementSyntax local
                && local.Modifiers.Count == 0 && local.UsingKeyword.IsKind(SyntaxKind.None) && local.AwaitKeyword.IsKind(SyntaxKind.None)
                && local.Declaration.Type.ToString() is "var" or "Group"
                && local.Declaration.Variables is [VariableDeclaratorSyntax variable]
                && variable.Initializer?.Value is InvocationExpressionSyntax groupDeclaration
                && groupDeclaration.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: nameof(FieldWriter.Group) })
            {
                string groupName = variable.Identifier.ValueText;
                if (groupName == _receiver || _groups.ContainsKey(groupName))
                {
                    throw Error(statement, $"Duplicate JSM group variable '{groupName}'.");
                }
                _groups.Add(groupName, (Group)Call(groupDeclaration, true)!);
            }
            else if (statement is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax operation })
            {
                int first = _field.OperationCount;
                Call(operation, topLevel);
                // Inner commands are recorded before their enclosing script or cutscene.
                _locations?.Add(new(statement.SpanStart, statement.Span.End, first, _field.OperationCount));
            }
            else
            {
                throw Error(statement, "Expected a field command or a top-level group declaration.");
            }
        }
    }

    private object? Call(InvocationExpressionSyntax operation, bool topLevel)
    {
        if (operation.Expression is not MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax receiver, Name: IdentifierNameSyntax member }
            || receiver.Identifier.ValueText != _receiver || !Methods.TryGetValue(member.Identifier.ValueText, out MethodInfo? method))
        {
            throw Error(operation, "Expected a recognized FieldWriter command.");
        }
        string name = method.Name;
        if (!topLevel && name is nameof(FieldWriter.Group) or nameof(FieldWriter.Layout) or nameof(FieldWriter.Script) or nameof(FieldWriter.RawScript) or nameof(FieldWriter.End))
        {
            throw Error(operation, $"{name} must appear in Define outside a script body.");
        }

        ParameterInfo[] parameters = method.GetParameters();
        var values = new object?[parameters.Length];
        int nextArgument = 0;
        SeparatedSyntaxList<ArgumentSyntax> arguments = operation.ArgumentList.Arguments;
        for (int index = 0; index < parameters.Length; index++)
        {
            ParameterInfo parameter = parameters[index];
            if (parameter.ParameterType == typeof(Value[]))
            {
                values[index] = arguments.Skip(nextArgument).Select(argument => ReadArgument(argument, null, typeof(Value))).Cast<Value>().ToArray();
                nextArgument = arguments.Count;
            }
            else if (nextArgument < arguments.Count && (arguments[nextArgument].NameColon is null || arguments[nextArgument].NameColon!.Name.Identifier.ValueText == parameter.Name))
            {
                values[index] = ReadArgument(arguments[nextArgument++], parameter.Name, parameter.ParameterType);
            }
            else if (parameter.IsOptional)
            {
                values[index] = parameter.DefaultValue;
            }
            else
            {
                throw Error(operation, $"Expected parameter '{parameter.Name}' in declaration order for {name}.");
            }
        }
        if (nextArgument != arguments.Count)
        {
            throw Error(operation, $"Unexpected or reordered parameter for {name}.");
        }
        try
        {
            return method.Invoke(_field, values);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is InvalidDataException inner)
        {
            throw Error(operation, inner.Message);
        }
    }

    private object? ReadArgument(ArgumentSyntax argument, string? name, Type type)
    {
        if (argument.RefKindKeyword.RawKind != 0 || argument.NameColon is { } named && named.Name.Identifier.ValueText != name)
        {
            throw Error(argument, "Expected a positional argument or its declared parameter name.");
        }
        ExpressionSyntax value = argument.Expression;
        if (type == typeof(Value))
        {
            return ReadValue(value);
        }
        if (type == typeof(int?))
        {
            return value.IsKind(SyntaxKind.NullLiteralExpression) ? null : Integer(value);
        }
        if (type == typeof(int))
        {
            return Integer(value);
        }
        if (type.IsEnum)
        {
            return ReadEnum(type, value);
        }
        if (type == typeof(string) && value is LiteralExpressionSyntax text && text.IsKind(SyntaxKind.StringLiteralExpression))
        {
            return text.Token.ValueText;
        }
        if (type == typeof(bool) && value is LiteralExpressionSyntax literal && literal.Token.Value is bool flag)
        {
            return flag;
        }
        if (type == typeof(Group) && value is IdentifierNameSyntax groupName && (_helperGroups ?? _groups).TryGetValue(groupName.Identifier.ValueText, out Group group))
        {
            return group;
        }
        if (type == typeof(Action) && value is ParenthesizedLambdaExpressionSyntax lambda && lambda.Modifiers.Count == 0
            && lambda.ParameterList.Parameters.Count == 0 && lambda.ReturnType is null && lambda.AttributeLists.Count == 0)
        {
            if (lambda.Block is not null)
            {
                return (Action)(() => Run(lambda.Block, false));
            }
            if (name == "score" && lambda.ExpressionBody is InvocationExpressionSyntax helper)
            {
                return (Action)(() => RunHelper(helper));
            }
        }
        throw Error(value, $"Expected a JSM {type.Name} argument.");
    }

    private static object ReadEnum(Type type, ExpressionSyntax value)
    {
        if (value is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax enumeration, Name: IdentifierNameSyntax member }
            && enumeration.Identifier.ValueText == type.Name && Enum.TryParse(type, member.Identifier.ValueText, false, out object? result))
        {
            return result!;
        }
        if ((type == typeof(Opcode) || type == typeof(ArchiveOpcode)) && value is CastExpressionSyntax cast && cast.Type.ToString() == type.Name)
        {
            return Enum.ToObject(type, Integer(cast.Expression));
        }
        throw Error(value, $"Expected a member of {type.Name}.");
    }

    private Value ReadValue(ExpressionSyntax expression)
    {
        if (expression is ParenthesizedExpressionSyntax parentheses)
        {
            return ReadValue(parentheses.Expression);
        }
        if (expression is InvocationExpressionSyntax { Expression: IdentifierNameSyntax method } call)
        {
            SeparatedSyntaxList<ArgumentSyntax> arguments = call.ArgumentList.Arguments;
            string name = method.Identifier.ValueText;
            if (name == nameof(Values.Read) && arguments.Count == 2)
            {
                return Values.Read((Storage)ReadArgument(arguments[0], "storage", typeof(Storage))!, (int)ReadArgument(arguments[1], "address", typeof(int))!);
            }
            if (name == nameof(Values.ReadActor) && arguments.Count == 1)
            {
                return Values.ReadActor((int)ReadArgument(arguments[0], "actor", typeof(int))!);
            }
            int calculation = Operations.CalculationId(name);
            if (calculation >= 0 && arguments.Count == Operations.CalculationArity(calculation))
            {
                string[] names = arguments.Count == 1 ? ["value"] : ["left", "right"];
                return Values.Calculate(calculation, arguments.Select((argument, index) => (Value)ReadArgument(argument, names[index], typeof(Value))!).ToArray());
            }
            throw Error(expression, "Expected a JSM value, memory read or calculation.");
        }
        return Integer(expression);
    }

    private static int Integer(ExpressionSyntax expression)
    {
        if (expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.NumericLiteralExpression) && literal.Token.Value is int number)
        {
            return number;
        }
        if (expression is PrefixUnaryExpressionSyntax unary && unary.IsKind(SyntaxKind.UnaryMinusExpression) && unary.Operand is LiteralExpressionSyntax { Token.Value: int positive })
        {
            return -positive;
        }
        throw Error(expression, "Expected a signed integer literal.");
    }

    private static InvalidDataException Error(SyntaxNode node, string message)
    {
        FileLinePositionSpan location = node.GetLocation().GetLineSpan();
        return new InvalidDataException($"Line {location.StartLinePosition.Line + 1}, column {location.StartLinePosition.Character + 1}. {message}");
    }
}
