using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Memoria.FF8.Mods;

public sealed record JunctionHextSource(string Path, int StartLine, int EndLine)
{
    public override string ToString()
    {
        return StartLine == EndLine ? $"{Path}:{StartLine}" : $"{Path}:{StartLine}-{EndLine}";
    }
}

public sealed record JunctionHextProtection(uint Address, uint Length);
public sealed record JunctionHextContext(uint ImageBase, int AddressOrigin, IReadOnlyList<JunctionHextProtection> ProtectionRequests);
public sealed record JunctionHextWrite(uint Rva, int Length, JunctionHextSource Source)
{
    internal ImmutableArray<byte> Payload { get; init; }
    internal byte? SingleByteValue => Length == 1 && !Payload.IsDefaultOrEmpty ? Payload[0] : null;
    public ulong EndRva => (ulong)Rva + (uint)Length;
}

public sealed record JunctionHextDiagnostic(string Code, string Message, JunctionHextSource Source);
public sealed record JunctionHextSection(string Heading, IReadOnlyList<string> Descriptions, JunctionHextSource Source, string SourceDigest, string? WriteFingerprint, string? DirectiveFingerprint, JunctionHextContext Context, IReadOnlyList<JunctionHextWrite> Writes, bool IsValid);
public sealed record JunctionHextDocument(string SourcePath, string TargetProfile, long Length, string? SourceDigest, IReadOnlyList<JunctionHextSection> Sections, IReadOnlyList<JunctionHextDiagnostic> Diagnostics, bool IsComplete);

/// <summary>Reads bounded HEXT records for identity and overlap analysis.</summary>
public static class JunctionHext
{
    public const string ClassicEnglishNv = "ff8-classic-en-nv-reviewed";
    public const string WriteFingerprintFormat = "hext-rva-write-le-v1";
    public const string DirectiveFingerprintFormat = "hext-directive-le-v1";
    public const int MaximumFileBytes = 2 * 1024 * 1024;
    private const int MaximumLineBytes = 64 * 1024;
    private const int MaximumLines = 32 * 1024;
    private const int MaximumExpandedBytes = 2 * 1024 * 1024;
    private const int MaximumRetainedBytesPerWrite = 32 * 1024;
    private const int MaximumRetainedBytesPerFile = 128 * 1024;
    private const int MaximumWrites = 4096;
    private const int MaximumProtections = 64;

