# Draw point definitions

A native gameplay package can replace individual entries in the shared field and world Draw point table. Place JSON documents under `draw-points/` alongside the package's [native descriptor](behaviors.md#define-a-status-override).

```json
{
  "schemaVersion": 1,
  "points": [
    { "point": 10, "magicId": 27, "largeStock": true, "regenerates": false },
    { "point": 197, "magicId": 3, "largeStock": false, "regenerates": true }
  ]
}
```

- `point` selects a zero-based table index from 0 to 255. Field script operands are one-based. World markers use the world table index plus 128.
- `magicId` selects spell 1–56 in the effective kernel. The loader requires a defined spell name at that index.
- `largeStock` selects the larger native quantity basis. Field and world retain their existing random and quantity calculations.
- `regenerates` selects depletion state 2 after a successful draw, which can recover through native movement-based aging. A value of `false` selects permanent depletion state 3.

Each row assigns all four fields. Within one package, declare each point once. When several active packages assign a point, catalog precedence selects its complete definition. Unassigned points use the current game edition's table. Existing saved depletion state, RNG and stock remain in their normal owners. Changes to a table already in use reopen the selected resources at a safe gameplay save boundary.

Official Junction compatibility adapters can derive the same typed definition from an exact reviewed single-byte section of the selected user's archive. The source matcher pins the executable profile, section identity and selected kernel. Each reviewed point can use its own feature switch. See [HEXT compatibility discovery](hext-compatibility.md).
