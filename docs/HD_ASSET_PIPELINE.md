# HD asset pipeline

Phase 1 renders the original 320×224 arcade frame exactly as before, then optionally presents a 1280×896 true-color image. Gameplay, hitboxes, audio and Classic mode do not read these files. Art is a skin over the same anchors.

The window starts in Live 3D when that path initializes, otherwise HD Modern. Press **F2** to cycle Classic CRT → Classic Original → HD Modern → Live 3D. Press **F3** to jump between HD and the classic mode you last used. Press **F4** to toggle Live 3D. Press **F6** to toggle Lighting & VFX on HD Modern and Live 3D.

Anything without a PNG is scaled by an edge-aware 4× filter (the same corner tests as EPX/xBR, with a 3:1 blend along the detected edge) and given a light grade: deeper shadows and a soft bloom on fire, magic and potion cores.

## Where files go

The game checks these roots, in order. The first file that exists wins, so a local file replaces one shipped image and leaves the rest alone.

1. Local overrides: `{App settings}/GoldenAxe/HD/`
   On Windows that is `%AppData%/GoldenAxe/GoldenAxe/HD/`.
2. Next to the executable: `Assets/HD/`
3. Next to the arcade data: `Assets/GoldenAxe/HD/`

Drop files in the local folder to try art without rebuilding. Images are re-read when their timestamp changes.

Paths are relative. A name containing `..` is ignored.

## Folder layout

```
HD/
  intro.png                          startup card
  title.png                          title screen
  screens/select.png                 optional select backdrop
  select/backdrop.png                same role; screens/select.png wins if both exist
  select/ax.png                      Ax on the character select wheel
  select/tyris.png
  select/gilius.png
  hud/portrait-ax.png
  hud/portrait-tyris.png
  hud/portrait-gilius.png
  stages/area-1/background.png       areas 1–5
  stages/area-1/foreground.png
  stages/area-1/foreground-priority.png
  stages/area-1/sky.png
  stages/area-1/camp/background.png  optional camp override; otherwise the area file is used
  sprites/frame-0042.png             one arcade frame index
  sprites/frame-0042.json            optional anchor sidecar
  sprites/sheets/tyris.json          sprite sheet + PNG
  heroes/friend/sheet.json           same sheet format; scanned one folder deep
```

Phase 2 drops portraits and the custom hero sheet into `hud/` and `heroes/`. Phase 3 drops stage layers into `stages/`. The loader is already live, so those files show up in HD mode as soon as they are present. Classic mode never reads them.

## Coordinates and anchors

The arcade world on screen is 320×224. One arcade pixel is four HD pixels (1280×896). Hitboxes stay on the arcade coordinates; do not encode them in the PNG.

Two placement modes:

- **Fit (default).** No sidecar. The PNG is stretched to the sprite’s on-screen arcade rectangle times four, and mirrored when the arcade sprite is flipped. Use this when the painting covers the same footprint as the original cel.
- **Native anchor.** A sidecar (or the sheet’s `anchorX` / `anchorY`) turns on 1 PNG pixel = 1 HD pixel. The named pixel in the PNG lands on the sprite’s arcade anchor times four. Extra padding around the cel is fine; pixels outside the screen are clipped.

The arcade anchor is the point passed into the sprite drawer (usually the feet or the mount point). For an unflipped frame the top-left of the cel is `(anchorX + Ox, anchorY + Oy)` in arcade pixels, where `Ox` and `Oy` are the frame offsets from the extracted data. A 4× painting of that cel therefore uses:

```
anchorX = -Ox * 4
anchorY = -Oy * 4
```

measured from the PNG’s top-left. Sidecar example:

```json
{ "anchorX": 80, "anchorY": 224 }
```

HUD portraits fit the 16×16 tile at arcade (136, 200) unless the sidecar names an anchor. That anchor maps to the portrait’s top-left, so `anchorX`/`anchorY` of 0 draws a larger portrait down and to the right from the same corner.

## Stage layers

Author each layer at four times its arcade pixel size (`layer width × 8 × 4` by `layer height × 8 × 4`). A different size is scaled to that footprint. The PNG’s origin is the tile layer’s origin. The camera scroll is applied for you, including the screen shake used for magic, so the painting stays glued to the level.

Draw order matches the arcade:

1. Sky, background, and the low foreground, under the fighters.
2. Sprites and effects. Where you did not supply a PNG, the upscaled classic pixels show through, including priority tiles that cover a fighter.
3. `foreground-priority`, above the fighters.
4. HUD portraits.

A full-screen `intro.png` or `title.png` covers that screen. Alpha blends over the upscaled card, so a translucent PNG is legal. `screens/select.png` is the 1280×896 hero-select backdrop under the three HD carousel portraits (`select/ax.png`, `select/tyris.png`, `select/gilius.png`). Portraits are stamped back-to-front by orbital depth, then select UI text is restored on top.

## Sprite sheets

`sprites/sheets/*.json`, `heroes/*.json`, and `heroes/*/*.json` are sheets. A standalone `sprites/frame-####.png` wins over a sheet cell for that frame. Local roots win over shipped ones.

```json
{
  "image": "friend.png",
  "cellWidth": 256,
  "cellHeight": 320,
  "columns": 8,
  "anchorX": 128,
  "anchorY": 280,
  "frames": [100, 101, 102, 103]
}
```

`image` is relative to the JSON file. Cells are row-major. `frames[i]` is the arcade frame index for cell `i`. `anchorX` and `anchorY` are pixels inside the cell; omit them to stretch each cell to that frame’s on-screen rectangle instead.

To skin a hero after a friend, export one cell per frame index that character already uses (Ax, Tyris, or Gilius) and list those indices in `frames`. The game still animates, collides, and plays audio with the original data. Only the picture changes, and only while HD mode is on.

## Names

| Hero | Select file | Portrait file | Portrait tile |
| --- | --- | --- | --- |
| Ax Battler | `select/ax.png` | `hud/portrait-ax.png` | `0x1A0` |
| Tyris Flare | `select/tyris.png` | `hud/portrait-tyris.png` | `0x1A4` |
| Gilius Thunderhead | `select/gilius.png` | `hud/portrait-gilius.png` | `0x1A8` |

Frame files are `sprites/frame-` plus the index in at least four digits (`frame-0042.png`, `frame-10000.png`).