    public static JunctionHextDocument Read(Stream stream, string sourcePath, string targetProfile = ClassicEnglishNv, uint imageBase = 0x400000)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrEmpty(sourcePath);
        ArgumentException.ThrowIfNullOrEmpty(targetProfile);
        return new Parser(sourcePath, targetProfile, imageBase).Read(stream);
    }

    private sealed class Parser(string path, string targetProfile, uint imageBase)
    {
        private readonly List<JunctionHextSection> sections = [];
        private readonly List<JunctionHextDiagnostic> diagnostics = [];
        private readonly List<JunctionHextProtection> protections = [];
        private int origin;
        private bool originKnown = true;
        private bool protectionKnown = true;
        private bool multilineComment;
        private bool delayed;
        private bool complete = true;
        private int lineNumber;
        private int length;
        private int writeCount;
        private int expandedBytes;
        private int retainedBytes;

        public JunctionHextDocument Read(Stream stream)
        {
            using IncrementalHash fileHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using SectionBuilder section = new();
            section.Begin(1, "General", Context());
            using MemoryStream line = new();
            byte[] buffer = new byte[8192];
            bool reachedEnd = false;
            try
            {
                int count;
                while ((count = stream.Read(buffer, 0, Math.Min(buffer.Length, MaximumFileBytes - length + 1))) != 0)
                {
                    if (count > MaximumFileBytes - length)
                    {
                        lineNumber++;
                        throw new InvalidDataException($"HEXT source exceeds the {MaximumFileBytes}-byte limit.");
                    }
                    length += count;
                    fileHash.AppendData(buffer.AsSpan(0, count));
                    ReadOnlySpan<byte> remaining = buffer.AsSpan(0, count);
                    while (!remaining.IsEmpty)
                    {
                        int newline = remaining.IndexOf((byte)'\n');
                        int consumed = newline < 0 ? remaining.Length : newline + 1;
                        if (line.Length + consumed > MaximumLineBytes)
                        {
                            lineNumber++;
                            throw new InvalidDataException($"HEXT line exceeds the {MaximumLineBytes}-byte limit.");
                        }
                        line.Write(remaining[..consumed]);
                        remaining = remaining[consumed..];
                        if (newline >= 0)
                        {
                            ProcessLine(section, line.GetBuffer().AsSpan(0, (int)line.Length));
                            line.SetLength(0);
                        }
                    }
                }
                if (line.Length > 0)
                {
                    ProcessLine(section, line.GetBuffer().AsSpan(0, (int)line.Length));
                }
                reachedEnd = true;
                if (multilineComment)
                {
                    Fail(section, "junction-hext-syntax", "Unterminated HEXT block comment.");
                }
            }
            catch (InvalidDataException exception)
            {
                lineNumber = Math.Max(1, lineNumber);
                Fail(section, "junction-hext-limit", exception.Message);
            }
            Finish(section, lineNumber);
            string? digest = reachedEnd ? Hex(fileHash.GetHashAndReset()) : null;
            return new(path, targetProfile, length, digest, sections.AsReadOnly(), diagnostics.AsReadOnly(), complete);
        }

        private void ProcessLine(SectionBuilder section, ReadOnlySpan<byte> input)
        {
            lineNumber++;
            if (lineNumber > MaximumLines)
            {
                throw new InvalidDataException($"HEXT source exceeds the {MaximumLines}-line limit.");
            }
            ReadOnlySpan<byte> text = lineNumber == 1 && input.StartsWith("\uFEFF"u8) ? input[3..] : input;
            string token = Encoding.UTF8.GetString(text).Trim();
            bool startsBlock = token.StartsWith("{{", StringComparison.Ordinal);
            bool comment = multilineComment || startsBlock || (token.Length != 0 && token[0] is '#' or '{' or '.');
            if (comment)
            {
                bool newHeading = !multilineComment && (section.HasOperations || section.IsGeneral);
                string heading = token.Trim('#', '{', '}', '.', ' ', '\t').Trim();
                if (newHeading)
                {
                    Finish(section, lineNumber - 1);
                    section.Begin(lineNumber, heading, Context(), isGeneral: false);
                }
                else if (heading.Length > 0)
                {
                    section.Descriptions.Add(heading);
                }
                multilineComment = multilineComment ? !token.EndsWith("}}", StringComparison.Ordinal) : startsBlock;
            }
            section.SourceHash.AppendData(input);
            if (comment || token.Length == 0)
            {
                return;
            }
            int annotation = token.IndexOfAny(['#', '{']);
            if (annotation >= 0)
            {
                token = token[..annotation].TrimEnd();
            }
            section.HasOperations = true;
            if (token.StartsWith('!'))
            {
                delayed = true;
                Fail(section, "junction-hext-syntax", "Delayed HEXT checkpoints require a separate execution context.");
                return;
            }
            if (token.StartsWith("<<", StringComparison.Ordinal))
            {
                return;
            }
            if (token.Length > 0 && token[0] is '+' or '-')
            {
                if (!TryHex(token.AsSpan(1), out int offset))
                {
                    originKnown = false;
                    Fail(section, "junction-hext-syntax", "Invalid HEXT address-origin directive.");
                    return;
                }
                origin = token[0] == '-' ? -offset : offset;
                originKnown = true;
                section.AddDirective(1, unchecked((uint)origin), 0);
                return;
            }
            int assignment = token.IndexOf('=');
            if (assignment >= 0)
            {
                ParseWrite(section, token.AsSpan(0, assignment).Trim(), token.AsSpan(assignment + 1).Trim());
                return;
            }
            int colon = token.IndexOf(':');
            if (colon >= 0)
            {
                if (!TryAddress(token.AsSpan(0, colon).Trim(), out uint address) || !TryHex(token.AsSpan(colon + 1).Trim(), out int size) || size == 0 || (ulong)address + (uint)size > int.MaxValue + 1UL)
                {
                    protectionKnown = false;
                    Fail(section, "junction-hext-syntax", "Invalid or indeterminate HEXT protection range.");
                    return;
                }
                if (protections.Count == MaximumProtections)
                {
                    throw new InvalidDataException($"HEXT source exceeds the {MaximumProtections}-protection limit.");
                }
                protections.Add(new(address, (uint)size));
                section.AddDirective(2, address, (uint)size);
                return;
            }
            originKnown = false;
            protectionKnown = false;
            Fail(section, "junction-hext-syntax", "Unsupported HEXT operation.");
        }

        private void ParseWrite(SectionBuilder section, ReadOnlySpan<char> addressToken, ReadOnlySpan<char> data)
        {
            if (!TryAddress(addressToken, out uint address) || address < imageBase)
            {
                Fail(section, "junction-hext-syntax", "Invalid or indeterminate HEXT write address for this target.");
                return;
            }
            int fill = data.IndexOf(':');
            byte[] payload;
            if (fill >= 0)
            {
                if (!TryByte(data[..fill].Trim(), out byte value) || !TryCount(data[(fill + 1)..].Trim(), out int count) || count == 0)
                {
                    Fail(section, "junction-hext-syntax", "Invalid HEXT repeated-byte write.");
                    return;
                }
                CheckWriteBudget(count);
                payload = new byte[count];
                payload.AsSpan().Fill(value);
            }
            else
            {
                List<byte> bytes = [];
                foreach (string part in data.ToString().Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!TryByte(part, out byte value))
                    {
                        Fail(section, "junction-hext-syntax", "Invalid byte in HEXT write.");
                        return;
                    }
                    bytes.Add(value);
                }
                if (bytes.Count == 0)
                {
                    Fail(section, "junction-hext-syntax", "Empty HEXT write.");
                    return;
                }
                CheckWriteBudget(bytes.Count);
                payload = bytes.ToArray();
            }
            if ((ulong)address + (uint)payload.Length > int.MaxValue + 1UL)
            {
                Fail(section, "junction-hext-syntax", "HEXT write exceeds the target address space.");
                return;
            }
            uint rva = address - imageBase;
            Span<byte> record = stackalloc byte[8];
            BinaryPrimitives.WriteUInt32LittleEndian(record, rva);
            BinaryPrimitives.WriteUInt32LittleEndian(record[4..], (uint)payload.Length);
            section.WriteHash.AppendData(record);
            section.WriteHash.AppendData(payload);
            ImmutableArray<byte> retained = default;
            if (payload.Length <= MaximumRetainedBytesPerWrite && payload.Length <= MaximumRetainedBytesPerFile - retainedBytes)
            {
                retained = ImmutableCollectionsMarshal.AsImmutableArray(payload);
                retainedBytes += payload.Length;
            }
            section.Writes.Add(new(rva, payload.Length, new(path, lineNumber, lineNumber)) { Payload = retained });
            section.OperationCount++;
        }

        private void CheckWriteBudget(int count)
        {
            if (writeCount == MaximumWrites || count > MaximumExpandedBytes - expandedBytes)
            {
                throw new InvalidDataException($"HEXT source exceeds the {MaximumWrites}-write or {MaximumExpandedBytes}-expanded-byte limit.");
            }
            writeCount++;
            expandedBytes += count;
        }

        private bool TryAddress(ReadOnlySpan<char> token, out uint address)
        {
            address = 0;
            if (!originKnown || delayed)
            {
                return false;
            }
            int adjustment = token.IndexOfAny('+', '-');
            long effective;
            if (adjustment >= 0)
            {
                if (!TryHex(token[..adjustment].Trim(), out int start) || !TryHex(token[(adjustment + 1)..].Trim(), out int offset))
                {
                    return false;
                }
                effective = (long)start + (token[adjustment] == '+' ? offset : -offset);
            }
            else
            {
                if (!TryHex(token, out int start))
                {
                    return false;
                }
                effective = start;
            }
            effective += origin;
            if (effective is < 0 or > int.MaxValue)
            {
                return false;
            }
            address = (uint)effective;
            return true;
        }

        private JunctionHextContext Context()
        {
            return new(imageBase, origin, Array.AsReadOnly(protections.ToArray()));
        }

        private void Fail(SectionBuilder section, string code, string message)
        {
            section.IsValid = false;
            complete = false;
            diagnostics.Add(new(code, message, new(path, lineNumber, lineNumber)));
        }

        private void Finish(SectionBuilder section, int endLine)
        {
            string raw = Hex(section.SourceHash.GetHashAndReset());
            string writes = Hex(section.WriteHash.GetHashAndReset());
            string directives = Hex(section.DirectiveHash.GetHashAndReset());
            if (section.HasOperations)
            {
                sections.Add(new(section.Heading, Array.AsReadOnly(section.Descriptions.ToArray()), new(path, section.StartLine, endLine), raw,
                    section.Writes.Count == 0 ? null : writes, section.DirectiveCount == 0 ? null : directives, section.Context,
                    Array.AsReadOnly(section.Writes.ToArray()), section.IsValid && protectionKnown && originKnown && !delayed));
            }
        }
    }

    private sealed class SectionBuilder : IDisposable
    {
        public IncrementalHash SourceHash { get; } = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public IncrementalHash WriteHash { get; } = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public IncrementalHash DirectiveHash { get; } = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public List<string> Descriptions { get; } = [];
        public List<JunctionHextWrite> Writes { get; } = [];
        public string Heading { get; private set; } = "General";
        public int StartLine { get; private set; }
        public JunctionHextContext Context { get; private set; } = null!;
        public int DirectiveCount { get; private set; }
        public int OperationCount { get; set; }
        public bool IsGeneral { get; private set; }
        public bool HasOperations { get; set; }
        public bool IsValid { get; set; }

        public void Begin(int startLine, string heading, JunctionHextContext context, bool isGeneral = true)
        {
            StartLine = startLine;
            Heading = heading;
            Context = context;
            IsGeneral = isGeneral;
            HasOperations = false;
            IsValid = true;
            DirectiveCount = 0;
            OperationCount = 0;
            Descriptions.Clear();
            Writes.Clear();
        }

        public void AddDirective(byte opcode, uint firstOperand, uint secondOperand)
        {
            Span<byte> record = stackalloc byte[13];
            record[0] = opcode;
            BinaryPrimitives.WriteInt32LittleEndian(record[1..], OperationCount);
            BinaryPrimitives.WriteUInt32LittleEndian(record[5..], firstOperand);
            BinaryPrimitives.WriteUInt32LittleEndian(record[9..], secondOperand);
            DirectiveHash.AppendData(record);
            OperationCount++;
            DirectiveCount++;
        }

        public void Dispose()
        {
            SourceHash.Dispose();
            WriteHash.Dispose();
            DirectiveHash.Dispose();
        }
    }

    private static bool TryHex(ReadOnlySpan<char> token, out int value)
    {
        if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            token = token[2..];
        }
        return int.TryParse(token, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value) && value >= 0;
    }

    private static bool TryByte(ReadOnlySpan<char> token, out byte value)
    {
        if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            token = token[2..];
        }
        return byte.TryParse(token, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryCount(ReadOnlySpan<char> token, out int value)
    {
        if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return TryHex(token, out value);
        }
        if (token.Length > 1 && token[0] == '0')
        {
            value = 0;
            foreach (char digit in token)
            {
                if (digit is < '0' or > '7' || value > (int.MaxValue - (digit - '0')) / 8)
                {
                    return false;
                }
                value = value * 8 + digit - '0';
            }
            return true;
        }
        return int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static string Hex(byte[] digest)
    {
        return Convert.ToHexStringLower(digest);
    }
}
