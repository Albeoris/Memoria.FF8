# Custom menu appearance presets

The Custom menu appearance offers Graphite, Midnight, personal copies and presets from enabled native Memoria packages. The bundled Menu Finishes component adds Verdigris. Players can toggle the component in the Memoria mod settings.

To supply a preset, give your package a root `mod.json` descriptor with a stable `id`, then add `ui/appearance-presets.json`. Both Classic and Remastered support appearance-only packages. The bundled component provides a working [descriptor](../../Mods/Memoria/Menu%20Finishes/mod.json) and [preset document](../../Mods/Memoria/Menu%20Finishes/ui/appearance-presets.json).

```json
{
  "schemaVersion": 1,
  "presets": [
    {
      "id": "sea-glass",
      "displayName": "Sea Glass",
      "windowColor": "#253C49",
      "focusColor": "#A6E7D7",
      "texture": "Fine grain",
      "borderThickness": 2,
      "comfortableRows": true,
      "navigationLeft": false
    }
  ]
}
```

| Property | Accepted values |
| --- | --- |
| `id` | Unique within the package. Use up to 80 lowercase ASCII letters and digits, with optional single hyphens between words. |
| `displayName` | A nonempty, single-line player-facing name. |
| `windowColor`, `focusColor` | Six-digit hexadecimal RGB colors prefixed with `#`. |
| `texture` | `Smooth`, `Fine grain` or `Brushed`. |
| `borderThickness` | Integer from 1 through 3. |
| `comfortableRows` | `true` for extra row spacing or `false` for compact spacing. |
| `navigationLeft` | `true` for left navigation or `false` for right navigation on screens supporting this layout. |

Every preset must supply all seven style and display fields plus its ID. Schema version 1 accepts one or more presets in author order and documents up to 64 KiB. The saved ID combines the package descriptor ID and the preset ID, for example `my-collection/sea-glass`. Keep both IDs stable when translating a display name, renaming a folder or updating colors. Independent packages can use the same local ID.

The game prepares enabled presets when it publishes a mod generation. An invalid document reports the package ID, file and reason in mod diagnostics. A failed edit to an active package keeps the previous generation available until a valid refresh.
