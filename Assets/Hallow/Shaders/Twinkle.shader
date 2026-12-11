// Festive tree lights. Each bulb has its own phase (UV1.x) and, on the generated garlands, its position
// along the garland (UV1.y >= 0) for a running "chase". Colour = HDR _Color x vertex colour, so it blooms.
// _Boost is raised by the gift tree when it drops presents (flash).
Shader "Hallow/Twinkle"
{
    Properties
    {
        [HDR] _Color ("Colour", Color) = (1,1,1,1)
        _Speed ("Twinkle speed", Float) = 2.2
        _Chase ("Chase speed", Float) = 0.35
        _Min ("Dim level", Range(0, 1)) = 0.22
        _Boost ("Boost", Float) = 1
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
            float _Speed, _Chase, _Min, _Boost;
            float _HallowTreeFlash; // global, set by GiftTree while it drops presents

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv1 : TEXCOORD1;
                float4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 col : TEXCOORD0;
                UNITY_FOG_COORDS(1)
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                float phase = v.uv1.x;
                float along = v.uv1.y;
                float t = _Time.y;
                float tw = 0.5 + 0.5 * sin(t * _Speed * (0.6 + phase) + phase * 6.2832);
                float k;
                if (along >= 0)
                {
                    float chase = 0.5 + 0.5 * sin(along * 90.0 - t * _Chase * 6.2832 * 4.0);
                    k = max(chase * chase * chase, tw * 0.45);
                }
                else k = tw * tw;
                o.col = _Color.rgb * v.color.rgb * lerp(_Min, 1.0, saturate(k)) * (_Boost + _HallowTreeFlash);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float4 c = float4(i.col, 1);
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }
}
