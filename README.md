# InkLink 🖋️🔗

**Tattoos for any humanoid VRChat avatar, placed on the body instead of the texture.**

Pick a body part, drop in an image, see it live on your avatar, and bake it into a copy of the skin texture.
InkLink works out where every pixel of the texture sits on the body in 3D, so:

- tattoos **wrap around arms and legs** like a label on a bottle, seamlessly across UV seams
- sizes are in **real centimeters on the body** (move 3 cm up, rotate 20°, make it 12 cm wide)
- it works on **any humanoid avatar** without setup, because every VRChat avatar shares the same bone names
- your **original files are never touched**: InkLink writes a new texture + material copy, and one click puts the original back

> Status: **0.1 preview**. The core tattoo placer works. AI design generation and automatic toggles are next (see [Roadmap](#roadmap)).

---

## Install

### Option A: Unity Package Manager (git URL)
1. Open your avatar project (Unity 2022.3, VRChat Creator Companion projects work).
2. **Window → Package Manager → + → Add package from git URL…**
3. Paste: `https://github.com/<your-account>/InkLink.git` and click **Add**.

### Option B: Download
1. Download the repository as ZIP (green **Code** button → **Download ZIP**).
2. Unzip it into your project's **`Packages`** folder, so you get `Packages/InkLink/package.json`.
3. Go back to Unity; it imports by itself.

*(A VRChat Creator Companion listing, i.e. "Add repository" in VCC, is planned.)*

---

## Your first tattoo in 2 minutes

1. **Tools → InkLink → Tattoo Studio** opens the window.
2. Drag your **avatar** (the root object with the Animator) into **Avatar**. InkLink guesses the **Body mesh**; change it if it picked the wrong one.
3. Click **New** next to **Project**. This saves your tattoo setup in `Assets/InkLink/<avatar>/`, so you can come back later.
4. Check **Skin material**: it should be the slot with the skin. InkLink picks the one with the biggest texture.
5. Click **+ Add tattoo**, drop a **PNG** into **Image** (a transparent background works best) and choose a **Body part**.
6. Move it with the sliders, and watch the avatar in the Scene view:

| Setting | What it does |
|---|---|
| **Shape** | **Wrap**: wraps around the limb (arms, legs, torso bands). **Flat**: a flat sticker from one direction (chest, back, belly). |
| **Along** | Position along the body part. 0 = start (shoulder, hip, waist), 1 = end (elbow/wrist, knee/ankle). |
| **Around** | 0° = front, 90° = avatar's right side, 180° = back, −90° = left side. |
| **Shape** | **Wrap** = around a limb like a bottle label · **Flat** = straight projection · **Conform** = unfolds over the skin like a real transfer, no stretching on curves (breasts, shoulders, butt). |
| **Left / right** | Slide the tattoo sideways on the skin, in cm. |
| **Scale** | Makes the whole tattoo bigger/smaller (width and height together). |
| **Width / Height** | Size on the body in cm. Height 0 = keep the image's proportions. |
| **Rotation** | Rotate on the skin. |
| **Only this body part** | Paint only skin that moves with this body part, so a thigh tattoo can't leak onto the other leg or a hand. |
| **Spread to nearby parts** | 0 = only this part, 1 = next part (knee/thigh for a shin tattoo), 2–3 = further (up to the hip). Lets big pieces cross joints. Never jumps to the other arm/leg. |

7. Add as many tattoos as you like; they stack in list order.
8. Click **Apply to avatar**. InkLink saves `… InkLink.png` + `… InkLink.mat` next to your project file and puts the new material on the body. Upload as usual.

To go back, click **Restore original**. To change something later, open the project, edit and **Apply** again; it overwrites its own files, never yours.

---

## Good to know

- **Mirrored UVs.** Some avatars use one piece of texture for both left and right side (both arms, both legs). A tattoo there will appear on **both sides**; that's how the avatar was made. InkLink warns you when this happens.
- **Bodies split into several parts** that share one skin texture are handled automatically: all parts get the new material.
- **Poiyomi** (also locked/optimized materials), lilToon, Standard and other shaders work, because InkLink only swaps the main texture of a material copy.
- **Quest / Android:** the new texture copies the original's import settings, including platform overrides and streaming mipmaps.
- The avatar should stand in its normal pose (T-pose or A-pose) while you place tattoos.

## Troubleshooting

| Problem | Fix |
|---|---|
| "needs a humanoid avatar" | Select the avatar's model (FBX) → **Rig** tab → Animation Type **Humanoid** → Apply. |
| Nothing shows in the preview | Check **Skin material** is the skin slot and **Skin texture** is its main texture (`_MainTex`). Make sure **Live preview** is ticked. |
| Tattoo shows on both legs/arms | The avatar has mirrored UVs (see above). Move the tattoo to a spot that isn't shared, or accept the mirror. |
| Tattoo is cut off at a joint | Raise **Spread to nearby parts**, or untick **Only this body part** (careful: then it can leak onto nearby parts). |
| Edges look blurry | Use a bigger image, or check the skin texture's Max Size in its import settings. |

---

## How it works

1. The body mesh is baked in its current pose and drawn **in UV space** on the GPU: every texel of the skin texture knows its 3D position, normal and bone weights.
2. For each tattoo, a coordinate frame is built from the chosen humanoid bone (bone direction + avatar front).
3. **Wrap** maps each skin point to (angle around the bone × limb radius, distance along the bone), i.e. a cylinder unrolled into centimeters. **Flat** projects along one direction and ignores skin facing away.
4. Bone weights decide which skin counts as "this body part".
5. Tattoo pixels are pushed a few texels outside the UV islands so mipmaps don't show seams, then composited over the original texture.

Everything runs in the editor, takes milliseconds, and needs no AI or internet.

## Roadmap

- [ ] VRChat Creator Companion listing ("Add repository")
- [ ] Automatic on/off toggle (VRCFury / Modular Avatar)
- [ ] Optional emission/AudioLink mask from the tattoo layer
- [ ] **AI designer:** describe a tattoo, generate variants with a local Stable Diffusion (Forge / ComfyUI) or bring your own PNG
- [ ] Scene-view handles: drag the tattoo directly on the avatar
- [ ] More presets (sleeve, back piece, band)

## Credits

Idea & design: **xXAshkaXx**. Built with Claude.
Contributions welcome: open an issue or pull request.

## License

[MIT](LICENSE)


## AI Designer (optional)

Generate tattoo designs on your own PC - free, private, no account.

1. Install [Stable Diffusion WebUI Forge](https://github.com/lllyasviel/stable-diffusion-webui-forge) or AUTOMATIC1111 and start it with `--api` (in `webui-user.bat`: `set COMMANDLINE_ARGS=--api`). Pick an SDXL model in its Checkpoint list.
2. In Unity: **Tools → InkLink → AI Designer** (or the **✨ AI** button in Tattoo Studio) → **Connect**.
3. Choose a **Style**, describe the design **in English** (what it shows, not where it goes), pick **Shape** (Tall for sleeves/legs/spine, Wide for chest), **Generate**.
4. Click the best variant → **Use as tattoo**. The white background is removed, the image is cropped, saved to `Assets/InkLink Tattoos/AI` and added to Tattoo Studio, ready to place.

The AI draws a flat design like a tattoo artist's stencil - InkLink does the placing and wrapping. For big pieces, generate 2-3 parts and join them.
Extra styles: drop LoRA files into the server's `models/Lora` folder and choose them under **Style pack**.
