# Live 3D

The desktop game starts in Live 3D with Balanced quality. Asset decoding runs in the background while the HD title and menus remain interactive. When OpenGL is available, the attract title draws `Assets/3D/ui/golden_axe_emblem_3d.glb` live behind the orbiting letters and GOLDEN AXE wordmark; headless, CI, and WASM builds keep the original 2D emblem. The graphics thread uploads models in batches of one during menus. Entering gameplay before loading finishes uses the HD picture temporarily.

On supported systems the Stage 1 world draws directly into Avalonia's GL surface. Scene alpha holds actor coverage. A single GPU compositor applies lighting grade, glow and arcade overlays, with the HUD last. New visible cast members trigger a check of the rendered pixels before the renderer skips readback on subsequent frames. The debug overlay, victory photos and 2D backdrops use bitmap presentation. If Avalonia cannot host the renderer, the game tries a separate offscreen GL context. Software 3D keeps classic pickup sprites. HD Modern is the last fallback.

## Graphics settings

| F10 preset | Stage 1 scene | MSAA | Stage 1 shadow map | Anisotropy where supported |
| --- | --- | --- | --- | --- |
| Low | 640×448 | Off | Off | 1× |
| Balanced | 960×672 | Off | On | Up to 4× |
| High | 1280×896 | Up to 4× | On | Up to 8× |

All presets keep the same 320×224 simulation and HUD layout. F11 reports frames submitted by the window, including time between frames. It also shows which adapter the driver selected. F1 shows the graphics API and presentation path. These controls do not change operating system graphics preferences.

Start with `dotnet run -c Release --project GoldenAxe -- --quality=low --fps` for slower GPUs. Other quality values are `balanced` and `high`. Add `--offscreen` to diagnose host-context issues. Quality changes made in the session reset at launch.

## Controls

| Key | Action |
| --- | --- |
| **F1** | Show / hide Help & Shortcuts |
| **F2** | Cycle Classic CRT → Classic Original → HD Modern → Live 3D |
| **F3** | Toggle HD Modern and the last classic mode |
| **F4** | Toggle Live 3D and the previous picture mode |
| **F5** | In Live 3D, toggle the hitbox / foot-anchor overlay. In Classic and HD, F5 still saves. |
| **F6** | Toggle Lighting & VFX on Live 3D and HD Modern |
| **F7** | Toggle the Live 3D Camera Tuner. While it is on: I/K pitch ±1°, J/L yaw ±2°, U/O scale ±0.05, Y/H foot Y ±2px, R reset. |
| **F8** | In Live 3D, toggle the full 3D Stage 1 wilderness / burning-village world, the Stage 2 Turtle Village world, the Stage 3 medieval town world, and the Camp night-camp world. On by default. Stages 4–5 keep the 2D backdrop. |
| **F9** | Load the saved area |
| **F10** | Cycle Low, Balanced and High |
| **F11** | Toggle FPS and adapter display |
| **F12** | Toggle friendly fire for local 2-player co-op |

## What Live 3D draws

Live 3D draws the full combat cast from `Assets/3D/characters/` and `Assets/3D/weapons/`:

- Heroes: Ido, Tyris (Pop-Star Amazon Warrior), Gilius (Shani). The original `tyris.glb` and `gilius.glb` files stay in the repo as backups.
- Enemies: Heninger, Longmoan, Amazon, Skeleton, Armoured Skeleton, Knight, Bad Brother, Thief Gnome, Death Adder
- Civilians: Alex, Turtle Village man, woman, boy and girl, Stage 1 ambush soldier (Heninger rig)
- Castle rescue: King and Princess
- Mounts: Chicken Leg, Blue Dragon, Red Dragon

Palette variants reuse the same rig with a tint. Clay / petrified bodies switch to a desaturated stone material. Each `.glb` carries `baseColor`, `normal` and `metallicRoughness` textures: Ido v2, Shani and the Pop-Star Amazon use 4096×4096 baseColor/normal maps and a 2048×2048 metallic-roughness map; the rest of the cast uses 1024×1024. Both the OpenGL/GLES shader and the CPU rasterizer sample those maps with the mesh UVs. Missing channels fall back to a white albedo, a flat tangent-space normal `(0.5, 0.5, 1.0)` and a default metallic/roughness texel.

