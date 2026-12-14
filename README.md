# InkLink 🖋️🔗

**Tattoos for any humanoid VRChat avatar, placed on the body instead of on the texture.**

[![Add to VCC](https://img.shields.io/badge/Add%20to-VCC-2F80ED?logo=unity&logoColor=white)](https://xxashkaxx.github.io/InkLink/) [![Support InkLink on Ko-fi](https://img.shields.io/badge/Support%20InkLink-Ko--fi-FF5E5B?logo=ko-fi&logoColor=white)](https://ko-fi.com/xxashkaxx)

Pick a body part, drop in an image (or let the built-in AI Designer draw one), see it live on your avatar, and apply.
InkLink knows where every bit of skin sits on the body in 3D, so:

- tattoos **wrap around arms and legs** like a label on a bottle, and **follow curves** (chest, shoulders, butt) like a real transfer, without stretching
- sizes are in **real centimeters on the body**: move 3 cm up, rotate 20°, make it 12 cm wide
- it works on **any humanoid avatar** with no setup, because every humanoid avatar shares the same bone layout
- tattoos stay **sharp up close**: the *Tattoo layer* output uses your image at full resolution, independent of the skin texture
- your **original files are never touched**: InkLink writes its own copies, and one click puts the original back

> **Status: 0.2 preview.** Placement, sharp tattoo layers and the AI Designer work. Feedback is very welcome, see [Feedback](#feedback).

<!-- Screenshots: docs/ folder, added soon -->

---

## Contents

- [Install](#install)
- [Your first tattoo](#your-first-tattoo)
- [All settings](#all-settings)
- [🐍 Path shape: snakes, vines and chains](#-path-shape-snakes-vines-and-chains-over-the-whole-body)
- [Output: Tattoo layer vs. painted into the skin](#output-tattoo-layer-vs-painted-into-the-skin)
- [Glow & AudioLink](#glow--audiolink)
- [🎞 Animated tattoos](#-animated-tattoos)
- [AI Designer](#ai-designer) · [✍ Lettering with real fonts](#-lettering-with-real-fonts)
- [Good to know](#good-to-know)
- [Troubleshooting](#troubleshooting)
- [How it works](#how-it-works)
- [Roadmap](#roadmap) · [Feedback](#feedback) · [Credits](#credits) · [License](#license)

---

## Install

Requires **Unity 2022.3** (the VRChat version).

### Option A: VRChat Creator Companion (easiest)
1. **[➕ Add InkLink to VCC](https://xxashkaxx.github.io/InkLink/)** and click **Add to VCC** on that page. VCC opens and asks to add the repository: click **I Understand, Add Repository**.
   *Or by hand:* VCC → **Settings → Packages → Add Repository** → paste `https://xxashkaxx.github.io/InkLink/index.json` → **Add**.
2. In VCC open your avatar project with **Manage Project**, find **InkLink - Avatar Tattoo Tool** in the list and click **+** (add).
3. Open the project in Unity. You get updates the same way: VCC shows a newer version when one is out.

### Option B: Unity Package Manager (git URL)
1. Open your avatar project.
2. **Window → Package Manager → + → Add package from git URL…**
3. Paste `https://github.com/xXAshkaXx/InkLink.git` and click **Add**.

### Option C: Download
1. Download `dev.inklink.tattoo-x.y.z.zip` from the [latest release](https://github.com/xXAshkaXx/InkLink/releases/latest).
2. Make a folder **`Packages/InkLink`** in your project and unzip it there, so you get `Packages/InkLink/package.json`.
3. Go back to Unity; it imports by itself.

---

## Your first tattoo

1. **Tools → InkLink → Tattoo Studio**.
2. Drag your **avatar** (the root object with the Animator) into **Avatar**. InkLink guesses the **Body mesh**; change it if it picked the wrong one.
3. Click **New** next to **Project**. Your tattoo setup is saved in `Assets/InkLink/<avatar>/`, so you can come back to it later.
4. Check **Skin material**: it should be the slot with the skin (InkLink picks the one with the biggest texture).
5. Click **+ Add tattoo**, drop a **PNG** into **Image** (a transparent background works best), or press **✨ AI** to generate one.
6. Choose a **Body part** and a **Shape**, then place it **right on the avatar in the Scene view**: drag the **white ball** to slide it over the skin, the **orange ring** to rotate it and the **blue square** to resize it (Ctrl+Z undoes). The sliders still work for fine-tuning.
7. Tick **Tattoo layer (sharpest)** for the best quality (PC avatars), then **Apply to avatar**. Upload as usual.

Forgot to Apply? The button turns orange (**⚠ Apply to avatar**) whenever something changed, and the VRChat SDK's **Upload** asks whether to apply the tattoos first.

To go back, click **Restore original**. To change something later, open the project, edit and **Apply** again; InkLink overwrites only its own files.

New here? The **Getting started** checklist at the top of the window shows the next step and warns you early if something is missing (e.g. VRCFury for in-game toggles).

**Tip:** **Hide clothes while editing** hides everything except the body in the Scene view (nothing is saved), and **↶ Back / ↷ Forward** undo and redo every change. **View: Front · Back · Left · Right · 🎯 Tattoo** turns the Scene camera around the avatar, or jumps straight to the selected tattoo - no more orbiting to check a back piece.

---

## Presets: reuse and share tattoos

- **💾 Save as preset** saves *this tattoo* or *all tattoos* with every setting (image, body part, place, size, glow…) to `Assets/InkLink/Presets`.
- **📂 Add from preset** puts them on the avatar you're working on, in one click. Placement is stored per body part, so it carries over to other avatars. Path tattoos keep their clicked points; check them on a different body.
- **📂 Add from preset → Share a preset (.unitypackage)** exports the preset with its images, ready to send to a friend who has InkLink.

---

## All settings

Every setting has a **↺** button that resets it to its default.

### Placement

| Setting | What it does |
|---|---|
| **Body part** | Where on the body. Torso spots (*Chest (front)*, *Upper back*, *Belly*, *Lower back*, *Hips*, *Sides*…) also set the right side of the body for you. Arms, legs, hands, feet, neck and head are listed by name. |
| **Shape** | **Wrap**: around a limb or the torso like a bottle label. **Flat**: straight projection from one direction. **Conform**: unfolds over the skin like a real transfer, with no stretching on curves (breasts, shoulders, butt, back). **Path**: click points on the body and the tattoo follows them over the skin across body parts, e.g. a snake from the ankle winding up to the neck See [Path shape](#-path-shape-snakes-vines-and-chains-over-the-whole-body). |
| **Along** | Position along the body part, in bone lengths: 0 = start (shoulder, hip, waist), 1 = end (elbow, knee, chest). |
| **Around** | 0° = front, 90° = avatar's right, 180° = back, −90° = left. |
| **Left / right**, **Up / down** | Slide the tattoo on the skin in centimeters. Use *Up / down* for big pieces that must reach far (e.g. a belly piece down to the feet). |
| **Scale** | Bigger or smaller, width and height together (up to 25×). |
| **Width / Height** | Size on the body in cm. Height 0 = keep the image's proportions. |
| **Rotation** | Rotate on the skin. |
| **Mirror** | Flip the image left/right. |

### Look

| Setting | What it does |
|---|---|
| **Opacity** | How strong the ink is. |
| **Brightness** | Lighter or darker ink. Note: VRChat worlds are usually brighter than the Unity scene. |
| **Tint** | Colour the ink. |
| **Edge fade** | Softly fades the left/right edges, so wrapped ends blend into each other. |
| **Keep wrapping (no seam)** | *Wrap only.* A tattoo wider than the limb keeps wrapping round and overlaps itself, so there is no seam. Off = one turn, the ends meet at a seam. |

### Limits

| Setting | What it does |
|---|---|
| **Only this body part** | Paint only skin that moves with this body part, so a thigh tattoo doesn't leak onto the other leg or a hand. |
| **Spread to nearby parts** | 0 = only this part, 1 = the next part (knee/thigh for a shin tattoo), 2–4 = further, **5 = whole body**. Below 5 it never crosses to the opposite arm or leg. |
| **Stop at body centre** | Arm/leg tattoos stop at the body's centre line (e.g. between the legs). Off by default, because it can leave a hard edge. |

### Skin & output

| Setting | What it does |
|---|---|
| **Skin layers** | Extra textures on the skin material (old tattoos, skin decals, detail normals, wet/shine effects). ✔ = shown, empty = hidden. Hide anything that covers or blurs your tattoo. Layers whose name contains "tattoo" start hidden. |
| **Texture size** | Size of the saved skin texture: *Same as skin*, 2048 or 4096. |
| **Tattoo layer (sharpest)** | See [below](#output-tattoo-layer-vs-painted-into-the-skin). |
| **In-game menu toggles** | *Tattoo layer only, needs [VRCFury](https://vrcfury.com).* Apply adds a toggle for every tattoo to your avatar's menu, named like the tattoo (on by default, remembered). Glowing tattoos also get a *glow off* toggle. **Menu folder** = the folder name in the menu (anything you like, `A/B` for a sub-folder, empty = main menu). |
| **Also tattoo on** | *Tattoo layer only.* Other materials of the body mesh the tattoo may continue onto, e.g. the face/head. Off by default so eyes, mouth and nails stay clean. |
| **Sharp compression** | High-quality compression (BC7 on PC) for crisp lines. Twice the memory of normal compression. |

---

## 🐍 Path shape: snakes, vines and chains over the whole body

**Path** lets a tattoo follow a line **you draw on the body**, across as many body parts as you like: a snake that starts at the ankle, winds up the leg, over the butt, around the belly, between the breasts and ends with its head on the shoulder.

<p align="center">
  <img src="Docs~/path/snake-front.jpg" height="300" alt="A snake tattoo drawn with the Path shape, front view: it crosses the belly, goes between the breasts and over the shoulder">
  <img src="Docs~/path/snake-back.jpg" height="300" alt="The same snake from the back: it winds up the leg, over the butt and around the neck">
</p>

### 1. The right image

Path bends **one long, straight image** along your line. The bottom of the image goes to the **first** point, the top to the **last** one.

<p align="center">
  <img src="Docs~/path/snake-gemini.jpg" height="320" alt="A long vertical snake made with an image AI: head at the top, tail at the bottom">
  &nbsp;&nbsp;&nbsp;
  <img src="Docs~/path/snake-straight.png" height="320" alt="The same snake straightened, filling the whole width, transparent background">
</p>

| Works great | Avoid |
|---|---|
| **Tall and narrow** (e.g. 9:16 or longer), the design **runs from the bottom to the top** | A coiled, curled or round design: the coils are already *in* the picture, so they'd be bent a second time |
| The design **fills the whole width** of the image (left example: only ~12 % is snake, so you'd need a huge Width) | Lots of empty space left and right |
| **Transparent** (or plain white with *Remove white background* in the AI Designer) background | A grey or coloured background: it shows up wherever the strip bends |
| Head at the **top**, tail at the **bottom** | Head pointing sideways |

**Prompt that works** (any image AI, e.g. Gemini, or InkLink's AI Designer with *Shape: Tall*):

```
long straight snake seen from above, head at the top, tail at the bottom, the body fills the image from top to bottom,
tattoo design, bold black outlines, isolated on a plain white background
```

> 💡 Got a wiggly snake? It still works, but a straight one (right) gives a clean, even strip. Any image editor can straighten it, or ask in the [Issues](https://github.com/xXAshkaXx/InkLink/issues).

### 2. Draw the path

1. **+ Add tattoo**, pick the image, **Shape → Path**. Turn on **Live preview on the avatar**.
2. Press **✏ Draw the path on the body**.
3. In the **Scene view**, click on the skin **from the start (tail) to the end (head)**. The orange dot is the start, the pink one the end, a green line shows the path on the skin.
4. Press **Esc** (or **✔ Done drawing**).

Tips for good paths:
- A point every **10-20 cm** is plenty. Smoothness turns your clicks into round curves.
- Going **around a leg or the body**? Use 3-4 points per turn.
- Keep points **in order** and **not too close** to each other: a point placed "behind" the previous one makes the path fold back on itself (a hairpin), and the image falls apart there.
- In **creases** (cleavage, between the buttocks) the image has to fold over a deep valley and may show a tiny seam. Crossing a little higher, where the crease is shallower, looks cleanest.

### 3. Controls and shortcuts

| In the Scene view | What it does |
|---|---|
| **Click** on the skin (while drawing) | Add a point at the end of the path |
| **Drag** a point | Move it; it sticks back onto the skin under the mouse (works any time the path is shown, not only while drawing) |
| **Ctrl + click** a point | Delete that point |
| **Backspace** (while drawing) | Remove the last point |
| **Esc** or **Enter** (while drawing) | Done drawing |
| **Ctrl + Z / Ctrl + Y** (or **↶ Back / ↷ Forward**) | Undo / redo any change, points included |
| **Alt + drag**, **mouse wheel**, **F** | Unity's own camera: orbit, zoom, focus the selection. Zoom in close for precise points |

| In the InkLink window | What it does |
|---|---|
| **Remove last point** / **Reverse** / **Clear** | Edit the whole path. *Reverse* swaps start and end (head ↔ tail) |
| **Show the path in the Scene view** | Hide the green line and points once you're happy (drawing shows them again) |
| **Move whole path left / right, up / down** | Slide the whole path; all points move and snap back onto the skin |
| **Width** (× **Scale**) | How thick the strip is, in cm |
| **Smoothness** | 0 = exactly through your points (with corners), 1 = lazy round curves. 0.6-0.8 looks natural |
| **Repeat the image along the path** | On: a short seamless piece (a few scales, chain links, a vine segment) repeats over the whole length, with **Piece length** setting how long one piece is. Off: one image is stretched over the whole path (a complete snake with its own head and tail) |
| **Start image (tail)** / **End image (head)** | Optional. With *Repeat*, add a separate tail and head and the body repeats between them. Both should point **up** |

### 4. Good to know

- Everything else works on a Path too: **Glow & AudioLink** (a pulse running up the snake looks amazing with *Wave up*), **Tint**, **Opacity**, **Mirror**, menu toggles, layer order.
- The ink stays on the strip: it **never jumps** to the other thigh or the far side of a leg, even where they touch.
- The path is saved **relative to the avatar**, so moving the avatar in the scene is fine.
- Outfit toggles that squish the body (e.g. a "squish" blendshape under stockings) move the tattoos with the skin too: InkLink links the tattoo layer to all body blendshapes (needs VRCFury).

---

## Output: Tattoo layer vs. painted into the skin

| | **Tattoo layer** (recommended for PC) | **Painted into the skin** |
|---|---|---|
| Sharpness | Your image at **full resolution**, sharp even up close | Limited by the skin texture's resolution |
| How | A thin copy of the skin under the tattoo (**InkLink Tattoos** object, one child per tattoo, named like the tattoo). Same bones and blendshapes as the body, so it moves exactly like skin. | A new copy of the skin texture with the ink baked in |
| Lighting | Ink multiplies the lit skin underneath, so shading, shine and shadows stay exactly as they are | Same as the skin |
| Toggle in game | One menu toggle per tattoo, made for you (VRCFury) | No |
| Head / face | Can continue onto other materials (**Also tattoo on**) | Only the skin material |
| Quest / Android | Hidden (it uses a custom shader) | Works everywhere |

The Live preview always shows exactly what **Apply** will produce.

---

## Glow & AudioLink

Make a tattoo, or **only parts of it**, glow: steady, or pulsing to the music with **[AudioLink](https://github.com/llealloo/audiolink)**. Needs the **Tattoo layer** output (PC).

Open **✨ Glow & AudioLink** under the tattoo's settings and tick **Glow**.

| Setting | What it does |
|---|---|
| **Glowing part** | *Whole tattoo*, *Picked colours* or *Mask image*. |
| **Colours that glow** | *Picked colours.* Click a colour box, press the **eyedropper** and click a colour in the image preview, e.g. only the red eyes of a dragon. **+ Add colour** for more (up to 8). |
| **Colour tolerance** | How many shades around a picked colour also glow. |
| **Mask** | *Mask image.* A black & white image the same shape as the tattoo: white = glows. |
| **🖌 Paint zone** | In the colour picker window, switch to **Paint zone** and brush over the part that may glow (e.g. only the eyes): then the picked colours glow **only there**, the same colour elsewhere stays plain ink. Left = paint, right or Shift = erase, **Clear zone** = everywhere again. Works with *Whole tattoo* too. |
| **Glow colour** | *Ink colour* (the tattoo's own colours), *Custom*, *Color Chord* (follows the notes in the music, rainbow) or *World theme* (the world's AudioLink theme colour). |
| **Strength** | How bright the glow gets. |
| **Animate (AudioLink)** | Off = steady glow. On = the glow moves (with the music by default). |
| **Ignore music (just animate)** | The motion runs on its own and doesn't react to the music, e.g. a band that keeps travelling up. Works in every world, no AudioLink needed. |
| **Band** | Which part of the music: *Bass* (kicks), *Low mid*, *High mid*, *Treble* (hi-hats). |
| **Motion** | *Pulse* (flashes on the beat) · *Wave up / down / sideways / from centre* (the music flows through the tattoo) · *VU meter* (fills up with the loudness, like an equaliser bar) · *Sparkle* (twinkling sparks, more when loud - try Treble) · *Radar sweep* (a beam circles the tattoo) · *Strobe* (the whole glow flashes fast on the hits, like a club strobe) · *Strobe / glitch* (chopped bars on the kick, broken-neon flicker) · *Heartbeat* (tu-dum on every kick) · *Breathe* (slow, works without music) · *4 bands* (bass at the bottom … treble at the top, each zone on its own) · *Waveform* (the real sound wave runs across, like an oscilloscope). |
| **Speed** | How fast the motion runs: below 1 slower (down to almost standing still), above 1 faster. With *Ignore music* it also sets the tempo of *Pulse*, *Heartbeat*, *Strobe*… |
| **+ Add glow effect** | Another glow on the same tattoo with its own settings, e.g. pink waves going up and green pulsing on the bass. As many as you like. |
| **Glow when quiet** | How much it glows between beats, and in worlds without AudioLink. |

In Unity a fake 120 BPM beat plays on the live preview so you can see the effect; in VRChat the world's AudioLink drives it. No AudioLink in the world = the *Glow when quiet* level, nothing breaks.

---

## 🎞 Animated tattoos

Eyes that look around and blink, flames, a beating heart: a tattoo can play an animation right on the skin. Needs the **Tattoo layer** output (PC); painted into the skin it shows the first frame.

1. Open **🎞 Animation (GIF)** under the tattoo's settings.
2. **Make from GIF…** and pick a `.gif`, or **Make from a folder of images**: click one frame image in the Project window and every image in its folder becomes a frame (in name order).
3. GIF drawn on white? Tick **Remove white background** first.

| Setting | What it does |
|---|---|
| **Speed (frames/s)** | Read from the GIF; change it freely. |
| **Play** | *Loop* · *Back and forth* · *Now and then*: rests on the first frame and plays once at a random moment, e.g. eyes that glance aside or blink from time to time instead of looping like a robot. |
| **Pause (s)** | *Now and then*: the average rest between two plays. |

The frames are packed into one texture (up to 64 frames; longer GIFs are thinned out at the same speed) in `Assets/InkLink Tattoos/Animated`. No animator or parameters are added, and glow, glow zones and AudioLink work on top. In the Scene view the preview plays on its own; in VRChat everyone sees it move.

---

## AI Designer

Generate tattoo designs on your own PC: free, private, no account. Open it with **✨ AI** in Tattoo Studio or **Tools → InkLink → AI Designer**. A built-in **ⓘ How to use** guide is in the window.

1. Install [Stable Diffusion WebUI Forge](https://github.com/lllyasviel/stable-diffusion-webui-forge) or AUTOMATIC1111 and start it with **`--api`** (in `webui-user.bat`: `set COMMANDLINE_ARGS=--api`). Pick an **SDXL** model in its Checkpoint list; general SDXL models such as DreamShaper XL work well. Fast *Turbo / Lightning* models are detected and get the right settings automatically.
2. Press **Connect**.
3. Choose a **Style**: Traditional, Neo-traditional, Blackwork, Fine line, Japanese, Tribal, Graffiti/comic, Watercolor, Biomechanical, Dotwork/geometric, Cyberpunk/neon, Realism (black & grey), Chicano, Trash polka, Sketch, Ornamental/mandala, Anime/manga, Lettering or Custom.
4. Describe the design **in English**: *what* it shows, not *where* it goes ("dragon wrapped around a sword", "skull with roses and lightning").
5. Pick a **Shape** (*Tall* for sleeves, legs and spine pieces, *Wide* for chest and shoulders, *Path strip* for a seamless piece that repeats along a [Path](#-path-shape-snakes-vines-and-chains-over-the-whole-body): snake scales, chains, vines) and the number of **Variants**, then **Generate**.
6. Click the best one, then **Use as tattoo**. The white background is removed (ink-on-paper unmixing, so colours stay true), the image is cropped and saved to `Assets/InkLink Tattoos/AI`, and it's added to Tattoo Studio on the body part you're working on.

The AI draws a flat design, like a tattoo artist's paper stencil. Placing it on the body is InkLink's job. For really big pieces (leg → body → arm), generate 2–3 parts and place them as separate tattoos, like real artists do.

**Extra styles:** put LoRA files (e.g. from Civitai) into the server's `models/Lora` folder, press **Connect**, and choose them under **Style pack**.

**Your own colours:** every style that isn't black ink only has **🎨 Choose my own colours** under *Style*: pick 1–5 colours and the AI uses them. Black-only styles (Blackwork, Fine line, Tribal, Realism…) get coloured afterwards with **Tint** in Tattoo Studio.

### ✍ Lettering with real fonts

AI can't spell, so names and quotes are made with real fonts instead: open the **✍ Text (fonts)** tab of the AI Designer (no AI server needed).

- **Text** (Enter = new line) and any **font installed in Windows** (type part of the name into *Find font*), or a `.ttf/.otf` font file from your project. Free tattoo, gothic and graffiti fonts: e.g. dafont.com; install them (right-click → Install) and restart Unity.
- **Colour**, **Outline**, **Shadow**, **Letter spacing** and **Arc**: + bends the line up like lettering over a chest piece, − curves it down like a smile.
- Always spelled right, sharp, with a transparent background. **Use as tattoo** saves it to `Assets/InkLink Tattoos/Text` and adds it to Tattoo Studio.

---

## Good to know

- **Mirrored UVs.** Some avatars use one piece of texture for both sides (both arms, both legs). When painting into the skin, a tattoo there appears on **both sides**; InkLink warns you. The *Tattoo layer* doesn't have this problem.
- **Bodies split into several parts** that share one skin texture are handled automatically.
- **Poiyomi** (including locked materials), lilToon, Standard and other shaders work: InkLink only swaps the main texture of a material copy, and the tattoo layer has its own small shader.
- **Seams.** A flat image wrapped all the way round a body has to meet itself somewhere. *Keep wrapping* overlaps it instead, *Edge fade* softens it, and *Around* moves it somewhere less visible.
- Keep the avatar in its normal pose (T-pose or A-pose) while placing tattoos.

## Troubleshooting

| Problem | Fix |
|---|---|
| "needs a humanoid avatar" | Select the avatar's model (FBX) → **Rig** tab → Animation Type **Humanoid** → Apply. |
| Nothing shows in the preview | Check that **Skin material** is the skin slot and **Skin texture** is its main texture (`_MainTex`), and that **Live preview** is ticked. |
| Tattoo looks blurry | Tick **Tattoo layer (sharpest)**. When painting into the skin: **Texture size 4096** + **Sharp compression**. |
| Strange pattern/hexagons over the tattoo | Hide the skin layer that causes it under **Skin layers**. |
| Tattoo cut off at a joint | Raise **Spread to nearby parts**. |
| Tattoo can't reach far enough | Use **Up / down** and **Left / right** (centimeters) instead of *Along*, and raise **Spread** (5 = whole body). |
| A line where a wrapped tattoo meets itself | Turn on **Keep wrapping**, add some **Edge fade**, or turn **Around** to move the seam. |
| Stretched on curves (breasts, shoulders) | Use the **Conform** shape. |
| AI Designer can't connect | The server must run with `--api` and show "Running on local URL"; the address is usually `http://127.0.0.1:7860`. |
| AI images look like coloured blobs | Use a better SDXL model than the plain base model, and write the prompt in English. |

---

## How it works

1. The body mesh is baked in its current pose (handles scaled avatars automatically), so every vertex knows its 3D position, normal, bone weights and blendshapes.
2. For each tattoo, a coordinate frame is built from the chosen humanoid bone (bone direction + avatar front).
3. **Wrap** maps skin to (angle around the bone × real surface radius, distance along the bone), i.e. a cylinder unrolled into centimeters. **Flat** projects along one direction. **Conform** uses a *discrete exponential map*: sticker coordinates are spread outward over the mesh from the tattoo's centre, carrying a tangent frame along, so the image follows the skin like a real transfer.
4. Bone weights (twist bones count as their limb) decide which skin counts as "this body part".
5. **Painted into the skin:** the mesh is drawn in UV space on the GPU, ink is pushed a few texels past UV seams (no mipmap seams) and composited over the original texture.
   **Tattoo layer:** the covered triangles become a separate skinned mesh with the tattoo image as its UVs, drawn with a multiply blend over the lit skin.

Everything runs in the Unity editor and takes milliseconds. Only the optional AI Designer talks to a server, and that runs on your own PC.

## Roadmap

- [x] VRChat Creator Companion listing
- [x] One-click in-game toggles (VRCFury)
- [x] Glowing / AudioLink tattoos
- [ ] In-game toggles with Modular Avatar
- [x] Drag the tattoo directly on the avatar in the Scene view
- [x] Presets: save, reuse and share tattoos
- [x] Animated tattoos (GIF)
- [x] Lettering with real fonts
- [ ] Quest-compatible tattoo layer

## Feedback

Found a bug or have an idea? **[Open an issue](../../issues/new/choose)**. There are short forms for bug reports and ideas.
Show off your tattoos and share tips in **[Discussions](../../discussions)**.
Screenshots help a lot: include your avatar's name, the **Body part** and **Shape** you used.

## Support

InkLink is free and open source. If it saved you time or made your avatar look awesome, you can buy the creator a coffee on **[Ko-fi](https://ko-fi.com/xxashkaxx)** ☕ It helps keep InkLink free and updated.

## Credits

Idea & design: **xXAshkaXx**. Built with Claude.
Contributions welcome: open an issue or pull request.

## License

[MIT](LICENSE). Use it, change it, share it.
