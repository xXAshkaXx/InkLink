// InkLink - "Tattoo layer" output.
// A thin copy of the skin where the tattoo is, drawn right on top of the body with the same skinning and blendshapes.
// UV0 = position inside the tattoo image (0..1), UV1 = the body's own UV (to read the skin colour under it).
// Pass 1 works like real ink: it multiplies the lit skin underneath, so the skin's lighting, shine, matcaps and shadows
// stay exactly as they are, and the tattoo keeps the full resolution of its own image.
// Pass 2 (only when Glow is on) adds light on top: the whole tattoo, picked colours or a mask, steady or to the music (AudioLink).
Shader "InkLink/Tattoo Layer"
{
    Properties
    {
        _Decal ("Tattoo image", 2D) = "white" {}
        _Tint ("Tint", Color) = (1,1,1,1)
        _Opacity ("Opacity", Range(0,1)) = 1
        _Brightness ("Brightness", Range(0.2,3)) = 1
        _EdgeFade ("Edge fade", Range(0,0.4)) = 0
        [NoScaleOffset] _SkinTex ("Skin texture (to keep ink colours true)", 2D) = "white" {}
        _SkinColor ("Skin colour multiplier", Color) = (1,1,1,1)
        [Toggle] _FlipX ("Mirror", Float) = 0
        _AnimCols ("Animation: columns", Float) = 1
        _AnimRows ("Animation: rows", Float) = 1
        _AnimFrames ("Animation: frames (1 = still)", Float) = 1
        _AnimFps ("Animation: frames per second", Float) = 12
        [Enum(Loop,0,Back and forth,1,Now and then,2)] _AnimMode ("Animation: mode", Float) = 0
        _AnimPause ("Animation: pause (s, now and then)", Float) = 3
        [HideInInspector] _AnimClock ("Editor preview clock (0 = real time)", Float) = 0
        _RepeatY ("Repeats along the height (Path, 0 = off)", Float) = 0

        [NoScaleOffset] _CoverMask ("Cover zone (white = hides the tattoos below)", 2D) = "black" {}
        [HideInInspector] _Order ("Layer order (higher = on top, covers the ones below)", Range(0,255)) = 0
        [HideInInspector] _InkOff ("Glow only (extra glow effect)", Float) = 0
        [Header(Glow and AudioLink)]
        [Toggle] _Glow ("Glow", Float) = 0
        [Enum(Whole tattoo,0,Picked colours,1,Mask image,2)] _GlowArea ("Glowing part", Float) = 0
        _GlowKeyCount ("Picked colour count", Range(0,8)) = 0
        _GlowKey0 ("Picked colour 1", Color) = (1,0,0,1)
        _GlowKey1 ("Picked colour 2", Color) = (0,0,0,1)
        _GlowKey2 ("Picked colour 3", Color) = (0,0,0,1)
        _GlowKey3 ("Picked colour 4", Color) = (0,0,0,1)
        _GlowKey4 ("Picked colour 5", Color) = (0,0,0,1)
        _GlowKey5 ("Picked colour 6", Color) = (0,0,0,1)
        _GlowKey6 ("Picked colour 7", Color) = (0,0,0,1)
        _GlowKey7 ("Picked colour 8", Color) = (0,0,0,1)
        _GlowTol ("Colour tolerance", Range(0.02,1)) = 0.25
        [NoScaleOffset] _GlowMask ("Glow mask (white = glows)", 2D) = "white" {}
        [Enum(Ink colour,0,Custom,1,Color Chord,2,World theme,3)] _GlowColorMode ("Glow colour mode", Float) = 1
        _GlowColor ("Glow colour", Color) = (0.22,1,0.53,1)
        _GlowStrength ("Glow strength", Range(0,8)) = 2
        _GlowBase ("Glow when quiet", Range(0,2)) = 0.15
        [Toggle] _AL ("AudioLink", Float) = 1
        [Enum(Bass,0,Low mid,1,High mid,2,Treble,3)] _ALBand ("Band", Float) = 0
        _ALMode ("Motion (0 Pulse, 1-4 Waves, 5 VU meter, 6 Sparkle, 7 Radar, 8 Strobe glitch, 9 Heartbeat, 10 Breathe, 11 4 bands, 12 Waveform, 13 Strobe)", Range(0,13)) = 0
        [Toggle] _ALMusic ("Follow the music (off = just animate)", Float) = 1
        _ALSpeed ("Motion speed", Range(0.02, 3)) = 1
        _ALGain ("Sensitivity", Range(0.25, 4)) = 1
        [Enum(Off,0,Faster when loud,1,Back and forth,2,Stops on the beat,3,Backward on the beat,4)] _ALChrono ("Speed follows music (Chrono)", Float) = 0
        [HideInInspector] _ALFake ("Editor preview clock (0 = off)", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+20" "RenderType" = "Transparent" "IgnoreProjector" = "True" "VRCFallback" = "Hidden" }

        CGINCLUDE
        #include "UnityCG.cginc"

        sampler2D _Decal, _SkinTex, _GlowMask, _CoverMask;
        float4 _Tint, _SkinColor, _GlowColor;
        float4 _GlowKey0, _GlowKey1, _GlowKey2, _GlowKey3, _GlowKey4, _GlowKey5, _GlowKey6, _GlowKey7;
        float _Opacity, _FlipX, _RepeatY, _Brightness, _EdgeFade;
        float _AnimCols, _AnimRows, _AnimFrames, _AnimFps, _AnimMode, _AnimPause, _AnimClock;

        // ---- animated tattoo: the image is a grid of frames (frame 0 top-left), one is shown at a time
        float AnimHash(float n) { return frac(sin(n * 12.9898) * 43758.5453); }
        float AnimFrame()
        {
            float n = max(_AnimFrames, 1);
            if (n < 1.5) return 0;
            float t = _AnimClock > 0 ? _AnimClock : _Time.y, fps = max(_AnimFps, 0.1);
            if (_AnimMode < 0.5) return fmod(floor(t * fps), n);
            if (_AnimMode < 1.5) { float m = 2 * n - 2; float k = fmod(floor(t * fps), m); return k < n ? k : m - k; }
            // now and then: play once at a random moment in every cycle, otherwise rest on the first frame
            float dur = n / fps, period = dur + max(_AnimPause, 0.1) * 2;
            float cyc = floor(t / period), local = t - cyc * period;
            float tt = local - AnimHash(cyc + 0.37) * (period - dur);
            return tt >= 0 && tt < dur ? min(floor(tt * fps), n - 1) : 0;
        }
        float2 AnimGrid() { return float2(max(_AnimCols, 1), max(_AnimRows, 1)); }
        // image UV (0..1 of one frame) -> UV in the grid texture
        float2 AUV(float2 uv)
        {
            float2 g = AnimGrid();
            if (g.x * g.y < 1.5) return uv;
            float f = AnimFrame();
            float c = fmod(f, g.x), r = floor(f / g.x);
            uv = clamp(uv, 0.002, 0.998);   // no bleeding from the neighbour frame
            return float2((c + uv.x) / g.x, (g.y - 1 - r + uv.y) / g.y);
        }
        float _Glow, _GlowArea, _GlowKeyCount, _GlowTol, _GlowColorMode, _GlowStrength, _GlowBase, _AL, _ALBand, _ALMode, _ALSpeed, _ALMusic, _ALGain, _ALChrono, _ALFake, _InkOff, _Order;

        // AudioLink: a global 128x64 texture the world sets (point sampled)
        sampler2D _AudioTexture;
        float4 _AudioTexture_TexelSize;

        struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; float2 body : TEXCOORD1; float2 turn : TEXCOORD2; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float2 body : TEXCOORD1; float3 skin : TEXCOORD2; float2 turn : TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO };

        v2f vert(appdata v)
        {
            v2f o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_OUTPUT(v2f, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.pos = UnityObjectToClipPos(v.vertex);
            o.uv = v.uv;
            o.body = v.body;
            o.turn = v.turn;
            o.skin = v.color.rgb;   // skin colour under this vertex (any material: body, face...)
            return o;
        }

        // mirror + bounds; false = this sample is outside the tattoo image
        bool InkUV(inout float2 uv, inout float2 dx, inout float2 dy)
        {
            if (_FlipX > 0.5) { uv.x = 1 - uv.x; dx.x = -dx.x; dy.x = -dy.x; }
            if (_RepeatY > 0) { if (uv.y < -0.01 || uv.y > _RepeatY) return false; uv.y = frac(uv.y); }
            return all(uv >= 0) && all(uv <= 1);
        }

        float InkAlpha(float rawA, float2 uv)
        {
            float a = rawA * _Tint.a * _Opacity;
            if (_EdgeFade > 0.001) a *= smoothstep(0, _EdgeFade, uv.x) * smoothstep(0, _EdgeFade, 1 - uv.x);
            return a;
        }
        // how much ink covers this spot (0..1), with wrapping - used to hide tattoos underneath
        float InkCover(v2f i)
        {
            bool wraps = any(abs(i.turn) > 1e-5);
            float cover = 0;
            [unroll] for (int k = -2; k <= 2; k++)
            {
                if (k != 0 && !wraps) continue;
                float2 uv = i.uv + k * i.turn, dx = 0, dy = 0;
                if (!InkUV(uv, dx, dy)) continue;
                float a = InkAlpha(tex2Dlod(_Decal, float4(AUV(uv), 0, 0)).a, uv);
                cover = a + cover * (1 - a);
            }
            return cover;
        }
        ENDCG

        // Overlapping tattoos: the top one (higher _Order, drawn first) marks where its ink is in the stencil buffer,
        // and the ones below skip those pixels - so the top tattoo covers them instead of both mixing.

        // ---- pass 1: ink (multiply blend: result = 2 * src * dst, src 0.5 = unchanged skin)
        // Deliberately the 2x multiply (Blend DstColor SrcColor), not plain multiply (DstColor Zero): the factor f = ink / skin
        // can be up to 2, so ink LIGHTER than the skin (white / pastel ink on tan or dark skin) can brighten it. Plain multiply could
        // only darken. Blending runs on linear framebuffer values in Linear colour space and the shader writes the factor f * 0.5
        // (not a colour), so 0.5 stays exactly neutral - no sRGB shift. Above 2x the factor clamps (saturate): that is the
        // "white ink on dark skin" warning in the window.
        Pass
        {
            Blend DstColor SrcColor
            Stencil { Ref [_Order] Comp GEqual }
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Back

            CGPROGRAM
            #pragma vertex vertInk
            #pragma fragment frag
            #pragma multi_compile_instancing

            v2f vertInk(appdata v)
            {
                v2f o = vert(v);
                if (_InkOff > 0.5) o.pos = float4(2, 2, 2, 1);   // extra glow effect: the ink is already drawn once
                return o;
            }

            float4 SampleInk(float2 uv, float2 dx, float2 dy)
            {
                if (!InkUV(uv, dx, dy)) return 0;
                float4 raw = tex2Dgrad(_Decal, AUV(uv), dx / AnimGrid(), dy / AnimGrid());
                float a = InkAlpha(raw.a, uv);
                return float4(raw.rgb * _Tint.rgb * _Brightness * a, a);   // premultiplied
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 dx = ddx(i.uv), dy = ddy(i.uv);
                // a tattoo wider than the limb keeps wrapping round and overlaps itself (like a long sticker on a bottle)
                bool wraps = any(abs(i.turn) > 1e-5);
                float4 acc = 0;
                [unroll] for (int k = -2; k <= 2; k++)
                {
                    if (k != 0 && !wraps) continue;
                    float4 c = SampleInk(i.uv + k * i.turn, dx, dy);
                    acc = c + acc * (1 - c.a);
                }
                float a = acc.a;
                float3 ink = a > 1e-4 ? acc.rgb / a : 0;
                // ink replaces the skin colour: multiply the lit skin by ink / skin, so colours come out like painted skin
                float3 skin = max(i.skin, 0.04);
                float3 f = lerp(1.0, ink / skin, a);
                return fixed4(saturate(f * 0.5), 1);
            }
            ENDCG
        }

        // ---- pass 2: glow (additive light, steady or driven by AudioLink)
        Pass
        {
            Name "GLOW"
            Blend One One
            Stencil { Ref [_Order] Comp GEqual }
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Back

            CGPROGRAM
            #pragma vertex vertGlow
            #pragma fragment fragGlow
            #pragma multi_compile_instancing

            v2f vertGlow(appdata v)
            {
                v2f o = vert(v);
                if (_Glow < 0.5) o.pos = float4(2, 2, 2, 1);   // glow off: outside the screen, nothing is drawn
                return o;
            }

            // ---------- AudioLink access (with a fake 120 BPM beat in the Unity editor preview)
            bool NoMusic() { return _ALMusic < 0.5; }                                  // "Ignore music": the motion runs on its own clock
            bool ALAvailable() { return !NoMusic() && _AudioTexture_TexelSize.z > 16; }
            bool Fake() { return NoMusic() || (!ALAvailable() && _ALFake > 0.5); }
            float FakeTempo() { return NoMusic() ? (_ALSpeed < 0.01 ? 1 : _ALSpeed) : 1; }  // own beat follows Speed
            float Clock() { return _ALFake > 0.5 ? _ALFake : _Time.y; }
            float4 ALData(float2 xy) { return tex2Dlod(_AudioTexture, float4((floor(xy) + 0.5) * _AudioTexture_TexelSize.xy, 0, 0)); }
            float Hash(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }

            // band level 0..1, `delay` 0..1 = how far back in the history (about 0.7 s)
            float Gain() { return _ALGain < 0.01 ? 1 : _ALGain; }   // 0 = saved before Sensitivity existed

            float Band(float band, float delay)
            {
                if (ALAvailable())
                {
                    float x = min(delay * 60, 126);
                    return min(lerp(ALData(float2(x, band)).r, ALData(float2(x + 1, band)).r, frac(x)) * Gain(), 1.5);
                }
                if (Fake()) return exp(-6 * frac(Clock() * 2 * FakeTempo() - delay * 0.7 - band * 0.25));
                return 0;
            }

            // smoothed loudness of a band 0..1 (for the VU meter)
            float Smooth(float band)
            {
                if (ALAvailable()) return saturate(ALData(float2(4, 28 + band)).r * Gain());
                if (Fake()) return 0.55 + 0.4 * sin(Clock() * 1.7 + band) * sin(Clock() * 0.6);
                return 0;
            }

            // audio waveform -1..1 at position x (0..1)
            float Waveform(float x)
            {
                if (ALAvailable()) { float i = floor(x * 511); return ALData(float2(fmod(i, 128), 6 + floor(i / 128))).r; }
                if (Fake()) return 0.6 * sin(x * 25 + Clock() * 9) * sin(x * 7 - Clock() * 3) * (0.4 + Band(0, 0));
                return 0;
            }

            // 0..1 position used to move the music through the tattoo
            float MotionT(float2 uv)
            {
                if (_ALMode > 0.5 && _ALMode < 1.5) return uv.y;
                if (_ALMode > 1.5 && _ALMode < 2.5) return 1 - uv.y;
                if (_ALMode > 2.5 && _ALMode < 3.5) return saturate(length(uv - 0.5) * 2);
                if (_ALMode > 3.5 && _ALMode < 4.5) return uv.x;
                return uv.y;
            }

            // glow level at this spot for the chosen motion (before Strength / Glow when quiet)
            // AudioLink chronotensity: a clock that runs at the speed of the music (smooth variants 1, 3, 5, 7)
            bool UseChrono() { return _ALChrono > 0.5 && !NoMusic() && (ALAvailable() || Fake()); }
            float ChronoClock(float band)
            {
                if (!ALAvailable())   // editor preview: speeds up on each fake kick, so you can see the idea
                {
                    float t = Clock();
                    if (_ALChrono < 1.5) return t * 0.4 + 0.6 * (floor(t * 2) + 1 - exp(-6 * frac(t * 2)));
                    if (_ALChrono < 2.5) return sin(t * 3.1416) * 0.6 + t * 0.1;
                    float beat = floor(t * 2), fr = frac(t * 2);
                    if (_ALChrono < 3.5) return beat * 0.4 + saturate(fr * 2.5 - 0.6) * 0.4;                       // stands on the kick, moves after
                    return beat * 0.3 + (fr < 0.25 ? -0.4 * fr : -0.1 + (fr - 0.25) / 0.75 * 0.4);                  // a step back on the kick
                }
                float4 raw = ALData(float2(16 + (_ALChrono - 1) * 2 + 1, 28 + band));
                uint v = (uint)raw.r + (uint)raw.g * 1024u + (uint)raw.b * 1048576u + (uint)raw.a * 1073741824u;
                return (v % 20000000u) / 200000.0;   // loops every 100 "seconds"
            }

            float Motion(float2 uv)
            {
                float sp = _ALSpeed < 0.01 ? 1 : _ALSpeed;                        // 0 = projects from before the Speed setting
                float m = _ALMode, b = _ALBand, T = (UseChrono() ? ChronoClock(b) : Clock()) * sp;
                if (m < 0.5) return Band(b, 0);                                   // Pulse (ignoring music: its own beat at Speed)
                if (m < 4.5)                                                       // Waves
                {
                    if (sp >= 1 && !NoMusic() && !UseChrono()) return Band(b, MotionT(uv) / sp);   // the music's own history runs through the tattoo
                    // slower than the music (or ignoring it): a glowing band drifts through the tattoo at Speed
                    float pos = frac(T * 0.5);
                    float d = abs(MotionT(uv) - pos); d = min(d, 1 - d);
                    return exp(-d * 9) * (NoMusic() ? 1 : 0.25 + Band(b, 0));  // with music each kick lights it up
                }
                if (m < 5.5)                                                       // VU meter: fills up with the loudness
                {
                    float v = Smooth(b);
                    return (1 - smoothstep(v - 0.02, v + 0.02, uv.y)) * (0.5 + 0.5 * v);
                }
                if (m < 6.5)                                                       // Sparkle
                {
                    float2 g = uv * 40, cell = floor(g);
                    float h = Hash(cell);
                    float n = floor(T * 4 + h * 10);
                    float on = step(1 - (0.06 + 0.6 * Band(b, 0)), Hash(cell + n * 17.13));
                    float dotShape = saturate(1 - length(frac(g) - 0.5) * 2.2);
                    return on * dotShape * 2;
                }
                if (m < 7.5)                                                       // Radar sweep
                {
                    float2 d = uv - 0.5;
                    float ang = atan2(d.y, d.x) / 6.2832 + 0.5;
                    float trail = frac(T * 0.5 - ang);
                    return exp(-trail * 7) * (0.35 + Band(b, 0));
                }
                if (m < 8.5)                                                       // Strobe / glitch
                {
                    float frame = floor(T * 14);
                    float a = Band(b, 0);
                    float row = floor(uv.y * 22);
                    float bars = step(Hash(float2(row, frame)), a * 1.2);            // chopped bars on the kick
                    float neon = step(0.08, Hash(float2(frame, 7.7)));               // a broken neon tube: drops out now and then
                    return max(bars, 0.35 * neon) * neon;
                }
                if (m < 9.5) return saturate(Band(b, 0) + 0.7 * Band(b, 0.22 / sp));    // Heartbeat: tu-dum from every kick
                if (m < 10.5)                                                      // Breathe: slow, even without music
                {
                    float breath = 0.5 + 0.5 * sin(T * 1.3);
                    return breath * breath * (0.7 + 0.6 * Smooth(b));
                }
                if (m < 11.5) return Band(clamp(floor(uv.y * 4), 0, 3), 0);       // 4 bands: bass at the bottom ... treble at the top
                if (m > 12.5)                                                      // Strobe: the whole glow flashes fast while the band hits
                {
                    float a = Band(b, 0);
                    float flash = step(0.5, frac(T * 12));
                    return flash * smoothstep(0.2, 0.45, a) * (0.7 + 0.6 * a);
                }
                // Waveform: the real sound wave runs across the tattoo like an oscilloscope
                float w = Waveform(uv.x);
                float dist = abs(uv.y - (0.5 + w * 0.45));
                return exp(-dist * 45) * 1.5;
            }

            float3 GlowTint(float t, float3 inkRgb)
            {
                if (_GlowColorMode < 0.5) return inkRgb;
                if (_GlowColorMode > 2.5 && ALAvailable()) return ALData(float2(0, 23)).rgb;
                if (_GlowColorMode > 1.5 && _GlowColorMode < 2.5)
                {
                    if (ALAvailable()) return ALData(float2(t * 127, 24)).rgb;
                    if (_ALFake > 0.5) { float h = frac(t + _ALFake * 0.1); return saturate(abs(frac(h + float3(0, 2, 1) / 3) * 6 - 3) - 1); }
                }
                return _GlowColor.rgb;
            }

            // how much of this pixel belongs to the glowing part
            float GlowWeight(float2 uv, float3 raw, float2 dx, float2 dy)
            {
                // whole tattoo / mask image: the mask (white texture when none) decides; picked colours: colours AND the zone
                float4 z = tex2Dgrad(_GlowMask, AUV(uv), dx / AnimGrid(), dy / AnimGrid());
                float zone = dot(z.rgb, 1.0 / 3) * z.a;
                if (_GlowArea < 0.5 || _GlowArea > 1.5) return zone;
                // picked colours: compare in (roughly) perceptual space
                float3 g = sqrt(saturate(raw));
                float4 keys[8] = { _GlowKey0, _GlowKey1, _GlowKey2, _GlowKey3, _GlowKey4, _GlowKey5, _GlowKey6, _GlowKey7 };
                float best = 0;
                [unroll] for (int n = 0; n < 8; n++)
                {
                    float d = distance(g, sqrt(saturate(keys[n].rgb))) / 1.732;
                    float w = 1 - smoothstep(_GlowTol * 0.5, _GlowTol, d);
                    if (n < _GlowKeyCount) best = max(best, w);
                }
                return best * zone;   // only inside the painted zone (no zone = everywhere)
            }

            fixed4 fragGlow(v2f i) : SV_Target
            {
                float2 dx0 = ddx(i.uv), dy0 = ddy(i.uv);
                bool wraps = any(abs(i.turn) > 1e-5);
                float4 acc = 0;   // premultiplied glow, alpha = ink coverage (front ink hides glow behind it)
                [unroll] for (int k = -2; k <= 2; k++)
                {
                    if (k != 0 && !wraps) continue;
                    float2 uv = i.uv + k * i.turn, dx = dx0, dy = dy0;
                    if (!InkUV(uv, dx, dy)) continue;
                    float4 raw = tex2Dgrad(_Decal, AUV(uv), dx / AnimGrid(), dy / AnimGrid());
                    float a = InkAlpha(raw.a, uv);
                    float w = GlowWeight(uv, raw.rgb, dx, dy);
                    float level = _AL > 0.5 ? _GlowBase + Motion(uv) * _GlowStrength : _GlowStrength * 0.5;
                    float3 col = GlowTint(MotionT(uv), raw.rgb * _Tint.rgb * _Brightness) * level * w;
                    acc = float4(col * a, a) + acc * (1 - a);
                }
                return fixed4(acc.rgb, 0);
            }
            ENDCG
        }

        // ---- pass 3: mark where this tattoo's ink is, so the tattoos below it don't draw there
        Pass
        {
            Name "COVER"
            ColorMask 0
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Back
            Stencil { Ref [_Order] Comp GEqual Pass Replace }

            CGPROGRAM
            #pragma vertex vertCover
            #pragma fragment fragCover
            #pragma multi_compile_instancing

            v2f vertCover(appdata v)
            {
                v2f o = vert(v);
                if (_Order < 0.5) o.pos = float4(2, 2, 2, 1);   // no order set: nothing to cover
                return o;
            }

            // cover zone: painted parts of the image hide the tattoos below even where there is no ink
            float CoverZone(v2f i)
            {
                bool wraps = any(abs(i.turn) > 1e-5);
                float c = 0;
                [unroll] for (int k = -2; k <= 2; k++)
                {
                    if (k != 0 && !wraps) continue;
                    float2 uv = i.uv + k * i.turn, dx = 0, dy = 0;
                    if (!InkUV(uv, dx, dy)) continue;
                    c = max(c, tex2Dlod(_CoverMask, float4(uv, 0, 0)).r);
                }
                return c;
            }

            fixed4 fragCover(v2f i) : SV_Target
            {
                clip(max(InkCover(i), CoverZone(i)) - 0.35);
                return 0;
            }
            ENDCG
        }
    }
    Fallback Off
}
