// InkLink - "Tattoo layer" output.
// A thin copy of the skin where the tattoo is, drawn right on top of the body with the same skinning and blendshapes.
// UV0 = position inside the tattoo image (0..1), UV1 = the body's own UV (to read the skin colour under it).
// It works like real ink: it multiplies the lit skin underneath, so the skin's lighting, shine, matcaps and shadows
// stay exactly as they are, and the tattoo keeps the full resolution of its own image.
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
    }
    SubShader
    {
        // after the opaque body; multiply blend: result = 2 * src * dst  (src 0.5 = unchanged skin)
        Tags { "Queue" = "Geometry+20" "RenderType" = "Transparent" "IgnoreProjector" = "True" "VRCFallback" = "Hidden" }
        Blend DstColor SrcColor
        ZWrite Off
        ZTest LEqual
        Offset -1, -1
        Cull Back

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _Decal, _SkinTex;
            float4 _Tint, _SkinColor;
            float _Opacity, _FlipX, _Brightness, _EdgeFade;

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

            float4 SampleInk(float2 uv, float2 dx, float2 dy)
            {
                if (_FlipX > 0.5) { uv.x = 1 - uv.x; dx.x = -dx.x; dy.x = -dy.x; }
                if (any(uv < 0) || any(uv > 1)) return 0;
                float4 ink = tex2Dgrad(_Decal, uv, dx, dy) * _Tint;
                ink.rgb *= _Brightness;
                float a = ink.a * _Opacity;
                if (_EdgeFade > 0.001) a *= smoothstep(0, _EdgeFade, uv.x) * smoothstep(0, _EdgeFade, 1 - uv.x);
                return float4(ink.rgb * a, a);   // premultiplied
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
    }
    Fallback Off
}