Every humanoid and mount plays Blender-baked glTF clips. Combat heroes and enemies use `Idle`, `Walk`, `Run`, `Jump`, `Attack`, `JumpAttack`, `Dash`, `Magic`, `Hurt` and `Sleep`. Heroes also play a `Plunge` clip for the jump down-stab when the GLB contains one; otherwise Live 3D falls back to a downward-stab pose derived from `JumpAttack`. The v2 Ido, Shani and Pop-Star Amazon heroes ship that baked `Plunge` clip. Villagers and castle royalty use `Idle`, `Walk`, `Run`, `Cry`, `Hurt` and `Sleep`. The thief uses `Idle`, `Walk`, `Run`, `Jump`, `Hurt` and `Sleep`. Chicken Leg, Blue Dragon and Red Dragon use `Idle`, `Walk`, `Run`, `Attack` and `Hurt`. Crying or kneeling villagers play `Cry`, panicked fleeing plays `Run`, Chicken Leg's tail-whip plays `Attack`, and dragon fire-breath plays `Attack`. Live 3D falls back to a short procedural pose only when a model lacks the requested clip, such as a seated rider with no `Ride` clip. Active sword and axe strikes still draw a metallic crescent slash trail on both the GPU and CPU Live 3D paths. The Blue Dragon keeps its 75-joint quadruped rig; the Red Dragon uses a dedicated 22-bone rig.

When a hero or enemy rides a Chicken Leg, Blue Dragon or Red Dragon, Live 3D draws the 3D rider in a seated pose on the 3D mount. The arcade rider overlay — both the classic sprite and any HD replacement — stays hidden for that pair. Classic and HD Modern keep drawing the original mounted sprites.

All Meshy/Mixamo biped rigs, civilians, castle royals, Chicken Leg and both dragons face +Z. Live 3D yaws that front ±25° so right-facing and left-facing characters turn in 3D; the mesh is never mirrored on X, so the anatomical weapon arm stays on the correct side. Feet stay on the oblique arcade lane. Local body geometry is drawn from a near-eye-level hero camera at pitch 9°, scale 1.55 and foot Y 0. Press R in the F7 Camera Tuner to restore those values.

Defeated bodies freeze on the ground, drop their weapon beside them, follow the arcade dying blink (`TickCount % 4 < 2` hides the sprite), and fade into the classic stone discoloration over 120 ticks. Live 3D draws actors back-to-front by ground lane and gives each actor a non-overlapping depth band so a closer fighter covers one farther back. Lying corpses stay in a background band so they never hide a standing hero. Collapsed Alex keeps the kneeling sob pose and a light shoulder heave instead of freezing as a flat body.

Weapons attach to the posed `mixamorig:RightHand` palm. Each Meshy weapon is centred on its mesh origin with the handle at -Y, so the binder seats the handle centroid on the skinned palm vertex centroid and aims the blade or hammer head out through the knuckles. Skeleton, Armoured Skeleton and Knight also carry `enemy_shield.glb` on the left forearm.

Live 3D shading uses Cook-Torrance GGX with a warm key sun, cool sky/ground hemisphere fill, a controlled rim, ACES filmic tone mapping and linear-to-sRGB encoding. Metallic steel also samples a procedural sky/horizon/ground specular environment along the reflected view vector, scaled by roughness and Fresnel, so blades and buckles read as polished silver while matte skin stays warm. The 1024×1024 shadow map is sampled with slope-scaled PCF so characters self-shadow under the chin, chest and arms. The High preset draws into a 4× MSAA framebuffer when the driver allows it, then resolves for compositing. Character interiors stay opaque; anti-aliased edges and the elliptical contact shadow keep partial alpha.

