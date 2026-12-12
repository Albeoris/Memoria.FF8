# Chocobo World integration

Choose a provider during New Game setup or through **Config > Gameplay > Chocobo World**. Classic assets default to Native Import and Remastered assets to Angelo Search. Choose **Memoria** to play. The save owns the provider and its reward history.

## Playing the embedded game

After meeting Boko in a Chocobo Forest, open **Chocobo World** from the field or world map menu. **Play** sends Boko out. The same menu resumes a suspended journey. For an older FFVIII save that already marks Boko as away, choose the matching Classic PC companion file. The world identifiers must match. Classic can retain the previous Boko ID in an away slot after a duel changes the companion’s ID. For an active companion in the same identified world, Memoria shows both IDs and asks before rebinding the slot. A companion older than the saved transfer receipt, or one whose counters have moved backwards, cannot replace the journey.

Boko walks automatically. Release a direction to turn, then hold the direction he is facing to move three times as fast. With the default keyboard profile, Ctrl or X is the action button. Release it to investigate or open the status pages. The right-hand LCD shows the route, Boko’s current cell and his heading as he travels. Opening status expands its pages to use the available width. The first page contains the original map. Left and Right cycle through the pages. During battle the four values show enemy HP, enemy countdown, Boko countdown and Boko HP. Alternately release Left and Right to accelerate Boko. The configured Debug Room action (**F2** by default) opens the auto-battle switch. Auto-battle sends the same alternating commands and yields to physical input. The Memoria save retains this setting. The same F2 menu includes an optional cheat to grant the four exclusive items. It previews the remaining items and asks for confirmation.

Press Cancel or click the display to open the actions menu. Returning to FFVIII suspends the journey. Choose **Home** to review and grant Boko's finds. The preview shows the resolved items and checks inventory capacity. Confirmation publishes Boko's home state, inventory, transfer receipt and menu RNG together. An accepted Home or native import records **Choco loot** for newly returned A–D finds and **Top Level Boko** when the incoming Boko is level 100. Previewing a return or discovering MiniMog alone does not award Choco loot. The original FFVIII simulation stays paused while the journey is open.

Each companion step represents 40 ms. The host drains held input after focus or modal changes. The renderer centers the two 32 × 32 LCDs side by side at a shared whole-pixel scale. Travel shows Boko and the scrolling scenery.

### Pixel colors

Open **F2 > Palette** during a journey. **Black & White** is the original display and the initial setting. **Custom** opens the color editor with the scene and route map visible beside it. Its first row switches the day/night cycle on or off. Realistic is the first custom preset, with the cycle enabled. Meadow uses sage and grassy tones. Seaside pairs a cool sky with sandy ground.

Choose a swatch to adjust the background, sky, ground, Chocobo, interface, battle enemies, Moomba, Cactuar or sun. Left and Right change the selected RGB channel by one. The page controls change it by sixteen. You can also click the slider or its minus and plus buttons. **Apply** keeps the previewed color. **Cancel** discards that edit. An asterisk marks a preset with edited colors. Choosing a preset restores all nine of its colors. Press F2 again to return directly to the journey. Switching to Black & White keeps your custom palette for the next time you select Custom. Memoria stores these preferences locally, independently of the FFVIII save and companion file.

An outdoor cycle takes about 82 seconds of active companion time. The sun rises from the left, reaches maximum daylight above Boko and sets on the right. The moving sun uses the companion's corner sprite or its package replacement. Five sky bands shade the horizon at dusk, and individual stars appear in the dark blue sky. Turning the cycle off fixes the lighting at daytime. Route and status information keep their chosen interface colors throughout.

## Graphics and audio resources

### Required files on Classic and Remastered

Both editions use the English Steam Classic companion and its instrument bank. Classic normally includes these files. For Remastered, copy the pair from Classic into the Remastered game folder, keeping the following layout.

| Path under the game folder | Resources |
| --- | --- |
| `Chocobo_EN.exe` | LCD sprites, glyphs, animation tables, travel and battle MIDI streams, and WAVE sound effects |
| `Data/Music/dmusic/FF8.dls` | Instruments used to play both MIDI streams |

