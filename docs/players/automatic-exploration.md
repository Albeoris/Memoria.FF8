# Automatic exploration

[Documentation](../README.md) / Players

Automatic exploration is an experimental diagnostic mode. It can stop at unsupported engine behavior and does not establish complete game coverage.

## Start a run

Open Debug Room (F2) → Automatic play → Start a new game, or run the engine without a window:

```powershell
dotnet run --project src/Memoria.FF8.App -c Release -- --auto-play --game-dir "$env:MEMORIA_FF8_GAME_DIR" --output ./autoplay-runs
```

The same controller runs both modes. New Game runs start with native cold-process random seed 1 and use automatic battle victories. A loaded standalone retains its random state and combat settings. The controller skips movie presentation while executing movie callbacks, confirms dialogue immediately and teleports the controlled player between discovered event coordinates. Scripted movement retains its normal engine owner. The controller runs independently until an error, an exhausted frontier or the ending. Pause, resume, stop and failure replay are available in Debug Room. A stop requested during battle finishes the current encounter and saves on return before exploration continues. `--max-steps <count>` stops a headless run at the requested step. A step limit or failure reached during battle reports the last durable checkpoint for resuming.

## Exploration policy

To start fresh exploration coverage from an existing standalone game snapshot, add `--state ./saves/session.json`. The loaded game state and combat settings are preserved. This starts a separate run without replaying New Game. Use `--resume` when continuing existing exploration coverage; it cannot be combined with `--state`.

In strategic combat, each character can use each spell, item and Guardian Force once per battle. A spell uses the same allowance whether cast from stock, through Draw Cast or through a single-cast Slots roll. Draw Stock and Guardian Force acquisition remain available through Draw. Each new battle starts a fresh allowance, including repeat battles against the same formation.

Autoplay gives priority to removing Petrify, Stop and an active gradual Petrify countdown. A legal remedy that can remove the active condition can be used again as needed. Items and stocked spells still consume their normal stock. The emergency use leaves the character's ordinary allowance available.

Whenever the whole party is knocked out in strategic combat, Phoenix automatically revives the party with Rebirth Flame. This applies to every full knockout in the same battle, independent of each character's voluntary Guardian Force allowance. A party incapacitated by statuses such as Petrify without a full knockout can still lose.

When a field menu is available, strategic autoplay can spend stocked recovery items on critically wounded party members and transfer a recovery spell from a reserve member's stock to an active Magic user who lacks it. In combat it can use Draw Cast to heal when the enemy offers a suitable spell. Scan and eligible Guardian Force acquisition remain priorities. A lone fighter taking damage stops repeating successful Draw Stock selections and can spend those turns on survival or offense.

Remote refreshes remember actual inspections, and the selected destination survives intermediate transitions and saved runs. New messages or coverage records do not restart the survey. New interaction paths can reopen rooms whose native predicate inputs changed; replaying an authenticated travel path retains inspections while story, party and dream state are known and unchanged. Field initialization establishes the next baseline before ordinary callbacks, and real changes to story or party still reopen exploration. This finite traversal does not enumerate every combination of persistent flags or random outcomes. Survey records affect priority and give no event or dialogue completion credit.

Field candidates come from active actors, lines, areas and native gateways. Both the destination and its approach must lie in the controlled player's connected, unlocked walkmesh component. Native scripted ladders and other authored transitions connect separate components; teleportation never bypasses them. Native interaction, party and dialogue conditions still determine what can actually execute. Unavailable branches are not forced or marked completed. World entrances come from the connected land component and the original entrance predicates. A deterministic graph explores reachable nonstory frontiers before story-changing events and remembers completed events. Potential story writes set exploration priority; observed story changes separately determine whether a completed transition can be reused, only while its recorded conditions still match. Script analysis follows bounded ordinary and party requests. Explicit opening-region priorities finish known Garden frontiers before Balamb, then Fire Cavern; entrance prerequisites retain the qualification scene and timer setup that teleportation could bypass. Within a phase, known interactions precede equally ordered exits. Dynamic script behavior and unsupported world owners can still stop exploration. This experimental mode does not yet establish complete coverage of the game or every conditional event.

## Event and choice state

Each event also remembers consumed entry and exit conditions independently of the location graph. Naturally changed party members or supported persistent script flags can reopen a previously attempted event. Passive inspection does not execute scripts or invent missing values. Consumed exit conditions suppress self-repetition and do not establish executed branch coverage.

When actual field initialization proves that no player body exists and no remaining native owner can restore control, the controller can reload its authentic pre-event save and defer that particular entrance approach. This requires complete, stable source and destination predicates and an attempt without choices. The unavailable attempt receives no completion credit; changed persistent conditions reopen it. Other approaches remain eligible. Uncertain scripts, input, scene callbacks or unsupported engine contracts still stop the run for inspection. Required pre-event saves and original resource identities survive cold replay.

