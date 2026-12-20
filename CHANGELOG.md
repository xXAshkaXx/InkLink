# Changelog

## 0.10.1 (2026-12-20)
- **UV channel** (Body → Skin texture): tattoos follow the UV set the skin texture really uses (UV0-UV3). *Auto* reads Poiyomi's UV setting of that texture; other shaders use UV0. A mesh without the chosen UV set falls back to UV0 with a warning.
- **Less VRAM while editing**: the bake keeps 2 full-size textures instead of 4 (about 130 MB less at 4K); the same bone mask isn't uploaded again for every tattoo.
- **VRCFury**: menu toggles need VRCFury 1.1064.0 or newer (the first version with all the API InkLink uses). If linking the tattoo layer to the body's blendshapes fails, the InkLink window now says so (not only the console).
- **Works outside Packages/**: InkLink's own textures are found by GUID, so it also works when imported into Assets/ (e.g. from a .unitypackage).
- Tattoo layer shader: documented why ink uses the 2x multiply blend (ink lighter than the skin can brighten it; 0.5 is exactly neutral in Linear).

## 0.10.0 (2026-12-15)
- **⚡ Optimize on upload** (Quality → Tattoo layer). When you upload, InkLink makes the tattoos cheap on the uploaded copy only; in the scene everything stays split up and editable:
  - all tattoo objects become **one skinned mesh**. A tattoo's menu toggle keeps working (it now hides its part of the mesh with a blendshape).
  - **blendshapes the tattoos don't use are removed.** Each tattoo object used to carry all of the body's blendshapes.
  - **tattoo images are shrunk** to the size they are seen at (*Image sharpness*: Max / High / Normal). Images are never enlarged.
  - **📊 How much does it save?** shows the numbers before you upload.
- New option **'Glow off' toggles**, off by default. Those toggles animate the material, so a tattoo that has one can't be merged.

## 0.9.2 (2026-12-15)
- **Apply no longer deletes your own objects.** Anything you put under *InkLink Tattoos* yourself (copies, hand-made colour versions) stays. InkLink's own tattoo objects are re-used instead of re-created, so their on/off state and your own toggles pointing at them keep working.
- Objects you add under *InkLink Tattoos* yourself now also follow the body's blendshapes (stockings squish, body sliders). Before, only InkLink's own objects did, and the moved skin covered the others in places.
- **Colour variants** (Quality → Tattoo layer → Colour variants): the same tattoos in other colours, e.g. a red/white version of a yellow/pink set. Each variant lists colour changes (ink of one hue becomes another, shading kept; black, white and grey stay) and gets its own menu toggle *Tattoos/Colours/<name>* (one variant at a time). Switched on, it covers the original colours.
- **White ink warning.** Tattoo ink darkens the skin like real ink, so white ink can't show on light skin. When a tattoo has a lot of white, Studio says so and **✨ Make the white show** adds a soft white glow on the white parts (always on, brighter on the bass).

## 0.9.1 (2026-12-15)
- **✂ Edit image** (button under the tattoo image in Studio, and **✂ Edit** next to an AI design):
  - **🧩 Remove piece**: click a part that isn't connected to the rest (a flower, a stray leaf) and it's gone.
  - **🧽 Eraser**: brush away anything; right-click paints the original back.
  - **🪄 AI repaint**: paint over a part, write what should be there (or nothing, to blend it in), and the local AI server redraws only that part.
  - Undo (Ctrl+Z), Start over. Saving writes `<name> edited.png`; the original file is never changed.

## 0.9.0 (2026-12-15)
- **AI Designer → Remove background: Auto / White / Black / Off.** Auto looks at the image edges and removes a white or a black background. Black removal only takes the dark area connected to the border, so black lines inside the design stay; *Black tolerance* sets how dark counts as background.
- Changing the background setting re-does the shown designs at once, no need to generate again.
- The AI is also asked to avoid black backgrounds.

## 0.8.9 (2026-12-15)
- **AI Designer → Shape** is now a row of buttons (Square / Tall / Wide / Path strip). The old drop-down turned "Tall (sleeve / spine / long piece)" into a chain of sub-menus.
- Same fix for the body part **Upper chest, collarbones**.

## 0.8.8 (2026-12-15)
- **🛡 Cover zone**: a tattoo can hide the tattoos below it even where it has no ink of its own, e.g. the white inside a skull no longer lets the roses underneath show through. Paint the zone with a brush, or click **✨ Fill the outline** to cover the whole silhouette (holes included) automatically. Button under Edge fade; the zone is saved in `Cover zones` next to the project.

## 0.8.7 (2026-12-14)
- **Hide clothes** reveals cut-away UV tiles only on the tattooed skin material, not on other slots of the body mesh (Godfall uses tiles to switch between the furry face and the human head).

## 0.8.6 (2026-12-14)
- **Fixed (important):** in 0.8.4–0.8.5, saving the project while *Hide clothes* was on could write the revealed UV tiles **into the body material** (parts normally cut away, e.g. fur, would then show in game too). InkLink now never touches the material: the tiles are revealed only in the editor view, through the renderer. If you saved with Hide clothes on in 0.8.4/0.8.5, check your body material's *UV Tile Dissolve / UV Tile Discard* tiles.

## 0.8.5 (2026-12-14)
- **Hide clothes → Cut-away skin** list: choose which UV tiles to reveal (e.g. show the legs but keep Godfall's fur parts hidden). Remembered per avatar.

## 0.8.4 (2026-12-14)
- **Hide clothes** now also shows skin that the material cuts away with Poiyomi **UV Tile Dissolve / UV Tile Discard** (e.g. Godfall's lower legs under socks and boots; in game the clothing toggles bring it back). Restored when you untick it, before Apply and on save.

## 0.8.3 (2026-12-14)
- **Hide clothes → Hidden meshes** list: if the avatar has body parts in a separate mesh (e.g. lower legs / paws) that got hidden, tick *Show …* to keep them visible. Remembered per avatar.

## 0.8.2 (2026-12-14)
- **Hide clothes** no longer makes body parts vanish: body "shrink under clothes" blendshapes (e.g. Godfall *Leggings Comp*, *Pants Boots*) are switched off instead of maxed, and separate skin meshes (legs, hands, head… or using the skin material) stay visible.
- **Never forget Apply again**: when tattoos changed since the last Apply, Tattoo Studio shows a warning and an orange **⚠ Apply to avatar** button. And when you press **Upload** in the VRChat SDK with tattoos not applied, InkLink asks: *Apply and upload* / *Cancel upload* / *Upload without*.

## 0.8.1 (2026-12-14)
- Fixed: tattoos didn't show on a **face / head** whose material is drawn later than the skin (e.g. Reina's face, render queue 2450): the Tattoo layer is now always drawn after the materials it lies on. Tick the face material under *Also tattoo on* to tattoo it.

## 0.8.0 (2026-12-14)
- **🎞 Animated tattoos**: make a tattoo from a **GIF** or a folder of frame images and it plays on the skin (Tattoo layer). *Loop*, *Back and forth* or *Now and then* (random pauses, e.g. eyes that blink or glance aside from time to time), adjustable speed. Glow and AudioLink work on top.
- **✍ Lettering with real fonts**: a new **Text** tab in the AI Designer makes names and quotes with any installed font or a font file: colour, outline, shadow, letter spacing and an **arc** (bent over a chest piece or like a smile). Always spelled right, transparent background.
- **🖌 Glow zones**: paint where the picked colours may glow, e.g. only the eyes of a skull, while the same red elsewhere stays plain ink.
- **View buttons** under *Hide clothes*: jump the Scene camera to the avatar's front, back, left or right, or straight to the selected tattoo.
- AI Designer: **🎨 Choose my own colours** is easier to find, and now also works for *Trash polka* and *Custom*.
- Fixed: on low-poly parts of the body (e.g. Reina's lower back), a **small tattoo inside one big triangle vanished** from the Tattoo layer.
- Fixed: the green frame of the Scene handles tinted the tattoo yellowish.
- Fixed: *Remove white background* turned already-transparent pixels black.

## 0.7.0 (2026-12-14)
- **Place tattoos with the mouse** in the Scene view: drag the white ball to slide the tattoo over the skin, the orange ring to rotate it, the blue square to resize it. A green frame shows its size. Undo works; switch it off with *Move with the mouse in the Scene view*.
- **Presets**: 💾 save one tattoo or all of them with every setting, 📂 add them to any avatar in one click, and share a preset with its images as a .unitypackage.
- **Getting started** checklist at the top of Tattoo Studio: shows the next step and warns early when VRCFury (in-game toggles) or AudioLink (music preview) is missing, or the skin texture property is wrong.
- **Hide clothes while editing** now also works on avatars whose clothes are part of the body mesh and switched by blendshapes (e.g. Reina: Pants, Jacket, Bikini). They are tucked away in the Scene view only; the real weights come back when you switch it off, before Apply and before the scene is saved.
- Fixed: a leftover preview after a script reload could show grey patches on the avatar.
- AI Designer: 6 new styles (Realism black & grey, Chicano, Trash polka, Sketch, Ornamental/mandala, Anime/manga) and **Shape: Path strip**, a seamless piece that repeats along a Path. It's added as a Path tattoo with Repeat on, so a snake body needs no straightening.

## 0.6.3 (2026-12-14)
- Tattoo layer: **Fill all around** no longer leaves a thin gap at the seam where the wrapped image meets itself.

## 0.6.2 (2026-12-11)
- Tattoo layer now follows the body's **animated blendshapes** (VRCFury Blendshape Link). Fixes tattoos getting covered by the skin when an outfit toggle (stockings, pants...) squishes or shrinks the body.

## 0.6.1 (2026-12-11)
- Path: no more holes or stray lines. Ink goes into creases (cleavage, between the buttocks) and over bulges (breasts, shoulders), but never jumps to the other thigh or the far side of a leg.
- Path: the smoothed path stays on the skin in hollow areas (neck, armpit).
- Path: much faster in the editor (no more lag while drawing or dragging).
- Path: keyboard while drawing: **Esc / Enter** = done, **Backspace** = remove the last point.
- README: a full **Path manual** with pictures, the right kind of image, and all controls and shortcuts.

## 0.6.0 (2026-12-11)
- **New shape: Path** 🐍: click points on the body in the Scene view (ankle → leg → hips → around the belly → chest → neck) and the tattoo follows that path over the skin, across body parts. Bottom of the image at the first point, top at the last; Width = how wide the strip is. Drag points to move them, Ctrl+click to delete, Reverse / Remove last / Clear. Made for snakes, dragons, vines and chains winding round the whole body. **Repeat the image along the path** (on by default): a short seamless piece (snake scales, chain links) repeats over the whole length, no super-long image needed. Optional **Start image (tail)** and **End image (head)** so one snake has a tail, a long body and a head. **Smoothness** turns your clicks into round curves; the strip's edges follow the curve cleanly.
- Glow AudioLink settings closer to Poiyomi: **Sensitivity** (boost/calm the world's music, fixes "it barely blinks" in quiet worlds), **Speed follows music (Chrono)** (waves/sparkle/radar/breathe race with the band, stop or step back on the beat), and **Brightness Min (quiet) / Max (on the beat)**.
- AI Designer: **What should it NOT have?** is now right under the description (was hidden in Advanced), e.g. "skulls, blood, text".
- **Leave breasts bare** for chest/belly tattoos: skin that moves with breast bones (Breast / Boob / Bust...) stays without ink.
- Wrap shape: **Fill all around**: the image goes exactly once round the limb at every height, so a thigh that gets thicker towards the hip has no gap/straight edge.

## 0.5.0 (2026-12-10)
- **Overlapping tattoos**: the lower one in the list is on top and now *covers* the tattoos under it on the Tattoo layer (before, both showed through each other). New ▲ ▼ buttons to change the order.
- **⇄ Copy to the other arm/leg (mirrored)** for arm and leg tattoos: a matching pair in one click.
- AI Designer: **Choose colours** under Style: pick 1-5 colours with colour pickers (the AI gets the nearest colour names), e.g. Cyberpunk in cyan + orange instead of always green + magenta. Black-ink styles stay black.
- **More glow effects per tattoo**: *+ Add glow effect* under Glow & AudioLink. Each effect has its own glowing part/colours, glow colour, motion, speed and band, e.g. pink waves going up + green pulse on the bass. (Drawn as extra glow-only passes of the same tattoo.)
- New glow option **Ignore music (just animate)**: the motion runs on its own (e.g. a band that keeps travelling up), no AudioLink needed. Speed sets how fast. *React to music* is now called **Animate (AudioLink)**.
- New glow setting **Speed** (0.02-3x): slow the motion down to almost standing still or speed it up, e.g. a lazy *Wave up* (below 1 a glowing band drifts through the tattoo, lit by the beat), a slower radar sweep or a calmer breath.

## 0.4.1 (2026-12-10)
- Fix: skin layers switched off in **Old skin layers** were left empty on the saved material. Poiyomi reads an empty mask as white, so a masked effect (e.g. an old tattoo's colour/glow) spread over the whole skin in game (red/shiny skin). They now get a black texture (or a flat normal map), like the editor preview.

## 0.4.0 (2026-12-10)
- **In-game menu toggles** (Tattoo layer + VRCFury): Apply adds a menu toggle for every tattoo, named like the tattoo, on by default and saved; glowing tattoos also get a "glow off" toggle. Choose the menu folder.
- New glow motion **Strobe**: classic club strobe, the whole glow flashes fast while the band hits
- Fix: the live preview could stop drawing the tattoo layer ("does not match the expected mesh data size") while sliders were moved

## 0.3.0 (2026-12-10)
- **Glow & AudioLink** (Tattoo layer): the whole tattoo, picked colours (eyedropper, up to 8) or a mask image can glow - steady or to the music. Bands Bass/Low mid/High mid/Treble, motions Pulse, Waves (up, down, sideways, from centre), VU meter, Sparkle, Radar sweep, Strobe/glitch, Heartbeat, Breathe, 4 bands and Waveform; big zoomable colour picker (click to add), colours Ink/Custom/Color Chord/World theme. Fake beat in the editor preview.
- Install through the VRChat Creator Companion (VCC listing)

## 0.2.0 (2026-12-10)
Big update from a day of live testing.
- **Tattoo layer** output: a thin skinned overlay mesh per tattoo (under an "InkLink Tattoos" object, named like the tattoo) that uses the image at full resolution - sharp even up close, follows bones and blendshapes, multiply-blended over the lit skin, can continue onto the head/face (**Also tattoo on**), live preview shows it exactly
- **Conform** shape (discrete exponential map): follows curves like a real transfer, no stretching on breasts, shoulders, butt
- **AI Designer**: local Stable Diffusion (Forge / AUTOMATIC1111 API), 13 tattoo styles, LoRA style packs, square/tall/wide, white-background removal, one click to Tattoo Studio, built-in how-to
- Torso spots in the body-part list (Chest front, Upper back, Belly, Lower back, Hips, Sides…)
- New settings: Scale (up to 25×), Left/right and Up/down in cm, Brightness, Edge fade, Keep wrapping, Spread 0–5 (5 = whole body), Stop at body centre; larger ranges everywhere
- Wide wraps overlap themselves instead of showing a seam
- ↺ reset on every setting, ↶ Back / ↷ Forward buttons
- Hide clothes while editing; Skin layers (hide old tattoos, decals, normal/shine layers; ✔ = shown)
- Texture size (same / 2048 / 4096), Sharp compression (BC7), anisotropic filtering on outputs and preview
- Fixes: tattoos cut off near joints, wrap stretching on thick limbs, blur on surfaces seen at an angle

## 0.1.0 (2026-12-10)
First preview.
- Tattoo Studio window (Tools → InkLink → Tattoo Studio)
- Wrap (cylinder around the bone) and Flat (sticker) placement on any humanoid body part, in centimeters
- Body-part limiting via bone weights (twist bones count as their limb), optional neighbours
- Live preview on the avatar (no files changed)
- Apply: new texture + material copy, same import settings as the original (streaming mipmaps, platform overrides); Restore original
- Handles bodies split into several sub-meshes sharing one skin texture
- Seam padding (dilation) so mipmaps don't show UV seams
- Mirrored-UV warning
- Works with scaled avatars (auto-detects the baked mesh space)