Memoria reads the executable as data. It looks for a complete pair in the selected game folder, then beside the executable named by `MEMORIA_FF8_CHOCOBO_WORLD_EXE`, then in a neighboring Steam `FINAL FANTASY VIII` folder. Each candidate uses its own `Data/Music/dmusic/FF8.dls`. If none of these locations contains a usable pair, restore the files and retry the same action. Selecting the **Memoria** mode and opening or resuming a journey both check the files.

### Audio presets

Open **F2 > Audio** during a journey to choose a preset. The setting is local to Memoria and applies to Classic and Remastered installations.

| Preset | What you hear |
| --- | --- |
| **Classic** (default) | Travel and battle loop the MIDI streams from `Chocobo_EN.exe`, played with the companion's `FF8.dls`. Victory, encounter jingles and other gameplay effects use the executable's WAVE resources. |
| **Memoria** | Uses the installed FFVIII soundtrack and effects. Travel plays `chocoworld` or `064s-choco`, battle plays `005s-battle`, and victory plays `001s-win` once. |
| **Custom** | Starts with Classic audio. Set a track separately for travel, battle, victory or each of the three jingles. **Default** restores the original sound for that slot or the active mod's replacement. |

Left and Right change the selected row. Page controls move through the soundtrack ten tracks at a time. Older preferences set to **Automatic** use **Classic**. Saved **Memoria** selections and **Custom** track choices carry over.

In the Memoria preset, the three encounter jingles play excerpts of The Loser (118), The Man with the Machine Gun (119), and Only a Plank Between One and Perdition (120). A soundtrack excerpt selected for a jingle plays for the length of the companion cue and fades during its last second. **Music volume** controls tracks and soundtrack excerpts. **Sound volume** controls WAVE cues and installed sound effects. A host overlay pauses the music and resumes it at the same position. Losing focus follows the **On focus loss** setting.

### Mod package replacements

A Junction package can explicitly replace individual Chocobo World resources at the following addresses. Each journey entry uses the active package with the highest precedence for each address. An explicitly selected Custom track takes priority for its own slot.

| Address | Format |
| --- | --- |
| `direct/chocobo-world/frames/<id>.mono32` | 32 little-endian 32-bit rows, top to bottom. Bit 0 is the leftmost pixel. The companion animation tables select the frame slots. |
| `direct/chocobo-world/sounds/<id>.wav` | Mono or stereo PCM WAVE, 8 or 16 bits, 8–48 kHz, up to 1 MiB. |
| `direct/chocobo-world/music/travel.ogg` and `direct/chocobo-world/music/battle.ogg` | Ogg Vorbis, up to 16 MiB per track, decoded through the configured FFmpeg. Vorbis loop comments set the loop range. Untagged tracks repeat from the beginning. |

The effect slots are 110 for victory, 111 for a level up, 113 for recovery, 115 for battle entry, 117 for rest, 118 for an encounter jingle, 119 and 120 for the two Mog scene cues, and 121 for a find.

## Reward ownership

`ChocoboRewardCatalog` defines Ribbon (item 100, teaches ability 77), Mog's Amulet (65, teaches 38), Friendship (32, native Moomba battle item), and Chocobo's Tag (165, native naming item). The UI resolves installed item names, descriptions and icons. All four are once per save history across providers. Consuming an item or changing providers preserves its acquired flag; loading an older save restores the older history.

`ChocoboRewardTransactions` publishes inventory and acquisition history together after capacity validation. Native imports additionally publish PocketStation progression, menu RNG and source receipts in the same candidate state. A stale preview must be refreshed before committing. An import or claim that cannot fit leaves every owner unchanged. Ordinary items remain repeatable for new acquisitions.

The ledger migrates reliable evidence from current stock, learned MiniMog/Ribbon abilities, and retained item-taught history even after an ability was forgotten. A previously consumed item without a lasting trace cannot be reconstructed from an older save. Legacy duplicate stock is preserved. Native FFVIII save formats cannot retain this ledger or provider choice; saves requiring this metadata must use Memoria format.

