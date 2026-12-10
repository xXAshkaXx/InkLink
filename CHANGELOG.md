# Changelog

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
