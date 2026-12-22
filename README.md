[![Twitter URL](https://img.shields.io/twitter/url/https/twitter.com/deanthecoder.svg?style=social&label=Follow%20%40deanthecoder)](https://twitter.com/deanthecoder) [![GitHub Repo stars](https://img.shields.io/github/stars/deanthecoder/GoldenAxe?style=social&label=Star)](https://github.com/deanthecoder/GoldenAxe/stargazers)

# Golden Axe

**Ride a dragon, steal back your potions and take on Death Adder.** Play the 1989 arcade campaign as Ax Battler, Tyris Flare or Gilius Thunderhead in a native C# recreation for Windows, Mac and Linux. The original pixel art, music and sound effects are here, with post-processing effects not possible in the original.

As a kid I loved this game, literally spending hours watching people play at the arcade whilst I rationed out my limited money so I could play it myself. Even watching the auto-play was exciting.

My aim was to keep the graphics and behaviour authentic, but with extra touches to complement the game. There's no 'upscaled' sprites, but there are many visual tweaks and improvements made throughout.

![Tyris rides a red dragon and fires at an enemy in the forest](img/dragon-ride.webp)

## What I added

- **Firelight and lightning.** The ground glows red beneath Tyris’s dragon and slowly cools after the flame passes. Gilius’s lightning cages light up each enemy they catch.
- **Moving shadows.** Fighters cast long shadows across the scenery. Circle the campfire and your shadow swings around with you, darkest at your feet.
- **Transparency and softer sprite edges.** You can see the scenery through a sword swipe. A little of the background shows through the black outlines of the fighters, while the detail inside each sprite stays crisp.
- **Particle effects.** Blue sparks drift up from potions, and smoke curls up behind dragon fire. Skeletons break through the earth in a plume of dust that drifts with the wind. When Death Adder’s axe lands, the blood spatters and stays on the stone.
- **Smoother palette transitions.** Green creeps into the trees as you cross the first forest. Later, the sky over the eagle’s back fades from blue to peach.
- **Full-campaign autoplay.** Leave the title running and watch the hero break out of a crowd, pick a moment to spend potions and take on Death Adder.
- **A little company at camp.** While the thieves make off with your potions, a frog goes hopping past the sleeping party.
- **A gentler camera** follows the action over ledges and bridges.
- **A glint on the water** catches the swell beneath Turtle Village.

## In motion

![Tyris calls down a dragon that breathes fire across the battlefield](img/tyris-dragon.webp)

![Projected fighter shadows on the arcade scenery](img/shadows.gif)

![Highlights travelling across the water beneath Turtle Village](img/turtle-surf.gif)

## Meanwhile, at camp…

I found this little chap’s hopping animation in the original Golden Axe ROM. As far as I can tell, the arcade game never used it. I thought camp would be more fun with a frog, so here he is.

![A frog hops behind the sleeping dwarf as thieves arrive at camp](img/golden-axe-camp-frog.gif)

## Play Golden Axe

[Download Golden Axe](https://github.com/deanthecoder/GoldenAxe/releases/latest)

- **Windows x64** — Run the installer or unzip the portable version.
- **Mac** — Open the disk image for Apple Silicon or Intel and drag Golden Axe into Applications.
- **Linux x64** — Extract the archive and run `./GoldenAxe` from the extracted folder.

### Controls and difficulty

Press a key or any face button on a connected gamepad to start. At the skull, move left or right to rotate the heroes and up or down to choose Easy, Arcade, or Hard, then press Attack to confirm both. Arcade is the default. Easy gives four health bars, reduces enemy health by 25%, and prevents camp thieves from stealing your potions. Arcade and Hard give three health bars. Hard increases enemy health by 25%. Difficulty is included in saved games.

| Action | Keyboard | Gamepad |
| --- | --- | --- |
| Move | Arrow keys | D-pad or left stick |
| Run | Double-tap Left or Right | Double-tap left or right on the D-pad or stick |
| Attack, choose a hero, advance dialogue or skip the map | Ctrl or S | Left face button (Xbox X / PlayStation □) |
| Jump | Space or D | Top face button (Y / △) |
| Cast magic | Tab or A | Right face button (B / ○) |
| Dismount | Shift + Space or Shift + D | Left shoulder + Jump |
| Show / hide Help & Shortcuts | F1 | — |
| Cycle Classic CRT, Classic Original, HD Modern, and Live 3D | F2 (Fn + F2 on some Macs) | — |
| Toggle HD Modern and the last classic mode | F3 | — |
| Toggle Live 3D and the previous picture mode | F4 | — |
| Toggle Live 3D hitbox overlay (save in Classic/HD) | F5 | — |
| Toggle Lighting & VFX on Live 3D and HD Modern | F6 | — |
| Toggle the Live 3D Camera Tuner | F7 | — |
| Toggle fullscreen | Alt + Enter (Windows/Linux), Command + Return (Mac) | — |
| Pause or resume | P | Start / Options |
| Save the start of the current area | F5 | — |
| Load the saved area | F9 | — |
| Return from hero selection to the title | Esc | Back / View / Create |

Plug in a controller at any time. Its name appears briefly in the corner. If you have several connected, press a button or move the stick or D-pad on the one you want to use.

For USB controllers without an SDL mapping, try buttons 1, 2 and 3 for attack, magic and jump. Button 5 acts as the left shoulder. Back and Start use buttons 7 and 8, or 9 and 10 on controllers with ten or more buttons. Physical labels vary by model.

The window starts in Live 3D and draws the sculpted combat cast, civilians, castle-rescue royals, weapons, and Mixamo walk/run clips from `Assets/3D/`. If the GPU path is missing or draws an empty frame, a software 3D rasterizer keeps the models visible. If 3D cannot draw, the window falls back to HD Modern and the 2D sprites stay on screen. Live 3D and HD Modern add stage lighting, impact and magic point lights, and pooled particle effects. Press F6 to compare with those effects off. Press F1 for Help & Shortcuts. Classic CRT softens horizontal pixel transitions while adding scanlines and subtle RGB phosphor stripes. Original shows the unfiltered pixels. The effect fades out at small window sizes to avoid banding. HD Modern keeps that same 320×224 simulation and presents it at 1280×896 in true color: an edge-aware upscale, soft bloom on fire and magic, and any PNG you drop in `Assets/HD/` or the local HD folder. See [docs/HD_ASSET_PIPELINE.md](docs/HD_ASSET_PIPELINE.md) and [docs/LIVE_3D.md](docs/LIVE_3D.md). Gameplay, hitboxes and audio stay on the classic frame.

Leave the title screen idle for 15 seconds to watch a hero play. Press Attack during autoplay to return to the title. Launch with `--mute` for quiet play.

There is one save slot. F5 works during play or while paused and keeps the health, lives and potions you had when you entered the area. **SAVED** briefly appears when the save succeeds. Saving in camp records the start of the area you just finished. F9 works on any screen and replaces the current game without asking.

### If macOS blocks Golden Axe on first launch

Only use these steps for a copy you downloaded directly from [this project's GitHub Releases](https://github.com/deanthecoder/GoldenAxe/releases/latest), and only if you trust the download.

1. Try opening Golden Axe from **Applications**.
2. If macOS says it can't verify the developer or check the app for malicious software, dismiss the alert. Open **System Settings → Privacy & Security**, scroll to **Security**, and click **Open Anyway** for Golden Axe.
3. Confirm the prompt and authenticate if asked. This allows this copy of the app without turning off Gatekeeper. If **Open Anyway** isn't shown, try opening the app again and return to Settings. The button is only available for about an hour after an attempt.

If macOS says the app **will damage your computer** or that it **is damaged**, don't override the warning. See [Apple's guide to opening apps safely](https://support.apple.com/en-gb/102445).

## Play in a browser

Thanks to [Kris Henriksen](https://github.com/krishenriksen), you can also run Golden Axe in a browser. It uses the same C# game code as the desktop version, compiled to WebAssembly.

You’ll need to host it yourself. If you have Docker, download or clone this repository and run the following command from the project folder.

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

## A couple of my other projects

I first built Golden Axe as a playable screensaver for [G33kShell](https://github.com/deanthecoder/G33kShell).

I also rebuilt Wolfenstein 3D in C# as [Wolfenshine](https://github.com/deanthecoder/Wolfenshine), with many post-processing effects.

[![The same Wolfenshine corridor split diagonally between enhanced lighting and the original-style renderer](img/wolfenshine-comparison.png)](https://github.com/deanthecoder/Wolfenshine)

## Copyright & Disclaimer

Golden Axe and all associated characters, artwork, music, sound effects and trademarks are the property of SEGA and their respective rights holders.

This is a personal, non-commercial project created for educational purposes and out of a lifelong appreciation for the original arcade game.

This unofficial project is not affiliated with, endorsed by or sponsored by SEGA. No ownership of the original game assets is claimed.

## Credits

Thank you to **atomic14** for documenting the System 16B arcade data. The campaign targets the US set 6 release. Golden Axe, its artwork, music and sound effects belong to Sega. The code license below applies to the source.

[atomic14’s Golden Axe project](https://github.com/atomic14/golden-axe)

I built this recreation with some help from OpenAI Codex.

## License

Licensed under the MIT License. See [LICENSE](LICENSE) for details.