In Angelo Search and Memoria modes, an acquired Mog's Amulet lets the equipped MiniMog command call Moogle Dance when the save has no native MiniMog state and Boko is home. Moogle Dance uses the saved PocketStation level and treats level zero as 1% healing. Native Import uses the original availability flags. Switching providers preserves the acquired reward and its taught ability.

## Native import

`NativeChocoboWorldReader` identifies containers from their contents:

| Format | Identification |
| --- | --- |
| PC compressed, including the verified Steam 2013 encoding | Four-byte compressed-size prefix and FFVIII LZSS; exactly 514 decoded bytes with `08FF` magic |
| PC uncompressed | Exactly 514 bytes with the same magic |
| PlayStation MCS | Seven-block application export with the Chocobo World directory identifier and SC header |
| Raw PocketStation application | Seven-block SC image with the native Chocobo World title |

The reader preserves the full decoded application and its unknown state bytes. Level, HP, Boko ID and class counters use packed decimal externally; the level's zero represents 100. PSX application banks use unsigned 32-bit save counters. The structurally valid bank with the larger counter is selected; a malformed newer bank falls back to a structurally valid older bank. The preview exposes both counters when present.

**Validation limits:** real PC/Steam encoding has been checked against native data. MCS/raw bank tests currently use synthetic images; a genuine external PSX fixture and any native integrity/checksum rule remain to be verified. Structural decimal/range checks cannot detect arbitrary corruption in unknown bytes or plausible changed values. Full memory-card images, emulator process states and unrecognized wrappers are unsupported. The decoder does not invent a checksum.

`GameAssets.ReadNativeChocoboWorldTransferTable` reads the licensed installed `menu/cyocobo.bin`. It contains 128 addressable rows with four A/B/C/D columns. Each class counter is a count of draws, never an inventory item ID. Each draw advances the existing menu RNG once and indexes the row with its low seven bits. Selection does not consume battle RNG. Exclusive-item row occupancy is:

| Item | Class A | Class B | Class C | Class D |
| --- | --- | --- | --- | --- |
| Ribbon | 10/128 | 1/128 | 0 | 0 |
| Mog's Amulet | 0 | 1/128 | 0 | 0 |
| Friendship | 10/128 | 5/128 | 0 | 0 |
| Chocobo's Tag | 0 | 2/128 | 3/128 | 0 |

These are table counts, not independent draw probabilities from a fixed seed. The native generator preserves seed parity and traverses a 64-row low-seven-bit cycle. Ribbon has 5/64 class A entries in either cycle, and 1/64 class B entries only in the even cycle. Mog's Amulet has 1/64 class B entries only in the even cycle. Friendship has 5/64 class A entries in either cycle and 3/64 versus 2/64 class B entries for even versus odd seeds. Tag has no even-cycle class B entry versus 2/64 in the odd cycle, and 2/64 versus 1/64 class C entries. Other catalog entries in those classes are absent. The native cold seed is odd; the separate MiniMog first-discovery award can still supply its amulet. The MiniMog discovery transition and native item substitution are handled separately. The implementation preserves this native RNG behavior.

Import receipts use native world identity and Boko ID, retain selected/backup revisions, and checkpoint consumed counters. Reopening unchanged data or editing unrelated container bytes does not replay loot. A later revision with larger counters grants only their delta. Decreases or changed counts without a later revision fail closed because they do not prove a new acquisition batch. A changed native world identity requires explicit association review when the playthrough is already bound; after review it has a separate checkpoint. Arbitrary same-world counter-reset cycles are not inferred. Source files remain read-only.

The transfer requires the native Boko unlock and a safe gameplay boundary. An unbound source can associate with the playthrough. Progression merges preserve higher level, maximum HP and attack tier while retaining native event state and unknown bytes. No unrelated original FFVIII save is required. A native source name has not been established in the external data; the preview must not invent one from unknown bytes.

## Angelo Search

Angelo mode selects the Remastered ordinary table on either asset edition. Its existing action prerequisites and timing remain in the battle owner. Category selection uses the native CRT stream with modulus 258, or 259 with Rare Item, and thresholds 128/160/176/192/200/256. Ordinary rows use the native nine-entry selector.

