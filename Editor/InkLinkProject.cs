using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace InkLink
{
    public enum InkShape
    {
        [Tooltip("Wraps around the limb like a label on a bottle. Best for arms, legs and the torso.")]
        Wrap = 0,
        [Tooltip("Flat projection from one direction, like a sticker. Best for flat areas (chest, back, belly).")]
        Flat = 1,
        [Tooltip("Unfolds the image over the skin like a real transfer/sticker: follows curves (breasts, shoulders, butt) without stretching.")]
        Conform = 2,
        [Tooltip("Follows a path you click on the body, e.g. a snake from the ankle winding up around the body to the neck. The image's bottom is at the first point, its top at the last.")]
        Path = 3,
    }

    public enum GlowArea
    {
        [Tooltip("The whole tattoo glows.")]
        WholeTattoo = 0,
        [Tooltip("Only the colours you pick glow (eyedropper). Add as many colours as you like.")]
        PickedColours = 1,
        [Tooltip("A black & white image: white parts glow, black parts don't. Same size/shape as the tattoo image.")]
        MaskImage = 2,
    }

    public enum GlowColour
    {
        [Tooltip("Glows in the tattoo's own colours.")]
        InkColour = 0,
        [Tooltip("Glows in the colour you choose.")]
        Custom = 1,
        [Tooltip("AudioLink Color Chord: the colour follows the notes in the music (rainbow). Uses Custom colour when the world has no AudioLink.")]
        ColorChord = 2,
        [Tooltip("The world's AudioLink theme colour. Uses Custom colour when the world has no AudioLink.")]
        WorldTheme = 3,
    }

    public enum AnimMode
    {
        [InspectorName("Loop")] Loop = 0,
        [InspectorName("Back and forth")] PingPong = 1,
        [InspectorName("Now and then (random pauses)")] NowAndThen = 2,
    }

    public enum AudioBand { Bass = 0, LowMid = 1, HighMid = 2, Treble = 3 }

    /// <summary>Chrono (like Poiyomi's Chrono types): the motion's own clock is driven by the music.</summary>
    public enum ChronoMode
    {
        [InspectorName("Off (steady speed)")] Off = 0,
        [InspectorName("Faster when the band is loud")] FasterWhenLoud = 1,
        [InspectorName("Back and forth with the band")] BackAndForth = 2,
        [InspectorName("Moves when quiet, stops on the beat")] StopsOnBeat = 3,
        [InspectorName("Forward when quiet, backward on the beat")] BackwardOnBeat = 4,
    }

    public enum AudioMotion
    {
        [Tooltip("The whole glowing part flashes on the beat.")]
        Pulse = 0,
        [Tooltip("The music flows through the tattoo from the bottom to the top.")]
        WaveUp = 1,
        [Tooltip("The music flows through the tattoo from the top to the bottom.")]
        WaveDown = 2,
        [Tooltip("The music flows from the middle of the tattoo outwards.")]
        WaveFromCentre = 3,
        [Tooltip("The music flows through the tattoo from left to right.")]
        WaveSideways = 4,
        [Tooltip("Fills up from the bottom with the loudness, like an equaliser bar. Full on the drop.")]
        VUMeter = 5,
        [Tooltip("Random sparkles twinkle over the tattoo; more of them when the band is loud (try Treble).")]
        Sparkle = 6,
        [Tooltip("A beam sweeps round the tattoo's centre like a radar, brighter on the beat.")]
        RadarSweep = 7,
        [Tooltip("Classic strobe: the whole glow flashes fast while the band hits (club strobe light).")]
        Strobe = 13,
        [Tooltip("Rave strobe: chopped bars on the kick and a flickering, broken-neon look.")]
        StrobeGlitch = 8,
        [Tooltip("A double pulse (tu-dum) from every kick.")]
        Heartbeat = 9,
        [Tooltip("Slow breathing glow that also works without music. Chill.")]
        Breathe = 10,
        [Tooltip("The tattoo is split into 4 zones from the bottom up: bass, low mid, high mid, treble - each flashes on its own. Ignores Band.")]
        FourBands = 11,
        [Tooltip("The real sound wave of the music runs across the tattoo like an oscilloscope.")]
        Waveform = 12,
    }

    /// <summary>One tattoo: an image placed on one body part.</summary>
    /// <summary>An extra glow effect on the same tattoo (e.g. pink waves up + green pulse on the bass). Same settings as the tattoo's own glow.</summary>
    [Serializable]
    public class GlowEffect
    {
        [Tooltip("This glow effect is on.")]
        public bool glow = true;
        [Tooltip("Which part of the tattoo glows.")]
        public GlowArea glowArea = GlowArea.WholeTattoo;
        [Tooltip("Colours in the tattoo image that should glow. Use the eyedropper to pick them straight from the image.")]
        public List<Color> glowPickedColours = new List<Color>();
        [Range(0.02f, 1f)] public float glowTolerance = 0.25f;
        [Tooltip("Black & white image the same shape as the tattoo: white = glows.")]
        public Texture2D glowMask;
        public GlowColour glowColourMode = GlowColour.Custom;
        public Color glowColour = new Color(0.22f, 1f, 0.53f, 1f);
        [Range(0f, 8f)] public float glowStrength = 2f;
        [Range(0f, 2f)] public float glowBase = 0.15f;
        public bool audioLink = true;
        public bool ignoreMusic = false;
        public AudioBand audioBand = AudioBand.Bass;
        public AudioMotion audioMotion = AudioMotion.Pulse;
        [Range(0.02f, 3f)] public float audioSpeed = 1f;
        [Range(0.25f, 4f)] public float audioGain = 1f;
        public ChronoMode chrono = ChronoMode.Off;

        /// <summary>The tattoo's own (first) glow as a GlowEffect.</summary>
        public static GlowEffect FromLayer(InkLayer l) => new GlowEffect
        {
            glow = l.glow, glowArea = l.glowArea, glowPickedColours = new List<Color>(l.glowPickedColours ?? new List<Color>()),
            glowTolerance = l.glowTolerance, glowMask = l.glowMask, glowColourMode = l.glowColourMode, glowColour = l.glowColour,
            glowStrength = l.glowStrength, glowBase = l.glowBase, audioLink = l.audioLink, ignoreMusic = l.ignoreMusic,
            audioBand = l.audioBand, audioMotion = l.audioMotion, audioSpeed = l.audioSpeed,
            audioGain = l.audioGain, chrono = l.chrono,
        };

        public GlowEffect Clone()
        {
            var c = (GlowEffect)MemberwiseClone();
            c.glowPickedColours = new List<Color>(glowPickedColours ?? new List<Color>());
            return c;
        }
    }

    /// <summary>One colour change in a colour variant: ink of colour "from" (by hue) becomes "to", keeping the shading.</summary>
    [Serializable]
    public class ColourSwap
    {
        [Tooltip("Ink colour to change (only its hue matters, so all its shades change too).")]
        public Color from = new Color(1f, 0.85f, 0.1f);
        [Tooltip("New colour. Shading is kept: dark yellow becomes dark red, light yellow light red.")]
        public Color to = new Color(0.9f, 0.05f, 0.05f);
        [Tooltip("How far around the hue counts as the same colour. Small = only that exact colour.")]
        [Range(0.02f, 0.5f)] public float tolerance = 0.1f;
    }

    /// <summary>
    /// The same tattoos in other colours (e.g. a red/white version of a yellow/pink set). Each variant gets an in-game
    /// menu toggle; switched on, it covers the original tattoos.
    /// </summary>
    [Serializable]
    public class ColourVariant
    {
        public string name = "Red";
        public bool enabled = true;
        public List<ColourSwap> swaps = new List<ColourSwap>();

        /// <summary>The variant's colour for one ink colour. Black, white and grey ink stay as they are.</summary>
        public Color Recolour(Color c)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            if (s < 0.2f || v < 0.12f || swaps == null) return c;
            ColourSwap best = null; float bestD = 1;
            foreach (var sw in swaps)
            {
                if (sw == null) continue;
                Color.RGBToHSV(sw.from, out float fh, out float fs, out _);
                if (fs < 0.2f) continue;
                float d = Mathf.Abs(h - fh); d = Mathf.Min(d, 1 - d);
                if (d <= sw.tolerance && d < bestD) { best = sw; bestD = d; }
            }
            if (best == null) return c;
            Color.RGBToHSV(best.from, out _, out _, out float fv);
            float k = Mathf.Clamp(v / Mathf.Max(0.05f, fv), 0f, 1.5f);
            return new Color(Mathf.Clamp01(best.to.r * k), Mathf.Clamp01(best.to.g * k), Mathf.Clamp01(best.to.b * k), c.a);
        }
    }

    [Serializable]
    public class InkLayer
    {
        public bool enabled = true;
        public string name = "Tattoo";
        public Texture2D image;

        [Tooltip("Body part the tattoo sits on.")]
        public HumanBodyBones bone = HumanBodyBones.LeftLowerLeg;
        public InkShape mode = InkShape.Wrap;

        [Tooltip("Where along the body part (0 = start of the bone, 1 = end).")]
        [Range(-0.5f, 1.5f)] public float along = 0.5f;
        [Tooltip("Where around the body part, in degrees. 0 = front, 90 = avatar's right side, 180 = back, -90 = left side.")]
        [Range(-180f, 180f)] public float around = 0f;
        [Tooltip("Slide the tattoo left or right on the skin, in centimeters (as you look at it). Works with both shapes.")]
        [Range(-100f, 100f)] public float sidewaysCm = 0f;
        [Tooltip("Slide the tattoo up or down on the skin, in centimeters (as you look at it). Use it for big pieces that must reach far, e.g. down to the feet.")]
        [Range(-150f, 150f)] public float upDownCm = 0f;
        [Tooltip("Size on the body, in centimeters (width). Height follows the image's aspect ratio unless set below.")]
        [Range(1f, 200f)] public float widthCm = 10f;
        [Tooltip("Height in centimeters. 0 = keep the image's aspect ratio.")]
        [Range(0f, 200f)] public float heightCm = 0f;
        [Tooltip("Makes the whole tattoo bigger or smaller (width and height together). 1 = 100 %.")]
        [Range(0.1f, 25f)] public float scale = 1f;
        [Tooltip("Rotation on the skin, in degrees.")]
        [Range(-180f, 180f)] public float rotation = 0f;
        public bool mirror = false;
        [Tooltip("Animated tattoo: the image is a grid of frames (made from a GIF or several images) played on the skin. Needs the Tattoo layer.")]
        public bool animated = false;
        [Min(1)] public int animCols = 1;
        [Min(1)] public int animRows = 1;
        [Min(1)] public int animFrames = 1;
        [Tooltip("Frames per second.")]
        [Range(1f, 60f)] public float animFps = 12f;
        public AnimMode animMode = AnimMode.Loop;
        [Tooltip("Now and then: average pause (seconds) on the first frame between two plays - e.g. eyes that look around or blink from time to time.")]
        [Range(0.5f, 20f)] public float animPause = 3f;
        [Range(0f, 1f)] public float opacity = 1f;
        public Color tint = Color.white;
        [Tooltip("Makes the tattoo lighter or darker. 1 = as in the image.")]
        [Range(0.2f, 3f)] public float brightness = 1f;
        [Tooltip("Softly fades the tattoo's left/right edges (in % of its width). Hides the seam where a big wrapped tattoo meets itself.")]
        [Range(0f, 40f)] public float edgeFade = 0f;
        [Tooltip("Wrap shape only: a tattoo wider than the limb/body keeps wrapping round and overlaps itself (no seam). Off = one turn only; the ends meet at a seam.")]
        public bool keepWrapping = true;
        [Tooltip("Wrap shape only: the image goes exactly once all the way round at every height, so a limb that gets thicker (thigh near the hip, calf) has no gap. The width then only matters for the auto height.")]
        public bool fillAround = false;
        [Tooltip("Path shape: the points of the path on the body, in order (stored relative to the avatar).")]
        public List<Vector3> pathPoints = new List<Vector3>();
        [Tooltip("Path shape: repeat the image along the path instead of stretching one image over it. Use a short, seamless piece (e.g. a few scales of a snake's body) - perfect for long snakes, chains and vines.")]
        public bool pathRepeat = true;
        [Tooltip("Path shape: how much the path is smoothed. 0 = goes exactly through your points with corners, 1 = very round, lazy curves.")]
        [Range(0f, 1f)] public float pathSmooth = 0.5f;
        [Tooltip("Path shape (optional): image for the START of the path, e.g. the snake's tail. Should point up (towards the body).")]
        public Texture2D pathTail;
        [Tooltip("Path shape (optional): image for the END of the path, e.g. the snake's head. Should point up (away from the body).")]
        public Texture2D pathHead;

        // ---- runtime only (the Path shape is split into tail / body / head pieces while building) ----
        [NonSerialized] public InkLayer pathOwner;        // the tattoo this piece belongs to
        [NonSerialized] public float pathFrom, pathTo;     // meters along the path
        [NonSerialized] public float pathTiles;            // image repeats shown (shader cuts the rest), 0 = no limit
        public InkLayer Owner => pathOwner ?? this;

        [Tooltip("Only paint skin that moves with this body part (and its neighbours). Stops a leg tattoo leaking onto the other leg or the hands.")]
        public bool limitToBodyPart = true;
        [Tooltip("How far a big tattoo may spread onto nearby body parts: 0 = only this part, 1 = the next part (e.g. knee/thigh for a shin), " +
                 "2 = two parts away (up to the hip), 3-4 = further. 5 = WHOLE BODY (the tattoo may cover the entire avatar). Below 5 it never crosses to the other arm/leg.")]
        [Range(0, 5)] public int spread = 1;
        [Tooltip("Left/right arm or leg tattoos stop at the body's centre line (e.g. between the legs). Off = the tattoo flows naturally, but can creep a little onto the other side in the crotch/armpit area.")]
        public bool stopAtCentre = false;
        [Tooltip("Leaves the breasts bare (skin that moves with breast bones: Breast / Boob / Bust...). For chest and belly pieces.")]
        public bool skipBreasts = false;

        // ---- glow & AudioLink (tattoo layer only) ----
        [Tooltip("Lets the tattoo (or parts of it) glow, optionally to the music with AudioLink. Needs the Tattoo layer output (PC).")]
        public bool glow = false;
        [Tooltip("Which part of the tattoo glows.")]
        public GlowArea glowArea = GlowArea.WholeTattoo;
        [Tooltip("Colours in the tattoo image that should glow. Use the eyedropper to pick them straight from the image.")]
        public List<Color> glowPickedColours = new List<Color>();
        [Tooltip("How close a colour must be to a picked colour to glow. Higher = more shades count.")]
        [Range(0.02f, 1f)] public float glowTolerance = 0.25f;
        [Tooltip("Black & white image the same shape as the tattoo: white = glows.")]
        public Texture2D glowMask;
        [Tooltip("Cover zone: white parts of this mask hide the tattoos below this one, even where this tattoo has no ink " +
                 "(e.g. the white inside a skull). Paint it with the Cover zone button.")]
        public Texture2D coverMask;
        [Tooltip("What colour the glow has.")]
        public GlowColour glowColourMode = GlowColour.Custom;
        public Color glowColour = new Color(0.22f, 1f, 0.53f, 1f);
        [Tooltip("How bright the glow gets (on the beat with AudioLink).")]
        [Range(0f, 8f)] public float glowStrength = 2f;
        [Tooltip("AudioLink only: how much it glows when the music is quiet (or the world has no AudioLink). 0 = dark between beats.")]
        [Range(0f, 2f)] public float glowBase = 0.15f;
        [Tooltip("Animate the glow: by default it follows the music (AudioLink). Off = steady glow.")]
        public bool audioLink = true;
        [Tooltip("Which part of the music drives the glow.")]
        public AudioBand audioBand = AudioBand.Bass;
        [Tooltip("How the music moves through the tattoo.")]
        public AudioMotion audioMotion = AudioMotion.Pulse;
        [Tooltip("Just animate: the motion runs on its own and does not react to the music (works in every world, even without AudioLink). Speed sets how fast.")]
        public bool ignoreMusic = false;
        [Tooltip("How fast the motion runs: below 1 = slower, down to almost standing still (e.g. a lazy wave), above 1 = faster. Pulse and Waveform just follow the music.")]
        [Range(0.02f, 3f)] public float audioSpeed = 1f;
        [Tooltip("Sensitivity: boosts (or calms) the music before it drives the glow. Worlds send AudioLink at different levels - raise it if the glow barely reacts, lower it if it's always on.")]
        [Range(0.25f, 4f)] public float audioGain = 1f;
        [Tooltip("Chrono (like Poiyomi): the motion's speed follows the music instead of running steadily, e.g. waves/sparkles/radar race when the bass is loud. Needs AudioLink in the world.")]
        public ChronoMode chrono = ChronoMode.Off;
        [Tooltip("More glow effects on the same tattoo, each with its own colours, motion and speed.")]
        public List<GlowEffect> moreGlows = new List<GlowEffect>();

        public float WidthMeters => widthCm / 100f * scale;

        public float HeightMeters
        {
            get
            {
                if (heightCm > 0.01f) return heightCm / 100f * scale;
                float aspect = image ? (float)image.height / Mathf.Max(1, image.width) : 1f;
                if (animated && image) aspect *= (float)Mathf.Max(1, animCols) / Mathf.Max(1, animRows);   // one frame, not the whole grid
                return widthCm / 100f * aspect * scale;
            }
        }

        public InkLayer Clone()
        {
            var c = (InkLayer)MemberwiseClone();
            c.glowPickedColours = new List<Color>(glowPickedColours ?? new List<Color>());
            c.pathPoints = new List<Vector3>(pathPoints ?? new List<Vector3>());
            c.moreGlows = (moreGlows ?? new List<GlowEffect>()).Where(g => g != null).Select(g => g.Clone()).ToList();
            return c;
        }
    }

    /// <summary>
    /// Everything InkLink needs to rebuild a tattooed texture: which avatar/mesh/material slot and the tattoo layers.
    /// Saved as an asset so you can come back and tweak later.
    /// </summary>
    [CreateAssetMenu(menuName = "InkLink/Tattoo Project", fileName = "New InkLink Project")]
    public class InkLinkProject : ScriptableObject
    {
        [Tooltip("Original (un-tattooed) material of the body slot. InkLink always builds from this, never overwrites it.")]
        public Material originalMaterial;
        [Tooltip("Texture property of the body material that holds the skin colour.")]
        public string textureProperty = "_MainTex";
        [Tooltip("UV channel of the body mesh the skin texture uses. -1 = Auto (Poiyomi's UV setting of that texture, otherwise UV0).")]
        public int uvChannel = -1;
        [Tooltip("Material slot (sub-mesh) of the body renderer.")]
        public int materialSlot = 0;
        [Tooltip("Path of the body renderer inside the avatar (so the project survives scene reloads).")]
        public string rendererPath = "";
        public List<InkLayer> layers = new List<InkLayer>();

        [Tooltip("Texture properties of the skin material to switch off (old tattoo layers, detail normals...). " +
                 "Hidden in the preview and removed from the material copy on Apply. The original material keeps them.")]
        public List<string> hiddenProperties = new List<string>();
        public bool hiddenPropertiesInitialized;

        [Header("Output (filled in by Apply)")]
        public Texture2D outputTexture;
        public Material outputMaterial;

        [Tooltip("Size of the saved skin texture. 0 = same as the original skin. 4096 makes tattoos much sharper (4x the memory).")]
        public int outputSize = 0;
        [Tooltip("High quality compression (BC7 on PC): crisp tattoo lines instead of blocky/blurry ones. Twice the memory of normal compression.")]
        public bool highQuality = false;
        [Tooltip("Tattoo layer: tattoos go on a thin overlay mesh that uses the tattoo image at full resolution (sharp even up close, " +
                 "and can be toggled in game). Off: tattoos are painted into the skin texture (works everywhere, incl. Quest).")]
        public bool tattooLayer = false;
        [Tooltip("Tattoo layer only: adds a toggle for every tattoo to the avatar's in-game menu (needs VRCFury). Glowing tattoos also get a 'glow off' toggle.")]
        public bool menuToggles = true;
        [Tooltip("Name of the menu folder the tattoo toggles go into.")]
        public string menuFolder = "Tattoos";
        [Tooltip("Glowing tattoos also get a '<name> glow off' toggle. Off by default: those toggles stop the tattoos from being merged into one mesh on upload.")]
        public bool glowOffToggles = false;
        [Tooltip("Tattoo layer only: other material slots of the body mesh the tattoo may continue onto (e.g. the face/head).")]
        public List<int> extraSlots = new List<int>();
        public Mesh overlayMesh;                       // (old single-mesh layer, cleaned up on Apply)
        public List<Mesh> overlayMeshes = new List<Mesh>();
        public List<Material> overlayMaterials = new List<Material>();
        [Tooltip("Tattoo layer only: the same tattoos in other colours, each with its own in-game menu toggle.")]
        public List<ColourVariant> colourVariants = new List<ColourVariant>();
        public List<Texture2D> variantTextures = new List<Texture2D>();   // recoloured images made by Apply (rebuilt every time)
        [HideInInspector] public List<string> overlayObjectNames = new List<string>();   // objects InkLink made under "InkLink Tattoos" (others are left alone)
        [HideInInspector] public string handledState = "";   // StateHash at the last Apply / Restore
        [HideInInspector] public bool applied;               // last action was Apply (true) or Restore (false)

        /// <summary>Fingerprint of everything Apply uses: when it differs from handledState, the avatar isn't up to date.</summary>
        public string StateHash()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(originalMaterial ? originalMaterial.GetInstanceID() : 0).Append('|').Append(textureProperty).Append('|').Append(uvChannel).Append('|').Append(materialSlot)
              .Append('|').Append(string.Join(",", extraSlots ?? new List<int>())).Append('|').Append(string.Join(",", hiddenProperties ?? new List<string>()))
              .Append('|').Append(outputSize).Append(highQuality).Append(tattooLayer).Append(menuToggles).Append(menuFolder).Append(glowOffToggles);
            foreach (var v in colourVariants ?? new List<ColourVariant>()) sb.Append('~').Append(v == null ? "" : JsonUtility.ToJson(v));
            foreach (var l in layers) sb.Append('#').Append(l == null ? "" : JsonUtility.ToJson(l));
            return Hash128.Compute(sb.ToString()).ToString();
        }

        public bool NeedsApply => layers != null && layers.Count > 0 && StateHash() != handledState;
    }
}
