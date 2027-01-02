# FFIX resource packages

Select the IX installation before opening the launcher's Mods tab. Its subscription is the original [Memoria catalog](https://raw.githubusercontent.com/Albeoris/Memoria/mod-catalog/MemoriaCatalog.xml). Entries with only a website require a separate download. The subscription identifies releases by installation folder and version. The launcher can inspect ZIP, 7z, RAR and declared single-file payloads. Review the changes, install, then choose the desired submods in the package card. Some packages have no default variant.

A local package can also be placed in its own directory under `MemoriaIX` in the selected mods directory. For example, a voice-only package can contain `MemoriaIX/MyVoices/StreamingAssets` and `MemoriaIX/MyVoices/Memoria.ini`. Extract local packages into individual directories. The game reads the active selection when it opens the IX resource provider. Changing the launcher configuration does not rebind an already loaded world.

## Download and preview

The launcher checks the download header, size and archive directory before installation. Preview reads metadata and selected resources from the download on demand. A solid archive can require decoding earlier data in the same compression block. Installation starts extraction and reports progress in expanded bytes. Cancelling it discards the incomplete staging directory.

An atlas descriptor with `:append=true` changes individual sprites. The comparison view finds the original sprites by name and places them in the rectangles used by the new sheet. Added sprites have transparent space on the original side. Full atlas replacements show both complete textures.

For new third-party installations the library tracks file names, sizes and modification times. An edit that preserves all three can go undetected. The installer still enforces path, file type and expansion limits and checks archive CRCs when available during extraction. Official packages retain publisher digest verification. Older receipts retain their original content checks.

## Ownership

The shared library owns download, recovery, staging, inspection and publication. The IX adapter interprets the original descriptions, submod choices, table columns, sheet metadata and voice rules. The resource provider receives typed party changes, sprite sheets, sound sources, movie and bundle locations, and virtual resource addresses. It reads the original installation for anything without a selected replacement. World entry, guest construction and roster previews use the same provider.

Layered sprite sheets can supply different textures for different sprites. The renderer uses the same sprite path for the base and optional textures. Streaming movies use the selected Theora track for both the field clock and playback. The comparison view resolves original resources and shows image, data, audio or file information as available. For FFIX Theora movies the comparison player seeks both versions by elapsed time and resolves the installed soundtrack separately. Previewing a compressed movie temporarily stages only that movie. For the optional comparison tests set `MEMORIA_FF9_GAME_DIR`, `MEMORIA_FF9_PREVIEW_VIDEO_DIR` (the mod root containing `StreamingAssets`) and `MEMORIA_FF8_MEDIA_TOOLS`.

## Limits

Packages containing executable extensions are rejected. The loader does not execute downloaded scripts or apply arbitrary binary patches. An optional voice profile must be a separate data package. Unsupported expressions never run. Unknown event cues, additional fonts, packed model imports, BGX scene assembly, dictionary extensions, extra commands, expanded character and ability IDs, and arbitrary custom battle procedures are outside the ordinary replacement contract. A package that mixes those features with supported assets may have only partial effects. The presence of a package in the catalog is independent of its compatibility.

The public tests exercise subscription refresh, transfer, package admission, configuration, selected resource comparison, interactive voice playback and malformed input. Set `MEMORIA_FF9_GAME_DIR` to an installed game to enable the matching resource checks.
