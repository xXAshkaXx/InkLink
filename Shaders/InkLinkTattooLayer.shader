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
        [Enum(Pulse,0,Wave up,1,Wave down,2,Wave from centre,3,Wave sideways,4)] _ALMode ("Motion", Float) = 0
        [HideInInspector] _ALFake ("Editor preview clock (0 = off)", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+20" "RenderType" = "Transparent" "IgnoreProjector" = "True" "VRCFallback" = "Hidden" }

        CGINCLUDE
        #include "UnityCG.cginc"

        sampler2D _Decal, _SkinTex, _GlowMask;
        float4 _Tint, _SkinColor, _GlowColor;
        float4 _GlowKey0, _GlowKey1, _GlowKey2, _GlowKey3, _GlowKey4, _GlowKey5, _GlowKey6, _GlowKey7;
        float _Opacity, _FlipX, _Brightness, _EdgeFade;
        float _Glow, _GlowArea, _GlowKeyCount, _GlowTol, _GlowColorMode, _GlowStrength, _GlowBase, _AL, _ALBand, _ALMode, _ALFake;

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
            return all(uv >= 0) && all(uv <= 1);
        }

        float InkAlpha(float rawA, float2 uv)
        {
            float a = rawA * _Tint.a * _Opacity;
            if (_EdgeFade > 0.001) a *= smoothstep(0, _EdgeFade, uv.x) * smoothstep(0, _EdgeFade, 1 - uv.x);
            return a;
        }
        ENDCG

        // ---- pass 1: ink (multiply blend: result = 2 * src * dst, src 0.5 = unchanged skin)
        Pass
        {
            Blend DstColor SrcColor
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            float4 SampleInk(float2 uv, float2 dx, float2 dy)
            {
                if (!InkUV(uv, dx, dy)) return 0;
                float4 raw = tex2Dgrad(_Decal, uv, dx, dy);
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

            bool ALAvailable() { return _AudioTexture_TexelSize.z > 16; }
            float4 ALData(float2 xy) { return tex2Dlod(_AudioTexture, float4((floor(xy) + 0.5) * _AudioTexture_TexelSize.xy, 0, 0)); }

            // 0..1 position used to move the music through the tattoo
            float MotionT(float2 uv)
            {
                if (_ALMode < 0.5) return 0;
                if (_ALMode < 1.5) return uv.y;
                if (_ALMode < 2.5) return 1 - uv.y;
                if (_ALMode < 3.5) return saturate(length(uv - 0.5) * 2);
                return uv.x;
            }

            // music level 0..1 at this spot (t = how far back in the AudioLink history)
            float Audio(float t)
            {
                if (ALAvailable())
                {
                    float x = t * 60;
                    float a = ALData(float2(x, _ALBand)).r, b = ALData(float2(x + 1, _ALBand)).r;
                    return lerp(a, b, frac(x));
                }
                if (_ALFake > 0.5)   // Unity editor preview only: a fake 120 BPM beat so you can see the effect
                {
                    float ph = frac(_ALFake * 2 - t * 0.7 - _ALBand * 0.25);
                    return exp(-6 * ph);
                }
                return 0;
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
                if (_GlowArea < 0.5) return 1;
                if (_GlowArea > 1.5) { float4 m = tex2Dgrad(_GlowMask, uv, dx, dy); return dot(m.rgb, 1.0 / 3) * m.a; }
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
                return best;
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
                    float4 raw = tex2Dgrad(_Decal, uv, dx, dy);
                    float a = InkAlpha(raw.a, uv);
                    float w = GlowWeight(uv, raw.rgb, dx, dy);
                    float t = MotionT(uv);
                    float level = _AL > 0.5 ? _GlowBase + Audio(t) * _GlowStrength : _GlowStrength * 0.5;
                    float3 col = GlowTint(_ALMode < 0.5 ? uv.y : t, raw.rgb * _Tint.rgb * _Brightness) * level * w;
                    acc = float4(col * a, a) + acc * (1 - a);
                }
                return fixed4(acc.rgb, 0);
            }
            ENDCG
        }
    }
    Fallback Off
}
