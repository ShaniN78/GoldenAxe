# Live 3D (Phase 3A)

The game starts in **Live 3D** when OpenGL ES 3.0 / desktop OpenGL can create the offscreen renderer. If that fails, it falls back to **HD Modern** automatically. Classic simulation, hitboxes and audio stay unchanged.

## Controls

| Key | Action |
| --- | --- |
| **F2** | Cycle Classic CRT → Classic Original → HD Modern → Live 3D |
| **F3** | Toggle HD Modern and the last classic mode |
| **F4** | Toggle Live 3D and the previous picture mode |
| **F5** | In Live 3D, toggle the hitbox / foot-anchor overlay. In Classic and HD, F5 still saves. |
| **F9** | Load the saved area |

## What Live 3D draws

Stage 1 can show a rigged Ido / Ax Battler and Heninger clubmen from `Assets/3D/`. Other actors stay on the HD 2D path. Feet use the same `Game.Project` formula as the arcade sprites. `foreground-priority` tiles still cover 3D characters.

Drop replacement `.glb` files into `Assets/3D/` or `%AppData%/GoldenAxe/GoldenAxe/3D/` and keep the names in `manifest.json`. Lookups are cached; the renderer does not hit the disk every frame.

Regenerate the starter rigs with:

```sh
dotnet run --project tools/GenerateLive3D/GenerateLive3D.csproj -c Release
```