Feet use the same `Game.Project` formula as the arcade sprites. `foreground-priority` tiles still cover 3D characters.

Live 3D and HD Modern share a presentation lighting rig and a 1024-particle overlay. Stage palettes, torch flicker, impact flashes, magic bursts and dragon breath light the 3D models and wash the HD frame. Classic 320×224 output stays untouched. F6 turns the lighting and particles off for an A/B comparison.

On every Camp bonus stage, Live 3D replaces the night 2D clearing with a full 3D forest camp: wilderness ground tiles, a starry sky with a moonlit ridge, gnarled trees, boulders, cliff rocks, `environment/camp/camp_fallen_log.glb`, and `environment/camp/camp_bedroll.glb` under the sleeping hero. The bedroll lies left-to-right under the sleeper, pillow on the left beneath the head and the mat running under the torso, legs and boots, still clear of `props/campfire.glb`. `props/campfire.glb` still sits at the arcade campfire, with a flickering warm point light against cool moonlight and rising embers. The sleeping hero is drawn beside the logs so the body stays clear of the fire, then settles back onto the arcade rest spot as he stands up to chase the thieves. Arcade camp positions, thief timing, hitboxes and pickups stay unchanged.

When a hero lifts a grabbed enemy overhead, Live 3D rotates that body into a horizontal carry. After the throw, the same visual pitch eases back toward the normal falling pose as the victim descends. Knight throws use the same carry-and-recover rotation. Arcade grab timing, flight arcs and hitboxes stay unchanged.

On Stage 2 in Live 3D, a full 3D Turtle Village replaces the 2D backdrop. Walkable ground, the opening plateau, the 80-unit step onto the turtle, the fall-off pit chasm and the blocked front shell ledge all follow `level2.json` HeightMap cells. Floor colour, normals and roughness come from upscaled Stage 2 arcade panel crops: cracked ochre plateau earth, speckled village dirt, and the blue-grey turtle shell and rim. Those floors keep the original painted colours under Live 3D lighting, with the derived normals still catching sun and the boss autumn palette. The kit uses the Stage 2 hut, hall, tree and hanging-root cliff GLBs plus the Stage 1 Turtle Village sign and cliff rocks. Boss Progress 5312 shifts lighting and foliage toward the arcade autumn palette. F8 toggles the Stage 1, Stage 2, Stage 3 and Camp 3D worlds.

On Stage 3 in Live 3D, a full 3D medieval town replaces the 2D backdrop. Walkable dirt, turtle-neck, raised stilt bridges and cobblestone streets follow `level3.json` HeightMap cells, including the fatal sea pits and the open jump gap at X 4800–4831. Floor colour, normals and roughness come from upscaled Stage 3 arcade panel crops: packed ochre dirt, cracked turtle-shell plates, neck dirt, pebbled hide and town cobbles. Those floors keep the original painted colours under Live 3D lighting, with the derived normals still catching sun and sunset. The kit uses the Stage 3 shelter, palisade, creature head, broken bridge, timber house, stone gatehouse and plaster facade GLBs. The turtle eye blinks on the arcade 130-tick cycle, town doors swing with the 94-tick entrance, and Progress 5312 blends daylight into the palette-105 orange-pink sunset over 150 ticks.

On Stage 1 in Live 3D, a full 3D wilderness and burning-village kit replaces the 2D backdrop. The backdrop walls sit low enough for an open sky: bright blue over the wilderness, then a golden-peach and twilight-lavender sunset over the burning village. Walkable ground follows the arcade HeightMap: the raised cliff is the real `4816` ledge with sculpted 48-unit rocky wall and end-cap GLBs, and the Bad Brothers arena stays flat at `4864`. Floor colour, normals and roughness come from upscaled Stage 1 arcade panel crops: pebble woodland dirt, village cobbles, stone-bridge paving and rocky cliff faces. Those floors keep the original painted colours under Live 3D lighting, with the derived normals still catching sun, firelight and character shadows. Dropped magic potions and roast meat draw as 3D props on top of that floor, and remaining gameplay sprites stay composited above the opaque world. The carved granite Turtle Village tombstone stands at its arcade backdrop position after the cliff descent. Outdoor hemisphere ambient mixes sky light from above with warm ground bounce from below, while a directional sun and the cottage fire point lights keep the fighters dimensional. The kit uses PBR maps, glTF emissive flames and windows, and up to twelve dynamic point lights so cottage fires, fire piles, magic and dragon breath light both the ground and the fighters. Characters and Stage 1 props share hardware depth, and fighters cast PCF shadows onto the 3D ground. F8 toggles the Stage 1, Stage 2 and Camp 3D worlds.

