# Live 3D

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
| **F7** | Toggle the Live 3D Camera Tuner. While it is on: I/K pitch ±1°, J/L yaw ±2°, U/O scale ±0.05, Y/H foot Y ±2px, R reset. |
| **F8** | In Live 3D on Stage 1, toggle the full 3D wilderness / burning-village environment. On by default. Stages 2–5 and Camp keep the 2D backdrop. |
| **F9** | Load the saved area |

## What Live 3D draws

Live 3D draws the full combat cast from `Assets/3D/characters/` and `Assets/3D/weapons/`:

- Heroes: Ido, Tyris, Gilius
- Enemies: Heninger, Longmoan, Amazon, Skeleton, Armoured Skeleton, Knight, Bad Brother, Thief Gnome, Death Adder
- Civilians: Alex, Turtle Village man, woman, boy and girl, Stage 1 ambush soldier (Heninger rig)
- Castle rescue: King and Princess
- Mounts: Chicken Leg, Blue Dragon, Red Dragon

Palette variants reuse the same rig with a tint. Clay / petrified bodies switch to a desaturated stone material. Each `.glb` carries lossless PNG `baseColor`, `normal` and `metallicRoughness` textures: 2048×2048 on Ido and 1024×1024 on the rest of the cast. Both the OpenGL/GLES shader and the CPU rasterizer sample those maps with the mesh UVs. Missing channels fall back to a white albedo, a flat tangent-space normal `(0.5, 0.5, 1.0)` and a default metallic/roughness texel.

Every humanoid and mount plays Blender-baked glTF clips. Combat heroes and enemies use `Idle`, `Walk`, `Run`, `Jump`, `Attack`, `JumpAttack`, `Dash`, `Magic`, `Hurt` and `Sleep`. Villagers and castle royalty use `Idle`, `Walk`, `Run`, `Cry`, `Hurt` and `Sleep`. The thief uses `Idle`, `Walk`, `Run`, `Jump`, `Hurt` and `Sleep`. Chicken Leg, Blue Dragon and Red Dragon use `Idle`, `Walk`, `Run`, `Attack` and `Hurt`. Crying or kneeling villagers play `Cry`, panicked fleeing plays `Run`, Chicken Leg's tail-whip plays `Attack`, and dragon fire-breath plays `Attack`. Live 3D falls back to a short procedural pose only when a model lacks the requested clip, such as a seated rider with no `Ride` clip. Active sword and axe strikes still draw a metallic crescent slash trail on both the GPU and CPU Live 3D paths. The Blue Dragon keeps its 75-joint quadruped rig; the Red Dragon uses a dedicated 22-bone rig.

When a hero or enemy rides a Chicken Leg, Blue Dragon or Red Dragon, Live 3D draws the 3D rider in a seated pose on the 3D mount. The arcade rider overlay — both the classic sprite and any HD replacement — stays hidden for that pair. Classic and HD Modern keep drawing the original mounted sprites.

All Meshy/Mixamo biped rigs, civilians, castle royals, Chicken Leg and both dragons face +Z. Live 3D yaws that front ±25° so right-facing and left-facing characters turn in 3D; the mesh is never mirrored on X, so the anatomical weapon arm stays on the correct side. Feet stay on the oblique arcade lane. Local body geometry is drawn from a near-eye-level hero camera at pitch 9°, scale 1.55 and foot Y 0. Press R in the F7 Camera Tuner to restore those values.

Defeated bodies freeze on the ground, drop their weapon beside them, follow the arcade dying blink (`TickCount % 4 < 2` hides the sprite), and fade into the classic stone discoloration over 120 ticks. Live 3D draws actors back-to-front by ground lane and gives each actor a non-overlapping depth band so a closer fighter covers one farther back. Lying corpses stay in a background band so they never hide a standing hero. Collapsed Alex keeps the kneeling sob pose and a light shoulder heave instead of freezing as a flat body.

Weapons attach to the posed `mixamorig:RightHand` palm. Each Meshy weapon is centred on its mesh origin with the handle at -Y, so the binder seats the handle centroid on the skinned palm vertex centroid and aims the blade or hammer head out through the knuckles. Skeleton, Armoured Skeleton and Knight also carry `enemy_shield.glb` on the left forearm.

Live 3D shading uses Cook-Torrance GGX with a warm key sun, cool sky/ground hemisphere fill, a controlled rim, ACES filmic tone mapping and linear-to-sRGB encoding. Metallic steel also samples a procedural sky/horizon/ground specular environment along the reflected view vector, scaled by roughness and Fresnel, so blades and buckles read as polished silver while matte skin stays warm. The 1024×1024 shadow map is sampled with slope-scaled PCF so characters self-shadow under the chin, chest and arms. The GPU path draws into a 4× MSAA framebuffer when the driver allows it, then resolves for compositing. Character interiors stay opaque; anti-aliased edges and the elliptical contact shadow keep partial alpha.

Feet use the same `Game.Project` formula as the arcade sprites. `foreground-priority` tiles still cover 3D characters.

Live 3D and HD Modern share a presentation lighting rig and a 1024-particle overlay. Stage palettes, torch flicker, impact flashes, magic bursts and dragon breath light the 3D models and wash the HD frame. Classic 320×224 output stays untouched. F6 turns the lighting and particles off for an A/B comparison.

On Stage 1 in Live 3D, a full 3D wilderness and burning-village kit replaces the 2D backdrop. The backdrop walls sit low enough for an open sky: bright blue over the wilderness, then a golden-peach and twilight-lavender sunset over the burning village. Walkable ground follows the arcade HeightMap: the raised cliff is the real `4816` ledge with sculpted 48-unit rocky wall and end-cap GLBs, and the Bad Brothers arena stays flat at `4864`. Dropped magic potions and roast meat draw as 3D props on top of that floor, and remaining gameplay sprites stay composited above the opaque world. The carved granite Turtle Village tombstone stands at its arcade backdrop position after the cliff descent. Outdoor hemisphere ambient mixes sky light from above with warm ground bounce from below, while a directional sun and the cottage fire point lights keep the fighters dimensional. The kit uses PBR maps, glTF emissive flames and windows, and up to twelve dynamic point lights so cottage fires, fire piles, magic and dragon breath light both the ground and the fighters. Characters and Stage 1 props share hardware depth, and fighters cast PCF shadows onto the 3D ground. F8 toggles that Stage 1 world.

Drop replacement `.glb` files into `Assets/3D/` or `%AppData%/GoldenAxe/GoldenAxe/3D/` and keep the names in `manifest.json`. Lookups are cached; the renderer does not hit the disk every frame.