A composite route can reach a different native choice under changed downstream conditions. After verifying its executed selection prefix, the controller retires that exact recorded path and explores the actual choice with an ordinary before-choice save. Retirement gives no completion or unavailability credit, and it never substitutes the old selection for the new prompt. The retired path remains in the saved diagnostic history.

## Checkpoints and replay

Each choice gets a restorable checkpoint. Alternatives run individually to the next settled control-return boundary; nested choices do not produce a Cartesian product. Each observed transition retains its actual destination and ordered selections before another alternative is restored. Reusing that route requires matching native prompts and a complete observed selection path; unknown legacy choices are not guessed. After checking alternatives, the controller keeps a continuation that advances the story or exposes more unfinished reachable events, retaining the first continuation on a tie. Pending native requests also guard against starting a second event before the first scene has begun. Scripted screens enumerate the original key-query masks with sampled physical press/release edges. When a dialogue or physical input domain recurs in the current selection path, exploration starts after its last actual selection and retains every alternative. At a first occurrence physical alternatives precede neutral input. Repeated physical occurrences also give neutral input a turn, using the last actual sampled or authenticated neutral trial; an explicit replay selection keeps priority. Neutral input gives no branch or completion credit. This ordering does not merge native states or give completion credit to a repeated screen. Repeated polling can coexist with an accepted asynchronous request; exploration continues the live callback stream rather than rolling it back merely because the input domain repeats. The current standalone save and its companion `.run.json` contain traversal and choice coverage. Automatic recovery saves are published when a location settles and before exploration starts there. Starting, resuming, explicitly saving and stopping, and reaching the ending also publish a bundle. The current approach keeps its pre-event state in memory and writes it only if a retained branch or recovery bundle needs it. A failure keeps the last published bundle and records the last 32 actions in failure.txt.

Keep the complete current run directory, including its `.checkpoint-blocks` subdirectory. Internal backtracking checkpoints share SHA-256-verified compressed content blocks; they are not standalone game saves. The default per-run manifest's `Snapshot` remains a normal standalone save. Only checkpoints required by unfinished alternatives, policy scopes, active searches and current recovery bundles are retained. Completed input searches keep their coverage and receipts without keeping historical game snapshots. Replaying imports the required checkpoints into a separate, independent directory and preserves the source files, including when importing an older manifest. Existing archived run directories are not automatically removed.

In an explicitly owned shared campaign directory, new named snapshots can also use the verified block index. Their manifest records the index checksum, and the directory remains self-contained with its blocks. Use the manifest to resume with coverage or open its indexed snapshot with `--state`. To export an independent, lossless JSON snapshot, run `Memoria.FF8.exe --export-autoplay-snapshot <manifest> <new-output-path> <max-bytes>` and choose a destination outside the checkpoint directory. The export validates the source and fits within the byte limit before it publishes the output. Existing compact checkpoints keep their normal standalone format.

New rolling aliases in an owned shared directory refer to their immutable named run manifest and verify its checksum. Pass the alias directly to `--resume` or the export command. Keep the owned directory, including the named manifest and all of its dependencies. If an alias is damaged, resume a previously verified named manifest into an independent output directory. Existing full rolling manifests remain readable.

Shared checkpoint blocks have a 64 MiB budget, and the complete retained run has a 128 MiB budget. Reaching a budget stops exploration with a recoverable checkpoint instead of silently growing the archive or discarding required alternatives. Temporary serialization and restore files are removed after use. To resume:


```powershell
dotnet run --project src/Memoria.FF8.App -c Release -- --auto-play --game-dir "$env:MEMORIA_FF8_GAME_DIR" --resume ./autoplay-runs/<run>/latest.run.json
```

## Failures and acceptance checks

Failures return exit code 1 and print the command to resume from the last checkpoint. Ten seconds of active exploration without new scene, dialogue, event or branch coverage or a newly retired event condition is a failure, checked between controller steps and completed native VM operations. Passive checkpoint capture, reading, writing and restoration do not consume that deadline. Native execution and exploration remain timed. Pausing or opening the Debug Room suspends that deadline. Resuming repeats any work performed after the last location checkpoint. Unit tests cover planning, choice coverage, UI controls and checkpoint handling. Installed-resource smoke tests are enabled by `MEMORIA_FF8_GAME_DIR`. Set `MEMORIA_FF8_AUTOPLAY_ACCEPTANCE=1` to additionally enable the full New Game-to-ending acceptance test; it fails on the first unsupported contract or traversal failure.

For every mode and option, see the [command-line reference](../reference/command-line.md). The [control API](../reference/control-api.md) documents external observations and commands. Ordinary standalone game snapshots are described in [Saves](saves.md).
