// The festive tree's snowflakes drifting down the atrium. UV1.x = the flake's height in the cloud (0..1),
// UV1.y = random phase. _MinY/_MaxY = the cloud's object-space height range (set from the mesh bounds by
// the editor), each flake falls through it and wraps back to the top as a whole.
Shader "Hallow/Snowfall"
{
    Properties
    {
        [HDR] _Color ("Colour", Color) = (1,1,1,1)
        _MinY ("Bottom (object space)", Float) = 0
        _MaxY ("Top (object space)", Float) = 10
        _Fall ("Fall time (seconds, whole height)", Float) = 26
        _Sway ("Sway (fraction of height)", Float) = 0.02
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            float4 _Color;
            float _MinY, _MaxY, _Fall, _Sway;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv1 : TEXCOORD1;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                UNITY_FOG_COORDS(0)
            };

            v2f vert(appdata v)
            {
                v2f o;
                float range = max(_MaxY - _MinY, 0.001);
                float h = v.uv1.x;
                float ph = v.uv1.y;
                float fallen = frac(h - _Time.y * (0.75 + 0.5 * ph) / max(_Fall, 0.1));
                float3 p = v.vertex.xyz;
                p.y += (fallen - h) * range;
                float a = _Time.y * (0.4 + 0.4 * ph) + ph * 6.2832;
                p.x += sin(a) * _Sway * range;
                p.z += cos(a * 0.8) * _Sway * range;
                o.pos = UnityObjectToClipPos(float4(p, 1));
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float4 c = _Color;
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }
}
