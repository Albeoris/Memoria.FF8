# Native field scripts

Memoria field-script packages make incremental edits to the field programs supplied by a Classic PC installation. The Field Editor can export the current program as EvilForest C# for inspection. Its source compiler translates the supported field authoring language into native operations, including labels, jumps, requests and waits. A saved source edit is linked against the selected baseline and checked against the compiled program before the editor writes the guarded changes. Distribute the package JSON and your authored text.

## Package and profile

Create an ordinary native package with a stable lowercase ID in `mod.json`. Store each edit document at `field-scripts/<fieldName>.json`. Its `fieldId` and `fieldName` must select the same installed field. `schemaVersion` is `1`. A document can also store declarations and dialogue before any edit uses them.

Use `baseProgramSha256` to guard an exact base program. When original programs vary by language, use `variants` instead of top-level edits. Each variant contains `edits` and either `programSha256` or `programSha256s`. Exactly one variant must match the installed program. Optional `languages` limits the resource profiles at document or variant level. The native resource languages are `en`, `fr`, `de`, `es`, `it`, and `ja`. `jp` aliases `ja`. Resource profile and active text localization are selected independently.

## Addresses and actions

Each edit selects a zero-based native `scriptPointer` ordinal and a zero-based operation index in the original shared program. The index must be inside the selected script after its entry label. `expect` is the exact unsigned 32-bit instruction sequence being replaced. An insertion uses an empty `expect` and an `anchor` holding the original instruction at the insertion point. Preserve the final native return for each script.

An action can emit a native `opcode` and its optional encoded integer `parameter`. Supply stack operands as preceding actions. A `label` names a boundary within this package's field program. `JMP` and `JPF` take a label or `@<original operation>` as their `target`. A `GJMP` target uses `@<original script pointer>`. The compiler relocates shared jumps and pointer entries. A new target can use a label attached to an action or a label-only action. Prefix, return and request semantics are those of the native scheduler.

The following document shows insertion of a wait before the selected original return. Its IDs and guard describe a minimal synthetic example.

~~~json
{
  "schemaVersion": 1,
  "fieldId": 226,
  "fieldName": "bgroad_3",
  "edits": [
    {
      "scriptPointer": 3,
      "operation": 22,
      "anchor": 100663304,
      "actions": [
        { "opcode": "PSHN_L", "parameter": 12 },
        { "opcode": "WAIT" }
      ]
    }
  ]
}
~~~

Edits from different packages can compose on disjoint original spans. Overlapping spans, incorrect original words, missing branch targets and unsupported field programs reject the preparation candidate. The Mods screen identifies the package and document. Enabled resource changes are prepared together, and an acquired field stays on its current generation until the game can reload at a supported boundary.

## Variables and dialogue

A declaration in `variables` supplies `name`, `scope` and optional integer `initial`. The two scopes are `global` and `field`. A global belongs to a stable package ID, can be declared with the same default in multiple field documents, and persists with Memoria saves. Field variables belong to one allocation and return to their defaults on fresh entry. Resuming the same allocation restores their values. These names use storage separate from the game's native event bytes.

A `read` action pushes the named integer onto the script stack. A `write` action consumes one resolved integer. Both actions contain `scope` and `name`, which must match a declaration. You can compare the value using `CAL` or feed it directly to a conditional jump.

~~~json
[
  { "read": { "scope": "global", "name": "progress" } },
  { "opcode": "JPF", "target": "start" },
  { "opcode": "PSHN_L", "parameter": 1 },
  { "write": { "scope": "field", "name": "ready" } }
]
~~~

`dialogue` maps each authored key to text by language. Use the native `{Line}` tag to start a new source row and `{End}` to terminate a message. The compiler appends the messages referenced through `text` actions and leaves the original message IDs intact. A `text` action pushes the appended message ID. The native resource language supplies the base text and is also the fallback when the active localization has no translation for that key. The prepared field preserves the exact authored Unicode string when the active translation or the selected native character table differs.

An `AASK` prompt consumes window, message, first row, last row, initial row, cancel row, X and Y in that stack order. Choice row numbers are zero-based source rows. An opening line followed by two answers uses rows 1 and 2, and the script reads results 0 and 1 from result slot 0. Use a distinct authored key for each reply. In the field interface, Cancel highlights the configured cancel row and Confirm selects it.

## Saves and testing

A continuation records the effective program identity and, for named variables, its binding identity. Resume with the same executable program and bindings. Older saves without a named state store begin with the declared defaults when entering a patched field. Legacy game-format saves have no storage for the package's named globals. Use Memoria saves to retain the package's progress.

Test edited paths and unchanged paths from the normal mod list. A compiler check establishes program linkage, operand shape and validity of static message references. Field movement, time-dependent actor requests and battle outcomes still need the corresponding installed field and runtime. See [field presentation mods](field-mods.md) for conditional models and movement projection and [file replacements](file-replacements.md) for resource generation boundaries.


### Script-only field actors

Set `scriptOnly` to `true` for an actor that listens for input or maintains field logic without a model. Omit `model`, `placement`, and `visibility`. Its initialization and update handlers use the usual native scheduler. Named requests, actor ownership and save identities use the same package and actor names as other authored actors.
