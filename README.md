[![GitHub Repo stars](https://img.shields.io/github/stars/ShaniN78/GoldenAxe?style=social&label=Star)](https://github.com/ShaniN78/GoldenAxe/stargazers)

# Golden Axe

**Ride a dragon, steal back your potions and take on Death Adder.** Play the 1989 arcade campaign as Ax Battler, Tyris Flare or Gilius Thunderhead in a native C# desktop app for Windows, macOS and Linux, plus a WebAssembly browser build. The original pixel art, music and sound effects are here, with Live 3D, HD Modern, and the classic CRT presentation.

This repository is [ShaniN78/GoldenAxe](https://github.com/ShaniN78/GoldenAxe), a fork of Dean Edis’s C# recreation at [deanthecoder/GoldenAxe](https://github.com/deanthecoder/GoldenAxe). Dean built the authentic campaign, the post-processing extras, and the original desktop app. This fork keeps that game and adds a real-time Live 3D renderer, HD Modern presentation, and a custom HD asset pipeline.

![Tyris rides a red dragon and fires at an enemy in the forest](img/dragon-ride.webp)

## Play / Getting Started

### Build and run from source

You need the **.NET 10 SDK** and **Git**. `DTC.Core` and `Installer` are git submodules, so clone with a recursive / deep checkout:

```sh
git clone --recurse-submodules https://github.com/ShaniN78/GoldenAxe.git
cd GoldenAxe
```

If the repository was cloned without submodules, or after pulling new commits, initialize and update them with:

```sh
git submodule update --init --recursive
```

**Use Release mode** for the best rendering and audio performance.

```sh
dotnet run -c Release --project GoldenAxe
```

Run the test suite with:

```sh
dotnet test GoldenAxe.sln -c Release
```

This fork currently ships from source. Dean’s original project still publishes classic Windows, Mac and Linux binaries at [deanthecoder/GoldenAxe releases](https://github.com/deanthecoder/GoldenAxe/releases/latest). Those downloads are Dean’s classic recreation. Build from source above for Live 3D and HD Modern.

Launch with `--mute` for quiet play. Leave the title screen idle for 15 seconds to watch a hero play. Press Attack during autoplay to return to the title.

### Build a standalone distributable

Use either of these methods to produce a self-contained copy that runs on another computer without installing .NET. A local publish needs the same clone, submodules, and .NET 10 SDK as **Build and run from source**.

**Local portable folder (zip and share).** From the repository root, publish a Windows x64 folder:

```sh
dotnet publish GoldenAxe/GoldenAxe.csproj -c Release -r win-x64 --self-contained true -o dist/GoldenAxe-win-x64
```

For other platforms, use the same command with `-r osx-arm64`, `-r osx-x64`, or `-r linux-x64`, and a matching `-o` folder. `GoldenAxe.csproj` automatically bundles `Assets/GoldenAxe`, `Assets/HD`, and `Assets/3D` into the publish output. Zip that output folder (for example `dist/GoldenAxe-win-x64`) and share it. The recipient unzips it and runs `GoldenAxe.exe` on Windows, or `./GoldenAxe` on macOS and Linux. No .NET install is required.

**Full installer / GitHub Release via GitHub Actions.** The existing **Installers** workflow ([`.github/workflows/installers.yml`](.github/workflows/installers.yml)) can be triggered manually from the repository's **Actions** tab (`workflow_dispatch`). It builds the Windows installer, macOS DMGs, and Linux archive, and can optionally publish a GitHub Release.

### Picture modes

The desktop window starts in **Live 3D** at Balanced quality. The HD screen stays playable while models decode. Use **F10** for quality and **F11** for the active GPU and FPS. Press **F2** to cycle Classic CRT → Classic Original → HD Modern → Live 3D. Press **F1** for Help & Shortcuts.

- **Live 3D (default).** Real-time PBR renderer with Cook-Torrance GGX lighting, `baseColor` / normal / metallic-roughness maps, ACES tone mapping, optional PCF shadows and 4× MSAA, and GPU linear-blend skinning. The full cast and mounts play Blender-baked animation clips: heroes, enemies, bosses, villagers, Chicken Leg, Blue Dragon and Red Dragon. A dedicated background audio pump keeps music running without stutter. If the GPU path is missing or draws an empty frame, a software 3D rasterizer keeps the models visible. Press **F7** for the live camera tuner.
- **HD Modern (`1280×896`).** Edge-aware upscaling of the 320×224 arcade frame, soft bloom on fire and magic, dynamic firelight and magic point lights, particles, and the custom HD asset pipeline in [docs/HD_ASSET_PIPELINE.md](docs/HD_ASSET_PIPELINE.md).
- **Classic CRT.** Softens horizontal pixel transitions and adds scanlines plus subtle RGB phosphor stripes. The effect fades out at small window sizes to avoid banding.
- **Classic Original.** Unfiltered arcade pixels.

Gameplay, hitboxes and audio stay on the classic 320×224 frame in every picture mode. See [docs/LIVE_3D.md](docs/LIVE_3D.md) for Live 3D details.

## What Dean added

Dean’s original recreation kept the graphics and behaviour authentic, then added visual extras that complement the arcade game:

- **Firelight and lightning.** The ground glows red beneath Tyris’s dragon and slowly cools after the flame passes. Gilius’s lightning cages light up each enemy they catch.
- **Moving shadows.** Fighters cast long shadows across the scenery. Circle the campfire and your shadow swings around with you, darkest at your feet.
- **Transparency and softer sprite edges.** You can see the scenery through a sword swipe. A little of the background shows through the black outlines of the fighters, while the detail inside each sprite stays crisp.
- **Particle effects.** Blue sparks drift up from potions, and smoke curls up behind dragon fire. Skeletons break through the earth in a plume of dust that drifts with the wind. When Death Adder’s axe lands, the blood spatters and stays on the stone.
- **Smoother palette transitions.** Green creeps into the trees as you cross the first forest. Later, the sky over the eagle’s back fades from blue to peach.
- **Full-campaign autoplay.** Leave the title running and watch the hero break out of a crowd, pick a moment to spend potions and take on Death Adder.
- **A little company at camp.** While the thieves make off with your potions, a frog goes hopping past the sleeping party.
- **A gentler camera** follows the action over ledges and bridges.
- **A glint on the water** catches the swell beneath Turtle Village.

Live 3D and HD Modern keep those extras and add stage lighting, impact and magic point lights, and pooled particle effects. Press **F6** to compare with those effects off.

## In motion

![Tyris calls down a dragon that breathes fire across the battlefield](img/tyris-dragon.webp)

![Projected fighter shadows on the arcade scenery](img/shadows.gif)

![Highlights travelling across the water beneath Turtle Village](img/turtle-surf.gif)

## Meanwhile, at camp…

Dean found this hopping animation in the original Golden Axe ROM. As far as he could tell, the arcade game never used it, so camp now has a frog.

![A frog hops behind the sleeping dwarf as thieves arrive at camp](img/golden-axe-camp-frog.gif)

## Controls and difficulty

Press a key or any face button on a connected gamepad to start. At the skull, move left or right to rotate the heroes and up or down to choose Easy, Arcade, or Hard, then press Attack to confirm both. Arcade is the default. Easy gives four health bars, reduces enemy health by 25%, and prevents camp thieves from stealing your potions. Arcade and Hard give three health bars. Hard increases enemy health by 25%. Difficulty is included in saved games.

| Action | Player 1 keyboard | Player 2 keyboard | Gamepad |
| --- | --- | --- | --- |
| Move | Arrow keys | W A S D | D-pad or left stick |
| Run | Double-tap Left or Right | Double-tap A or D | Double-tap left or right on the D-pad or stick |
| Attack, choose a hero, advance dialogue or skip the map | P or Numpad 1 (Ctrl still works) | F | Left face button (Xbox X / PlayStation □) |
| Jump | O or Numpad 2 (Space still works) | G | Top face button (Y / △) |
| Cast magic | I or Numpad 3 (Tab still works) | H | Right face button (B / ○) |
| Dismount | Shift + O or Shift + Space | Shift + G | Left shoulder + Jump |
| Start / join / continue | Enter or 1 | 2 or Right Shift | Start |
| Show / hide Help & Shortcuts | F1 | — |
| Cycle Classic CRT, Classic Original, HD Modern, and Live 3D | F2 (Fn + F2 on some Macs) | — |
| Toggle HD Modern and the last classic mode | F3 | — |
| Toggle Live 3D and the previous picture mode | F4 | — |
| Live 3D: toggle hitbox overlay. Classic and HD: save the start of the current area | F5 | — |
| Toggle Lighting & VFX on Live 3D and HD Modern | F6 | — |
| Toggle the Live 3D Camera Tuner | F7 | — |
| Toggle fullscreen | Alt + Enter (Windows/Linux), Command + Return (Mac) | — |
| Pause or resume | Esc or Pause | Start / Options on gamepad 1 |
| Toggle friendly fire | F12 | — |
| Load the saved area | F9 | — |
| Toggle Stage 1 / Camp 3D environment | F8 | — |
| Cycle Live 3D quality | F10 | — |
| Show FPS and GPU | F11 | — |
| Return from hero selection to the title | Esc | Back / View / Create |

While the F7 Camera Tuner is on in Live 3D: **I/K** pitch ±1°, **J/L** yaw ±2°, **U/O** scale ±0.05, **Y/H** foot Y ±2px, **R** reset.

Plug in a controller at any time. Its name appears briefly in the corner. Gamepad 1 controls Player 1 and gamepad 2 controls Player 2. If only one pad is connected, it stays on Player 1 and Player 2 can still use the keyboard. Friendly fire is on by default, matching the arcade, and F12 toggles it.

For USB controllers without an SDL mapping, try buttons 1, 2 and 3 for attack, magic and jump. Button 5 acts as the left shoulder. Back and Start use buttons 7 and 8, or 9 and 10 on controllers with ten or more buttons. Physical labels vary by model.

There is one save slot. In Classic CRT, Classic Original and HD Modern, **F5** works during play or while paused and keeps the health, lives and potions you had when you entered the area. **SAVED** briefly appears when the save succeeds. Saving in camp records the start of the area you just finished. In Live 3D, **F5** toggles the hitbox and foot-anchor overlay; switch to a classic or HD mode to save. **F9** works on any screen and replaces the current game without asking.

### If macOS blocks a downloaded copy on first launch

These steps apply to a copy downloaded from [Dean’s original GitHub Releases](https://github.com/deanthecoder/GoldenAxe/releases/latest), and only if you trust the download.

1. Try opening Golden Axe from **Applications**.
2. If macOS says it can't verify the developer or check the app for malicious software, dismiss the alert. Open **System Settings → Privacy & Security**, scroll to **Security**, and click **Open Anyway** for Golden Axe.
3. Confirm the prompt and authenticate if asked. This allows this copy of the app without turning off Gatekeeper. If **Open Anyway** isn't shown, try opening the app again and return to Settings. The button is only available for about an hour after an attempt.

If macOS says the app **will damage your computer** or that it **is damaged**, don't override the warning. See [Apple's guide to opening apps safely](https://support.apple.com/en-gb/102445).

## Play in a browser

Thanks to [Kris Henriksen](https://github.com/krishenriksen), you can also run Golden Axe in a browser. The browser build uses the same C# campaign code as the desktop version, compiled to WebAssembly, and presents the classic frame with CRT scanlines.

You’ll need to host it yourself. If you have Docker, clone this repository and run the following command from the project folder.

```sh
docker compose up -d --build
```

Open [localhost:8088](http://localhost:8088/), click **Play**, then press **S** at the title screen. On a touchscreen, tap **Attack**.

- Use the keyboard controls above, the on-screen buttons or a standard gamepad. Gamepads need localhost or HTTPS.
- Use **Fullscreen** to fill the screen and **CRT** or **F2** to toggle scanlines.
- **Save** and **Load** use one checkpoint per browser profile and site address. Clearing site data removes it.

Docker exposes port 8088 on all network interfaces. Keep it on a private network. To play on another device, open the host computer’s LAN address on port 8088. Run `docker compose down` to stop the server.

### Build without Docker

Install the .NET 10 SDK, Python 3 with Pillow, and Node.js. The browser project uses the game sources and existing assets directly. It does not require the desktop submodules. Run these commands from the project folder.

```sh
python3 Browser/pack.py
dotnet publish Browser/Browser.csproj -c Release -o dist
python3 -m http.server 8088 --bind 127.0.0.1 --directory dist/wwwroot
```

Open [the local game](http://127.0.0.1:8088/). To use another web server, serve the contents of `dist/wwwroot` and set the MIME type for `.wasm` to `application/wasm`. The packer converts PNGs and decompresses Brotli data before compilation. Run it again after changing the assets. See the [asset notice](GoldenAxe/Assets/GoldenAxe/NOTICE.txt) for credits and usage information.

## Dean’s other projects

Dean first built Golden Axe as a playable screensaver for [G33kShell](https://github.com/deanthecoder/G33kShell).

He also rebuilt Wolfenstein 3D in C# as [Wolfenshine](https://github.com/deanthecoder/Wolfenshine), with many post-processing effects.

[![The same Wolfenshine corridor split diagonally between enhanced lighting and the original-style renderer](img/wolfenshine-comparison.png)](https://github.com/deanthecoder/Wolfenshine)

## Copyright & Disclaimer

Golden Axe and all associated characters, artwork, music, sound effects and trademarks are the property of SEGA and their respective rights holders.

This is a personal, non-commercial project created for educational purposes and out of a lifelong appreciation for the original arcade game.

This unofficial project is not affiliated with, endorsed by or sponsored by SEGA. No ownership of the original game assets is claimed.

## Credits

Thank you to **Dean Edis** ([deanthecoder/GoldenAxe](https://github.com/deanthecoder/GoldenAxe)) for the original C# recreation of the Golden Axe arcade campaign, including the authentic simulation, post-processing extras, desktop app, and much of the documentation this fork still builds on.

Thank you to **atomic14** for documenting the System 16B arcade data. The campaign targets the US set 6 release. Golden Axe, its artwork, music and sound effects belong to Sega. The code license below applies to the source.

[atomic14’s Golden Axe project](https://github.com/atomic14/golden-axe)

Dean built the original recreation with some help from OpenAI Codex.

## License

Licensed under the MIT License. See [LICENSE](LICENSE) for details.
