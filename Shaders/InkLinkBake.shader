// InkLink - renders tattoo decals straight into a mesh's UV space.
// Pass 0 "Ink":       draws one decal layer onto the ink buffer (premultiplied alpha, stacks layers)
// Pass 1 "Coverage":  marks which texels are covered by the mesh's UV islands
// Pass 2 "Dilate":    pushes ink a few texels out of the UV islands (no seams lines after mipmapping)
// Pass 3 "Composite": base texture + ink buffer -> final texture (keeps base alpha)
Shader "Hidden/InkLink/Bake"
{
    Properties
    {
        _MainTex ("Base", 2D) = "white" {}
        _Ink ("Ink", 2D) = "black" {}
        _Cov ("Coverage", 2D) = "black" {}
        _Decal ("Decal", 2D) = "black" {}
    }
    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex, _Ink, _Cov, _Decal;
    float4 _MainTex_TexelSize;

    // decal placement (world space, meters)
    float3 _Origin;      // bone start
    float3 _Axis;        // unit, "up" direction of the decal along the bone
    float3 _Fwd;         // unit, angle 0 direction around the bone (avatar front)
    float3 _Side;        // unit, angle +90 direction
    float  _Mode;        // 0 = cylinder wrap, 1 = planar, 2 = conform (sticker coords precomputed per vertex in uv2)
    float  _Center;      // position along the axis (m, from _Origin)
    float  _Angle;       // around the bone (rad)
    float  _Sideways;
    float  _UpDown;      // up/down shift on the skin (m)    // left/right shift on the skin (m, as seen from outside)
    float2 _Size;        // width, height (m)
    float  _Rot;         // in-plane rotation (rad)
    float  _Radius;      // limb radius used to turn angles into meters
    float  _MaxRadius;   // ignore surface farther than this from the axis
    float  _SkipBreasts; // 1 = leave skin moving with breast bones bare (vertex colour G)
    float  _UseMask;     // 1 = only vertices weighted to the chosen bone(s)
    float3 _MidPoint;    // a point on the body's centre plane (hips)
    float3 _MidNormal;   // avatar's right direction
    float  _MidSide;     // +1 = right limb, -1 = left limb, 0 = centre body part (no clipping)
    float  _FlipX;
    float  _AnimCols, _AnimRows;   // animated tattoo: a grid of frames, the bake uses the first one
    float  _Opacity;
    float  _Brightness;
    float  _EdgeFade;
    float  _RepeatY;     // > 0 = the image repeats along its height this many times (Path shape)
    float  _Fill;        // 1 = the image goes exactly once around at every height (no gap on thicker parts)
    float  _Turns;       // extra turns drawn on each side for wide wraps (0 = single turn)    // 0..0.4 of the width
    float4 _Tint;

    struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; float4 color : COLOR; float4 uv2 : TEXCOORD1; };
    struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; float3 wnrm : TEXCOORD1; float mask : TEXCOORD2; float breast : TEXCOORD4; float4 dem : TEXCOORD3; };

    float4 UvToClip(float2 uv)
    {
        float4 p = float4(uv * 2.0 - 1.0, 0.5, 1.0);
        #if UNITY_UV_STARTS_AT_TOP
        p.y = -p.y;
        #endif
        return p;
    }

    v2f vertUV(appdata v)
    {
        v2f o;
        o.pos = UvToClip(v.uv);
        o.wpos = v.vertex.xyz;   // mesh is pre-baked into world space on the CPU
        o.wnrm = v.normal;
        o.mask = v.color.r;
        o.breast = v.color.g;
        o.dem = v.uv2;
        return o;
    }

    float WrapAngle(float a) { return a - 6.2831853 * floor((a + 3.1415927) / 6.2831853); }

    // decal-space point (meters) -> premultiplied colour; uv gradients passed in so sampling stays sharp and mip-correct
    float4 SampleDecal(float2 p, float2 gx, float2 gy)
    {
        float s = sin(_Rot), c = cos(_Rot);
        float2x2 R = float2x2(c, s, -s, c);
        p.x -= _Sideways;
        p.y -= _UpDown;
        float2 uv = mul(R, p) / _Size + 0.5;
        float2 dx = mul(R, gx) / _Size, dy = mul(R, gy) / _Size;
        if (_FlipX > 0.5) { uv.x = 1 - uv.x; dx.x = -dx.x; dy.x = -dy.x; }
        if (_RepeatY > 0) { if (uv.y < -0.01 || uv.y > _RepeatY) return 0; uv.y = frac(uv.y); }
        if (any(uv < 0) || any(uv > 1)) return 0;
        float2 g = float2(max(_AnimCols, 1), max(_AnimRows, 1));
        float2 auv = float2(clamp(uv.x, 0.002, 0.998), clamp(uv.y, 0.002, 0.998) + g.y - 1) / g;
        float4 col = tex2Dgrad(_Decal, auv, dx / g, dy / g) * _Tint;
        col.rgb *= _Brightness;
        if (_EdgeFade > 0.001) col.a *= smoothstep(0, _EdgeFade, uv.x) * smoothstep(0, _EdgeFade, 1 - uv.x);
        col.a *= _Opacity;
        return float4(col.rgb * col.a, col.a);
    }

    float4 fragInk(v2f i) : SV_Target
    {
        float3 q = i.wpos - _Origin;
        float along = dot(q, _Axis);
        float3 r = q - along * _Axis;
        float radial = length(r);
        float y = along - _Center;

        if (_Mode > 1.5)
        {
            // conform: sticker coordinates unfolded over the skin on the CPU
            float2 pc = i.dem.xy;
            float2 gxc = ddx(pc), gyc = ddy(pc);
            if (i.dem.w < 0.999) return 0;
            if ((_UseMask > 0.5 && i.mask < 0.5) || (_SkipBreasts > 0.5 && i.breast > 0.4)) return 0;
            if (_MidSide != 0 && _MidSide * dot(i.wpos - _MidPoint, _MidNormal) < 0) return 0;
            return SampleDecal(pc, gxc, gyc);
        }
        if (_Mode < 0.5)
        {
            // arc length on the real surface: a thick calf or thigh gets as many centimeters as it really has
            // (blended with the average radius so bumps like the knee cap don't wobble the image)
            float rr = _Fill > 0.5 ? _Size.x / 6.2831853 : lerp(_Radius, radial, 0.8);
            float theta = WrapAngle(atan2(dot(r, _Side), dot(r, _Fwd)) - _Angle);
            float x = -theta * rr;
            float circ = 6.2831853 * rr;
            // screen-space gradients without the jump where the angle wraps around
            float2 gx = float2(ddx(x), ddx(y)), gy = float2(ddy(x), ddy(y));
            if (abs(gx.x) > circ * 0.25) gx.x -= sign(gx.x) * circ;
            if (abs(gy.x) > circ * 0.25) gy.x -= sign(gy.x) * circ;
            if ((_UseMask > 0.5 && i.mask < 0.5) || (_SkipBreasts > 0.5 && i.breast > 0.4) || radial > _MaxRadius) return 0;
            // a left/right limb tattoo never crosses the body's centre line (e.g. between the legs)
            if (_MidSide != 0 && _MidSide * dot(i.wpos - _MidPoint, _MidNormal) < 0) return 0;
            // a tattoo wider than the limb keeps wrapping and overlaps itself, like a long sticker round a bottle:
            // each extra turn is drawn on top of the previous one
            float4 acc = 0;
            [unroll] for (int k = -2; k <= 2; k++)
            {
                if (abs(k) > _Turns) continue;
                float4 c = SampleDecal(float2(x + k * circ, y), gx, gy);
                acc = c + acc * (1 - c.a);
            }
            return acc;
        }
        else
        {
            float3 d = cos(_Angle) * _Fwd + sin(_Angle) * _Side;
            float3 t = -sin(_Angle) * _Fwd + cos(_Angle) * _Side;
            float x = -dot(r, t);
            float2 gx = float2(ddx(x), ddx(y)), gy = float2(ddy(x), ddy(y));
            if ((_UseMask > 0.5 && i.mask < 0.5) || (_SkipBreasts > 0.5 && i.breast > 0.4) || radial > _MaxRadius) return 0;
            if (_MidSide != 0 && _MidSide * dot(i.wpos - _MidPoint, _MidNormal) < 0) return 0;
            if (dot(r, d) <= 0 || dot(normalize(i.wnrm), d) < 0.15) return 0;
            return SampleDecal(float2(x, y), gx, gy);
        }
    }

    float4 fragCov(v2f i) : SV_Target { return 1; }

    struct v2fb { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
    v2fb vertBlit(appdata_img v) { v2fb o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord; return o; }

    float4 fragDilate(v2fb i) : SV_Target
    {
        // Graphics.Blit binds the source (the raw ink buffer) to _MainTex
        if (tex2Dlod(_Cov, float4(i.uv, 0, 0)).r > 0.5) return tex2Dlod(_MainTex, float4(i.uv, 0, 0));
        // outside the UV islands: copy the closest covered texel (up to 4 px away)
        float best = 1e9; float4 res = 0;
        [loop] for (int y = -4; y <= 4; y++)
        [loop] for (int x = -4; x <= 4; x++)
        {
            float2 o = float2(x, y) * _MainTex_TexelSize.xy;
            float d = x * x + y * y;
            if (d < best && tex2Dlod(_Cov, float4(i.uv + o, 0, 0)).r > 0.5)
            {
                best = d; res = tex2Dlod(_MainTex, float4(i.uv + o, 0, 0));
            }
        }
        return res;
    }

    float4 fragComposite(v2fb i) : SV_Target
    {
        float4 b = tex2D(_MainTex, i.uv);
        float4 k = tex2D(_Ink, i.uv);
        return float4(k.rgb + b.rgb * (1 - k.a), b.a);
    }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass { Name "Ink" Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vertUV
            #pragma fragment fragInk
            #pragma target 3.0
            ENDCG }
        Pass { Name "Coverage"
            CGPROGRAM
            #pragma vertex vertUV
            #pragma fragment fragCov
            ENDCG }
        Pass { Name "Dilate"
            CGPROGRAM
            #pragma vertex vertBlit
            #pragma fragment fragDilate
            #pragma target 3.0
            ENDCG }
        Pass { Name "Composite"
            CGPROGRAM
            #pragma vertex vertBlit
            #pragma fragment fragComposite
            ENDCG }
    }
}