Stages 1–3 each hide one interactive rune puzzle chest. Live 3D draws the rigged `props/rune_puzzle_chest.glb` on the HeightMap floor at 25% of its authored arcade height, with a pulsing golden point light. The `ChestRig` plays the baked `Closed` clip while the puzzle is locked. Solving the puzzle plays the 0.8 s `Open` lid swing, bursts a warm gold light from inside the chest, then holds the `Opened` pose so the coin and gem pile stays visible. Classic and HD Modern draw a matching compact chest indicator, including the opened lid once solved. Stand close and press Attack or Jump to open the rune puzzle. Stage 1 is a 3×3 Lights-Out grid, Stage 2 is a four-rune Mastermind lock, and Stage 3 is a rotating conduit that ends in the birthday chest.

When Ido (Ax Battler) casts magic at levels 1–4, Live 3D flies `props/psychedelic_stealth_bomber.glb` across the upper playfield. The cruise stays on screen for about 3.2–4.0 seconds, eases through the middle of the pass, and holds a slight camera-facing tilt so the `REMOVE BEFORE FLIGHT` banner stays readable below the HUD. The pass keeps the original spell damage, hit frames and duration. The flying wing shows its psychedelic colours, casts a matching ground shadow, drops a level-scaled bomb salvo along the glide, and plays a procedural Doppler whoosh that lasts for the flyby plus explosion thumps. Classic and HD Modern draw the same airstrike from the shared controller as a flying-wing silhouette, sweeping shadow and blasts.

Drop replacement `.glb` files into `Assets/3D/` or `%AppData%/GoldenAxe/GoldenAxe/3D/` and keep the names in `manifest.json`. Lookups are cached; the renderer does not hit the disk every frame.

## Higher resolution color maps

Single-material models accept a sibling PNG named after the GLB. For example, place `characters/tyris.baseColor.png` in a 3D asset root. The loader accepts up to 4096×4096 and 80 MiB encoded. Restart after changing a map. A bad override falls back to the original. For multi-material assets, re-export the GLB.

Start with a 2K color map from the original source, using the same UV layout with padding around islands. Preserve the original normal and metal/roughness maps. Check the result at the gameplay camera before increasing resolution further. Doubling both dimensions quadruples base-level storage. The GPU shares repeated images per color space and generates mipmaps. Only albedo and emissive textures use sRGB decoding.

## Measuring changes

Run the explicit benchmark separately from the automatic suite.

```sh
dotnet test GoldenAxe.Tests/GoldenAxe.Tests.csproj -c Release --filter "FullyQualifiedName=GoldenAxe.Tests.Live3DWorldPassTests.BenchmarkStage1" --logger "console;verbosity=normal"
```

The benchmark holds three autoplay checkpoints fixed and includes the F8 comparison in the village. Each configuration warms up for 25 frames and records 100 samples by default. Set `GOLDENAXE_BENCH_FRAMES` to change the sample count or `GOLDENAXE_BENCH_QUALITY` to a comma-separated subset. The test prints the path to the CSV and sibling reference PNGs under the NUnit work directory. The direct path waits for GPU completion using a test framebuffer. Neither path measures display refresh, window composition, audio or simulation. Compare the same machine, preset and scene across builds.

The ordinary suite includes coverage, trajectory and pose checks and a five-checkpoint Stage 1 walkthrough. Expensive showcase and hardware timing tests can be selected by full method name.