The rare row deliberately contains `[Friendship, Ribbon, Mog's Amulet, Chocobo's Tag]` repeated three times. Each occupies one quarter of its 32768 possible selector values. Stock Remastered contains only the first three rewards; adding Tag redistributes the existing rare-row share and does not create extra category rolls. There are 254/32768 rare category values normally and 378/32768 with Rare Item, including native modulo bias. Consecutive CRT draws are correlated; these counts do not assert independence between category and item draws.

An already acquired exclusive result is suppressed without rerolling or refunding RNG. Other modes retain Classic Angelo selection. Battle receipts and reward history travel with battle snapshots and the normal result commit.

## Focused validation

Run `NativeChocoboWorldReaderTests`, `ChocoboWorldTransferTests`, and `ChocoboRewardTests` using the repository's focused-test instructions. Run `ChocoboJourneyAudioTests` in App.Tests for sound routing, looping and mixer checks. Configure optional resources as follows.

- `MEMORIA_FF8_GAME_DIR`: installed licensed game resources for transfer-table validation on either asset edition. Select an English Steam Classic installation with the companion and its instrument bank for the installed audio checks.
- `MEMORIA_FF8_REMASTERED_DIR`: installed Remastered game folder with a local copy of the same companion and instrument bank for the audio comparisons in App.Tests.
- `MEMORIA_FF8_CHOCOBO_WORLD_SAVE`: native save selected for decoding validation.

Tests cover decimal fields, LZSS bounds, bank selection/fallback, unknown-byte preservation, all four unique rewards' native table frequencies and RNG parity cycles, duplicate imports, counter deltas, explicit association review, capacity rollback, progression merges and shared unique rewards. These tests do not require unrelated battle-effect tests.

## Export to an original FFVIII save

Saving to an original bank and copying a Memoria slot to that bank open the same review. The selected destination folder determines the edition. Choose the native Remastered profile folder or a copy with the same profile layout for a Remastered export. A Classic destination can receive a journey played in Memoria with either asset edition.

- Classic publishes the ordinary slot and the profile-wide `chocorpg.ff8` together when the save has a journey. An active journey stays away with its unclaimed finds. A completed return writes the acknowledged companion image and the home slot. Steam profile metadata, when applicable, receives the matching slot and companion signatures.
- Remastered publishes the ordinary slot with the current inventory, name and home mirror. For an active journey the copy uses Boko's last saved home state. Choose **Home** before exporting if you want to collect the pending finds or if an attached journey has no recorded home state.
- The original slot carries delivered items. Memoria saves retain the provider choice, exact journey timing, controls and receipt history for unique rewards. A separate export leaves the source available for exact continuation.

The Classic writer checks that the current state is visible to both consumers. The main game's transfer reads the first 128 bytes of the PC payload. The companion chooses between two 256-byte halves by their revision. Memoria checks both identities before writing the shared file. Reopening a matched home slot and its acknowledged Classic companion leaves already delivered loot in place. A destination companion that belongs to a different world or has advanced beyond the reviewed state stops publication. The file group can resume after an interruption. Publication checks each target again before replacement and reports detected conflicts. Close other writers to the same Classic profile during export. An external process can still change a file between the last check and the filesystem rename.

The Classic writer initializes animation descriptors for the current phase when the journey has no verified native channels. The original executable supplies the graphics. When the selected Classic installation verifies the imported channel addresses and frame cursors, the writer preserves them. For other installations it reconstructs the active channels and keeps their opaque bytes. The Classic companion's compressed file must fit within 516 bytes including its size prefix. If the image exceeds that limit, retain the journey in Memoria format.

The command-line `--export-save` path uses the same projection. It prints the conversion consequences if confirmation is required. Add `--allow-chocobo-conversion` to accept those consequences for the selected destination. The ordinary output filename must be new.

The focused validation covers native bank selection and opaque-byte preservation in `NativeChocoboWorldReaderTests`, initial native channels in `NativeChocoboWorldExportProjectionTests`, and the ordinary Save/Transfer routes, Steam signatures, interrupted publication and concurrent profile edits in `OriginalChocoboWorldExportTests` and `OriginalSaveBankTests`.
