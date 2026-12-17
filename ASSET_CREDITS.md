# Asset credits

All third-party assets are **CC0** (no attribution required; listed here for
transparency). Only the files under `assets/models/` are shipped in the game;
the full source packs remain in `3d_assets/` (git/Godot-ignored via
`.gdignore`) so other models can be swapped in by changing the asset-path map
in `src/World/GameWorld.cs`.

| Pack | Author | License | Source | Files used |
|---|---|---|---|---|
| Furniture Kit | Kenney | CC0 | https://kenney.nl/assets/furniture-kit | `assets/models/furniture/*.glb` (sofa, chairs, tables, rugs, plants, lamp, bookcase, desk, bed, kitchen cabinets/stove/sink/fridge/microwave) |
| Food Kit | Kenney | CC0 | https://kenney.nl/assets/food-kit | `assets/models/food/*.glb` (bowl, fish, cake, …) |
| Cube Pets | Kenney | CC0 | https://kenney.nl/assets/cube-pets | `assets/models/cats/animal-cat/tiger/lion.glb` (+ `Textures/colormap.png`) — includes the idle/walk animation clips |
| Animated Characters / Protagonists | Kenney | CC0 | https://kenney.nl/assets/animated-characters-protagonists | `assets/models/avatar/character-medium.glb`, `avatar-idle.glb`, `avatar-attack.glb` (idle/attack clips; attack is used as the chopping cycle) |
| Mini Shop | Kenney | CC0 | https://kenney.nl/assets/mini-shop | Source pack present in `3d_assets/`; not yet referenced in-game |

License texts: each pack's `License.txt` (copied to `assets/licenses/`).

Not used / not downloaded: Quaternius, KayKit, Poly Pizza, Mixamo packs —
not needed for this scope; Kenney covered characters, animals, furniture,
food and (procedurally replaced) audio.

Everything else is original/generated in code:

- UI palette, icons (`icon.svg`), room/kitchen countertops, walls, window,
  bunting, bowls' placement, particles — procedural in `src/World`, `src/UI`.
- All sound effects are synthesized at runtime (`src/Audio/AudioService.cs`);
  no audio files are shipped.
- Fonts: engine fallback font (no font files shipped).
