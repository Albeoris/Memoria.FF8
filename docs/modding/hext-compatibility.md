# HEXT compatibility discovery

Junction discovery reads the selected manifest folders first. It treats `hext/ff8/en_nv/*.hext` and `hext/ff8/en_nv/*.txt` leaves as Classic English NV source records. Native compatibility can target either engine edition. A companion binds to the audited executable identity and selected source profile before mounting typed native rules. HEXT remains read-only throughout discovery and preparation.

## Sections and address records

- The preamble starts in General. A full-line comment after operations begins another section. Following comment lines describe the same section until another operation occurs. Blank lines and inline annotations do not create sections. Repeated headings remain separate occurrences. Comment-only headings contribute no match.
- Full-line comments begin with `#`, `{` or `.`. A line beginning `{{` starts a block. A subsequent line ending `}}` closes the block. The recognizer accepts a UTF-8 BOM, LF and CRLF. Trailing `#` and `{` annotations are display-only.
- Each file starts with address origin zero. A leading `+hex` or `-hex` sets the signed origin for later addresses. Addresses accept a single hexadecimal offset addition or subtraction. The recognizer adds the current origin and checks the resulting address before subtracting the profile image base. The Classic English NV profile uses image base `0x400000`.
- `address = byte byte ...` records a byte write. Spaces, tabs and commas separate hexadecimal byte values. Within an assignment, `byte:count` describes a repeated byte, with count in decimal, leading-zero octal or `0x` hexadecimal. This syntax describes an interval for compatibility analysis. FFNx builds can differ in their handling of colon lines, so review the target dialect before approving a match.
- A standalone `address:length` line records a protection request whose length is hexadecimal. Protection requests contribute to inherited context and confer no permissions. The origin and accumulated protection requests remain in scope across sections.
- Dynamic pointer addresses and delayed checkpoints produce source diagnostics. When an unknown write range prevents a complete sweep, recognition for that target profile is disabled. Normal Junction resource discovery can still report and supply ordinary resources.

The source parser bounds expanded inputs and output intervals. A repeated-byte record counts as one half-open interval with the entire expanded span. The conflict scan includes every selected write interval, including General, sections absent from the compatibility catalog, and other active Junction packages with the same target profile. Every overlapping owner pair receives the range and source locations. Both complete sections become unavailable for matching. Distinct target profiles and mutually exclusive folder choices are analyzed independently.

## Canonical fingerprints

For `hext-rva-write-le-v1`, concatenate each record in source order. Encode the normalized RVA as an unsigned 32-bit little-endian integer, the payload length as an unsigned 32-bit little-endian integer, and the decoded payload as bytes. The fingerprint is lowercase SHA-256. A section without writes has no write fingerprint. Record boundaries, addresses and order are significant. Exact file and section source digests also remain available for auditing.

The directive fingerprint uses `hext-directive-le-v1`. Each directive contributes a one-byte opcode, a 32-bit zero-based position among writes and directives in its section, and two 32-bit operands. Encode the position and operands little endian. Opcode 1 sets the signed address origin as a two's-complement operand followed by zero. Opcode 2 records a protection request with its effective absolute address and length. Hash the concatenated directive records using SHA-256. A section without directives has no directive fingerprint. A match also carries the profile's image base and the origin and protection requests inherited at the start of the section.

## Reviewed Draw point data

A `native-draw-point-data-v1` decoder names a matched `section` and the complete source file’s `documentSha256`. The section anchors the exact document to the selected Junction package. The decoder requires all 256 point entries and the 20 stock world selector bytes on Classic English. It accepts a zero spell operand for unused points and fails the whole feature on missing, duplicate, conflicting or foreign writes.

The decoded table participates in native Draw point load order. Higher-priority edits still win at each point. The companion contains the source fingerprint and decoder declaration, and discovery constructs definitions from the installed parent file.

## Profile admission

A verified companion can admit Classic English Junction archives through the `junction-profile-admission-v1` capability. The official release and its verified compatibility manifest both declare the same `profileAdmission`. The engine checks the parent ID, version, edition, language and target profile. Disabled parents stay disabled.

Use an inclusive minimum such as `[1.1,)` for the parent version range. Add an inclusive maximum only for a known incompatibility. Junction release numbers use decimal ordering. The original form of admission with `parentArchiveSha256` remains bound to one exact version and the SHA-256 of the inner `.iroj`, independent of the download wrapper.

To support repackaged or updated archives, declare `junction-source-profiles-v1` and use `profileAdmission.sourceProfiles` instead of an archive digest. Each profile has an `id`, a set of complete selected HEXT file digests in `hextSha256`, a map from lowercase DLL paths to digests in `librarySha256` and its own `substitutedRequirements`. The selected HEXT set must match exactly one profile. New, changed, duplicated or missing documents cannot qualify by version alone. The engine retrieves these releases from `compatibility-v2.json`. A cached original index remains usable offline.

Use a feature’s `profiles` list to limit it to specific profiles. Omitting it shares the feature across all profiles. Every selected profile must pin the decoded bytes of each DLL the feature lists in `sourceLibraries`. A missing or changed library prevents that feature from activating. Other features still check their own inputs, including any selected resource digests. The installer validates the mounts of each profile together so two mutually exclusive profiles can supply different versions of the same table.

Discovery can inventory an archive with declared native libraries and selected unsupported FFNx settings while its resources are blocked. The launcher can acquire a published companion in that state. Library paths are kept as compatibility notices, and their bytes never enter the resource catalog. A feature with an empty `requiresAll` relies on the admitted profile and any declared library or resource checks. Features with section requirements still match against the selected HEXT and overlap analysis.

For an IROJ that already requires profile admission, discovery excludes an undeclared DLL only if it belongs to an explicitly inactive `ModFolder`, has no active mapping and is outside HEXT paths. It cannot satisfy a companion's source library requirements. Selecting that folder or an overlapping parent makes the undeclared DLL an import error. This exception does not apply to unpacked packages, ordinary replacement archives or other executable content.

The `substitutedRequirements` list names prerequisite GUIDs declared by this parent. A verified companion can take the place of those prerequisites for this parent only. Disable an active original prerequisite that the companion replaces before enabling the parent. Other hard requirements, conflicts, settings and load-order constraints still apply. The adapter does not publish virtual Junction packages for its replacements. Compatibility details identify options or directives that remain unsupported.

An admitted companion can declare `junction-source-attribution-v1` and add a `sourceAttributions` array to its compatibility manifest. Each entry has a `source` and a list of `requiresFeatures` defined in the same manifest. A source may be a `LoadLibrary ` declaration followed by a lowercase package path, `FFNx ff8_fps_limiter=2`, or `FFNx use_external_sfx=true`. The catalog attributes a selected source only while every listed feature is effective. If a feature becomes unavailable or is switched off, the catalog lists the inactive feature IDs under the source. These declarations describe coverage of the exact admitted profile. They do not execute libraries or apply FFNx settings globally.
