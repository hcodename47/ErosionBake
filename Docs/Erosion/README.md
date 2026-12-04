# Erosion filter sources (reference)

The four tabs of the Shadertoy [Advanced Terrain Erosion Filter](https://www.shadertoy.com/view/wXcfWn) by Rune Skovbo Johansen, exported 2026-12-04 and kept for M22 ([plan](../../Plans/TerrainErosion.md)). Reference only: nothing here is built or run.

| File | Contents | Use for M22 |
|---|---|---|
| `bufferA.txt` | Phacelle noise, `ErosionFilter` and the demo heightmap with its parameter notes | The code to port |
| `common.txt` | `hash`, `clamp01`, the demo's gradient noise, camera and animation helpers | The 2D hash and helpers that Phacelle needs |
| `bufferB.txt` | A supplemental noise texture for diffuse and normal detail | Not needed; `M_Terrain` has its own detail |
| `image.txt` | The raymarched demo renderer: drainage colours, trees and water | Visual reference for reading the ridge signal |

## Licences

- `bufferA.txt`: the Phacelle noise and the erosion filter are MPL 2.0 (notices at lines 54 and 162). A port keeps the notices in its own file (a C++ source or an HLSL include). External builds must offer that file's source, our changes included.
- `common.txt`, `bufferB.txt` and `image.txt` carry no licence of their own. Shadertoy's default is CC BY-NC-SA 3.0, which forbids commercial use. Parts are credited to Fewes (`7ljcRW`). Do not copy code from them. Write our own equivalent of anything needed, such as the hash.

Background: [author's article](https://blog.runevision.com/2026/03/fast-and-gorgeous-erosion-filter.html) · [Codex research](../../Reviews/Codex/2026-12-04-PlanetTerrainErosion.md)
