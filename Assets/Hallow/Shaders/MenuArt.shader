// Main menu: the user's poster (Asset/photo_2026-12-10_18-49-09.jpg) drawn exactly as it is, with
// effects that only bring it to life. Rendered by MainMenuController with Graphics.Blit into a
// RenderTexture that UI Toolkit shows full screen. Coordinates are poster pixels (1280x720, y down).
//   - flames, muzzle flashes and tracers flicker (and shimmer with heat)
//   - searchlight beams carry drifting dust, red flare smoke rises, police lights flash red / blue
//   - biohazard signs pulse green, a light sweep runs over the metal title
//   - embers rise, low fog drifts over the horde
//   - the drawn buttons glow on hover / darken on press; everything blurs and dims behind a panel
Shader "Hallow/MenuArt"
{
    Properties
    {
        _MainTex ("Menu art", 2D) = "black" {}
        _ArtSize ("Art size (px)", Vector) = (1280, 720, 0, 0)
        _Btn0 ("PLAY rect (x0 y0 x1 y1)", Vector) = (183, 631, 393, 686)
        _Btn1 ("MULTIPLAYER rect", Vector) = (418, 631, 627, 686)
        _Btn2 ("SETTINGS rect", Vector) = (653, 631, 861, 686)
        _Btn3 ("QUIT rect", Vector) = (887, 631, 1095, 686)
        _Hover ("Hover amount per button", Vector) = (0, 0, 0, 0)
        _Press ("Press amount per button", Vector) = (0, 0, 0, 0)
        _Dim ("Dim + blur (panel open)", Range(0, 1)) = 0
        _Police ("Police lights left.xy right.xy", Vector) = (255, 512, 865, 518)
        _Bio ("Biohazard signs left.xy right.xy", Vector) = (458, 93, 822, 93)
        _Flares ("Red flares left.xy right.xy", Vector) = (197, 513, 1120, 514)
        _Title ("Title plate rect", Vector) = (417, 35, 862, 182)
        _Building ("Building rect", Vector) = (255, 180, 1065, 500)
        _Strength ("Effect strength", Range(0, 2)) = 1
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _ArtSize, _Btn0, _Btn1, _Btn2, _Btn3, _Hover, _Press;
            float4 _Police, _Bio, _Flares, _Title, _Building;
            float _Dim, _Strength;

            // ------------------------------------------------------------ helpers

            float3 ToGamma(float3 c)
            {
            #if UNITY_COLORSPACE_GAMMA
                return c;
            #else
                return LinearToGammaSpace(c);
            #endif
            }

            float3 ToLinear(float3 c)
            {
            #if UNITY_COLORSPACE_GAMMA
                return c;
            #else
                return GammaToLinearSpace(c);
            #endif
            }

            float3 Art(float2 uv) { return ToGamma(tex2D(_MainTex, uv).rgb); }

            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float a = Hash(i), b = Hash(i + float2(1, 0)), c = Hash(i + float2(0, 1)), d = Hash(i + 1);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float Fbm(float2 p)
            {
                float s = 0.0, a = 0.5;
                for (int k = 0; k < 4; k++)
                {
                    s += a * Noise(p);
                    p = p * 2.03 + 17.1;
                    a *= 0.5;
                }
                return s;
            }

            float Glow(float2 px, float2 c, float r)
            {
                float2 d = (px - c) / r;
                return exp(-dot(d, d));
            }

            float InRect(float2 px, float4 r)
            {
                return step(r.x, px.x) * step(px.x, r.z) * step(r.y, px.y) * step(px.y, r.w);
            }

            float BoxDistance(float2 p, float4 r)
            {
                float2 c = (r.xy + r.zw) * 0.5;
                float2 h = (r.zw - r.xy) * 0.5;
                float2 q = abs(p - c) - h;
                return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);
            }

            // drawn button: halo + rim when hovered (PLAY also breathes while nothing is hovered),
            // a light sweep across its face, darker while pressed
            void Button(inout float3 col, float2 px, float4 r, float hover, float press, float idle, float3 tint, float t)
            {
                float sd = BoxDistance(px, r);
                float inside = 1.0 - smoothstep(-1.0, 1.0, sd);
                float a = max(hover, idle);
                col *= 1.0 + inside * hover * 0.28;
                col += tint * exp(-max(sd, 0.0) / 7.0) * (1.0 - inside) * a * 0.55;
                col += tint * exp(-abs(sd) / 2.0) * a * 0.45;
                float w = r.z - r.x;
                float sx = r.x - 60.0 + frac(t * 0.7) * (w + 120.0);
                float sweep = exp(-pow((px.x - sx + (px.y - r.y) * 0.6) / 14.0, 2.0));
                col += sweep * inside * hover * 0.22;
                col *= 1.0 - inside * press * 0.28;
            }

            void Flare(inout float3 col, float2 px, float2 c, float t, float k)
            {
                float2 d = px - c;
                float width = 26.0 + max(-d.y, 0.0) * 0.35;
                float plume = exp(-pow(d.x / width, 2.0)) * smoothstep(20.0, -10.0, d.y) * smoothstep(-260.0, -60.0, d.y);
                float smoke = Fbm(float2(px.x * 0.02, px.y * 0.012 + t * 0.5) + c * 0.01);
                col += float3(0.9, 0.18, 0.12) * plume * (smoke - 0.35) * 0.35 * k;
                col += float3(1.0, 0.25, 0.15) * Glow(px, c, 18.0) * (0.25 + 0.25 * Noise(float2(t * 9.0, c.x))) * k;
            }

            // ------------------------------------------------------------ picture

            float4 frag(v2f_img i) : SV_Target
            {
                float2 uv = i.uv;
                float2 px = float2(uv.x, 1.0 - uv.y) * _ArtSize.xy;
                float t = _Time.y;
                float k = _Strength;

                float3 g0 = Art(uv);
                float lum = dot(g0, float3(0.299, 0.587, 0.114));
                float mx = max(g0.r, max(g0.g, g0.b));
                float mn = min(g0.r, min(g0.g, g0.b));
                float sat = (mx - mn) / max(mx, 1e-3);

                // flames, muzzle flashes, tracers: bright, warm, saturated
                float fire = saturate((g0.r - 0.62) * 4.0) * saturate((g0.r - g0.b - 0.3) * 3.0) * saturate(sat * 2.5 - 0.8);

                // heat shimmer inside the flames
                float2 wob = float2(Noise(px * 0.09 + float2(0.0, -t * 4.0)), Noise(px * 0.09 + float2(5.2, -t * 3.3))) - 0.5;
                float3 col = Art(uv + wob * fire * 2.2 * k / _ArtSize.xy);

                // flicker: slow breathing flames mixed with strobing muzzle flashes
                float breathe = Noise(px * 0.025 + float2(t * 5.0, t * 3.1));
                float burst = Hash(floor(px / 48.0) + floor(t * 13.0));
                float f = lerp(breathe, burst, 0.45);
                col *= 1.0 + fire * (f - 0.45) * 0.55 * k;
                col += fire * g0 * f * 0.18 * k;

                // searchlight beams: dust drifting through the light
                float title = InRect(px, _Title + float4(-30.0, -20.0, 30.0, 20.0));
                float beam = saturate((lum - 0.28) * 3.0) * saturate(1.0 - sat * 1.8) * (1.0 - InRect(px, _Building))
                             * (1.0 - smoothstep(330.0, 420.0, px.y)) * (1.0 - title);
                float dust = Fbm(px * 0.013 + float2(t * 0.06, -t * 0.11));
                col += beam * (dust - 0.45) * 0.35 * k;
                col += beam * 0.06 * sin(t * 0.7 + px.x * 0.004) * k;

                // biohazard signs pulse
                float pulse = 0.5 + 0.5 * sin(t * 2.4);
                float green = saturate((g0.g - max(g0.r, g0.b) - 0.12) * 5.0);
                float bioNear = max(Glow(px, _Bio.xy, 30.0), Glow(px, _Bio.zw, 30.0));
                col += green * bioNear * pulse * float3(0.25, 0.7, 0.2) * k;
                col += float3(0.15, 0.55, 0.12) * max(Glow(px, _Bio.xy, 34.0), Glow(px, _Bio.zw, 34.0)) * pulse * 0.35 * k;

                // light sweep over the metal letters every few seconds
                float metal = saturate((lum - 0.42) * 3.0) * saturate(1.0 - sat * 1.6);
                float cyc = frac(t / 6.5);
                float bandX = lerp(_Title.x - 120.0, _Title.z + 120.0, saturate(cyc / 0.35));
                float along = px.x + (px.y - _Title.y) * 0.45;
                float shine = exp(-pow((along - bandX) / 16.0, 2.0)) * step(cyc, 0.35);
                col += shine * metal * InRect(px, _Title) * 0.55 * k;

                // police cars: red / blue, double flash
                float phase = frac(t * 1.25);
                float strobe = 0.55 + 0.45 * step(0.5, frac(t * 7.5));
                float red = step(phase, 0.5) * strobe;
                float blue = (1.0 - step(phase, 0.5)) * strobe;
                float2 lRed = _Police.xy + float2(7.0, -1.0), lBlue = _Police.xy + float2(-7.0, 0.0);
                float2 rRed = _Police.zw + float2(10.0, -1.0), rBlue = _Police.zw + float2(-10.0, 2.0);
                col += float3(1.0, 0.12, 0.08) * red * (Glow(px, lRed, 6.0) * 0.9 + Glow(px, lRed, 38.0) * 0.18 +
                                                        Glow(px, rRed, 7.0) * 0.9 + Glow(px, rRed, 45.0) * 0.2) * k;
                col += float3(0.15, 0.35, 1.0) * blue * (Glow(px, lBlue, 6.0) * 0.9 + Glow(px, lBlue, 38.0) * 0.18 +
                                                         Glow(px, rBlue, 7.0) * 0.9 + Glow(px, rBlue, 45.0) * 0.2) * k;

                // red flares: smoke rising, flame flickering
                Flare(col, px, _Flares.xy, t, k);
                Flare(col, px, _Flares.zw, t, k);

                // low fog drifting over the horde (kept off the buttons)
                float fogBand = smoothstep(420.0, 560.0, px.y) * (1.0 - smoothstep(600.0, 650.0, px.y));
                float fogN = Fbm(float2(px.x * 0.006 + t * 0.035, px.y * 0.018 - t * 0.01));
                col = lerp(col, float3(0.42, 0.45, 0.52), fogBand * saturate(fogN - 0.35) * 0.32 * k);

                // embers rising
                float e = 0.0;
                [unroll] for (int l = 0; l < 2; l++)
                {
                    float cell = l == 0 ? 52.0 : 31.0;
                    float speed = l == 0 ? 42.0 : 26.0;
                    float2 q = px + float2(sin(t * 0.8 + px.y * 0.013 + l * 2.0) * 10.0, t * speed);
                    float2 id = floor(q / cell);
                    float2 fq = frac(q / cell);
                    float h = Hash(id + l * 31.7);
                    float2 c = float2(Hash(id + 3.1), Hash(id + 9.7)) * 0.7 + 0.15;
                    float d = length((fq - c) * cell);
                    float twinkle = 0.55 + 0.45 * sin(t * (4.0 + h * 6.0) + h * 50.0);
                    e += step(0.72, h) * smoothstep(1.7, 0.2, d) * twinkle * (l == 0 ? 1.0 : 0.55);
                }
                float emberZone = smoothstep(80.0, 420.0, px.y) * (1.0 - smoothstep(615.0, 640.0, px.y));
                col += float3(1.0, 0.5, 0.16) * e * emberZone * 0.85 * k;

                // the drawn buttons
                float anyHover = max(max(_Hover.x, _Hover.y), max(_Hover.z, _Hover.w));
                float playIdle = (0.5 + 0.5 * sin(t * 2.0)) * 0.3 * (1.0 - anyHover);
                float3 orange = float3(1.0, 0.55, 0.15), teal = float3(0.25, 0.85, 1.0);
                Button(col, px, _Btn0, _Hover.x, _Press.x, playIdle, orange, t);
                Button(col, px, _Btn1, _Hover.y, _Press.y, 0.0, teal, t);
                Button(col, px, _Btn2, _Hover.z, _Press.z, 0.0, teal, t);
                Button(col, px, _Btn3, _Hover.w, _Press.w, 0.0, teal, t);

                // a panel is open: blur and darken the picture behind it
                if (_Dim > 0.001)
                {
                    float2 o = _Dim * 3.5 / _ArtSize.xy;
                    float3 b = Art(uv) * 0.2;
                    b += (Art(uv + float2(o.x, 0)) + Art(uv - float2(o.x, 0)) + Art(uv + float2(0, o.y)) + Art(uv - float2(0, o.y))) * 0.12;
                    b += (Art(uv + o) + Art(uv - o) + Art(uv + float2(o.x, -o.y)) + Art(uv + float2(-o.x, o.y))) * 0.08;
                    col = lerp(col, b * 0.4, _Dim * 0.85);
                }

                // a breath of film grain
                col += (Hash(px * 1.7 + frac(t * 7.3) * 91.0) - 0.5) * 0.025 * k;
                return float4(ToLinear(saturate(col)), 1.0);
            }
            ENDCG
        }
    }
}
