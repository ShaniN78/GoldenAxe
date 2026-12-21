# Live 3D (Phase 3A)

The game starts in **Live 3D**. The GPU path draws into an offscreen OpenGL / GLES framebuffer. If that context is missing or produces an empty frame, a CPU skinned-mesh rasterizer keeps Live 3D visible. If both 3D backends fail, the window falls back to **HD Modern**. Classic simulation, hitboxes and audio stay unchanged.

A 2D/HD sprite is hidden only after that actor has shaded 3D pixels in the current frame. Empty hitboxes never replace a missing model.

## Controls

| Key | Action |
| --- | --- |
| **F1** | Show / hide Help & Shortcuts |
| **F2** | Cycle Classic CRT → Classic Original → HD Modern → Live 3D |
| **F3** | Toggle HD Modern and the last classic mode |
| **F4** | Toggle Live 3D and the previous picture mode |
| **F5** | In Live 3D, toggle the hitbox / foot-anchor overlay. In Classic and HD, F5 still saves. |
| **F6** | Toggle Lighting & VFX on Live 3D and HD Modern |
| **F9** | Load the saved area |

## What Live 3D draws

Stage 1 can show a rigged Ido / Ax Battler and Heninger clubmen from `Assets/3D/`. Other actors stay on the HD 2D path. Feet use the same `Game.Project` formula as the arcade sprites. `foreground-priority` tiles still cover 3D characters.

Live 3D and HD Modern share a presentation lighting rig and a 1024-particle overlay. Stage palettes, torch flicker, impact flashes, magic bursts and dragon breath light the 3D models and wash the HD frame. Slash trails, hit sparks, dust, spell particles, ambient embers and pickup sparkles draw into the 1280×896 buffer. Classic 320×224 output stays untouched. F6 turns the lighting and particles off for an A/B comparison.

Drop replacement `.glb` files into `Assets/3D/` or `%AppData%/GoldenAxe/GoldenAxe/3D/` and keep the names in `manifest.json`. Lookups are cached; the renderer does not hit the disk every frame.

Regenerate the starter rigs with:

```sh
dotnet run --project tools/GenerateLive3D/GenerateLive3D.csproj -c Release
```
