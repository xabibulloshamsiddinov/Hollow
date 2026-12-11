using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Hallow.EditorTools
{
    /// <summary>Tileable textures for the blockout campus, generated from noise (no texture assets were
    /// supplied for the environment). Written as PNGs to Art/Textures/Gen and regenerated only when
    /// <see cref="Version"/> changes.</summary>
    public static class ProceduralTextures
    {
        public const string Folder = "Assets/Hallow/Art/Textures/Gen";
        const int Version = 5;

        public static Texture2D Grass, GrassN, Asphalt, AsphaltN, Paving, PavingN, Plaster, PlasterN, Concrete, ConcreteN,
            Brick, BrickN, Metal, MetalN, Bark, BarkN, Leaves, LeavesN, Soft, Blood, Tuft, Macro, Beam, Cladding, CladdingN;

        // ------------------------------------------------------------------ noise (periodic, so it tiles)

        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xffffff) / 16777215f;
            }
        }

        static int Mod(int a, int m) => ((a % m) + m) % m;

        static float Value(float x, float y, int px, int py, int seed)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float fx = x - xi, fy = y - yi;
            float u = fx * fx * (3f - 2f * fx), v = fy * fy * (3f - 2f * fy);
            int x0 = Mod(xi, px), x1 = Mod(xi + 1, px), y0 = Mod(yi, py), y1 = Mod(yi + 1, py);
            float a = Hash(x0, y0, seed), b = Hash(x1, y0, seed), c = Hash(x0, y1, seed), d = Hash(x1, y1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
        }

        /// <summary>Fractal noise in [0,1] over the unit square, tiling; fx/fy = base cell counts.</summary>
        static float Fbm(float u, float v, int fx, int fy, int octaves, int seed, float gain = 0.5f)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                sum += amp * Value(u * fx, v * fy, fx, fy, seed + o * 31);
                norm += amp;
                amp *= gain;
                fx *= 2;
                fy *= 2;
            }
            return sum / norm;
        }

        static float Fbm(float u, float v, int f, int octaves, int seed) => Fbm(u, v, f, f, octaves, seed);

        static float Smooth(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));

        // ------------------------------------------------------------------ generation

        public static void Generate()
        {
            Directory.CreateDirectory(Folder);
            string marker = Path.Combine(Folder, "version.txt");
            bool fresh = File.Exists(marker) && File.ReadAllText(marker).Trim() == Version.ToString();
            if (!fresh)
            {
                Surface("Grass", 512, GrassPixel, 2.2f);
                Surface("Asphalt", 512, AsphaltPixel, 3f);
                Surface("Paving", 512, PavingPixel, 4f);
                Surface("Plaster", 512, PlasterPixel, 1.6f);
                Surface("Concrete", 512, ConcretePixel, 2f);
                Surface("Brick", 512, BrickPixel, 5f);
                Surface("Metal", 256, MetalPixel, 2f);
                Surface("Cladding", 512, CladdingPixel, 3f);
                Surface("Bark", 256, BarkPixel, 4f);
                Surface("Leaves", 256, LeavesPixel, 3f);
                Single("Soft", 128, SoftPixel);
                Single("Blood", 256, BloodPixel);
                Single("Macro", 256, (u, v) =>
                {
                    float n = Fbm(u, v, 3, 4, 901);
                    float g = Mathf.Lerp(0.36f, 0.64f, n);
                    return new Color(g, g, g, 1f);
                });
                TuftTexture();
                // lamp light cone: transparent at the ground, bright under the lamp head
                var beam = new Color[8 * 64];
                for (int y = 0; y < 64; y++)
                for (int x = 0; x < 8; x++)
                {
                    float t = y / 63f;
                    beam[y * 8 + x] = new Color(1f, 1f, 1f, Mathf.Pow(t, 2.2f) * Smooth(1f, 0.9f, t) * 0.9f + 0.03f * t);
                }
                Write("Beam", 8, 64, beam);
                File.WriteAllText(marker, Version.ToString());
                AssetDatabase.Refresh();
            }

            Grass = Import("Grass", false, true);
            GrassN = Import("Grass_N", true, true);
            Asphalt = Import("Asphalt", false, true);
            AsphaltN = Import("Asphalt_N", true, true);
            Paving = Import("Paving", false, true);
            PavingN = Import("Paving_N", true, true);
            Plaster = Import("Plaster", false, true);
            PlasterN = Import("Plaster_N", true, true);
            Concrete = Import("Concrete", false, true);
            ConcreteN = Import("Concrete_N", true, true);
            Brick = Import("Brick", false, true);
            BrickN = Import("Brick_N", true, true);
            Metal = Import("Metal", false, true);
            MetalN = Import("Metal_N", true, true);
            Cladding = Import("Cladding", false, true);
            CladdingN = Import("Cladding_N", true, true);
            Bark = Import("Bark", false, true);
            BarkN = Import("Bark_N", true, true);
            Leaves = Import("Leaves", false, true);
            LeavesN = Import("Leaves_N", true, true);
            Soft = Import("Soft", false, false, alpha: true);
            Blood = Import("Blood", false, false, alpha: true);
            Macro = Import("Macro", false, true);
            Tuft = Import("Tuft", false, false, alpha: true, coverage: true);
            Beam = Import("Beam", false, false, alpha: true);
        }

        /// <summary>Albedo + normal map from one function returning (color, height).</summary>
        static void Surface(string name, int size, Func<float, float, (Color c, float h)> pixel, float bump)
        {
            var col = new Color[size * size];
            var h = new float[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var (c, hh) = pixel((x + 0.5f) / size, (y + 0.5f) / size);
                col[y * size + x] = c;
                h[y * size + x] = hh;
            }
            Write(name, size, size, col);

            var nrm = new Color[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = h[y * size + Mod(x + 1, size)] - h[y * size + Mod(x - 1, size)];
                float dy = h[Mod(y + 1, size) * size + x] - h[Mod(y - 1, size) * size + x];
                var n = new Vector3(-dx * bump, -dy * bump, 1f).normalized;
                nrm[y * size + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
            }
            Write(name + "_N", size, size, nrm);
        }

        static void Single(string name, int size, Func<float, float, Color> pixel)
        {
            var col = new Color[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                col[y * size + x] = pixel((x + 0.5f) / size, (y + 0.5f) / size);
            Write(name, size, size, col);
        }

        static void Write(string name, int w, int h, Color[] pixels)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            tex.SetPixels(pixels);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(Folder, name + ".png"), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        static Texture2D Import(string name, bool normal, bool repeat, bool alpha = false, bool coverage = false)
        {
            string path = $"{Folder}/{name}.png";
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            bool dirty = false;
            void Set<T>(T current, T wanted, Action<T> apply)
            {
                if (!Equals(current, wanted))
                {
                    apply(wanted);
                    dirty = true;
                }
            }
            Set(imp.textureType, normal ? TextureImporterType.NormalMap : TextureImporterType.Default, v => imp.textureType = v);
            Set(imp.sRGBTexture, !normal, v => imp.sRGBTexture = v);
            Set(imp.wrapMode, repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, v => imp.wrapMode = v);
            Set(imp.alphaIsTransparency, alpha, v => imp.alphaIsTransparency = v);
            Set(imp.alphaSource, alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None, v => imp.alphaSource = v);
            Set(imp.anisoLevel, 8, v => imp.anisoLevel = v);
            Set(imp.mipmapEnabled, true, v => imp.mipmapEnabled = v);
            Set(imp.mipMapsPreserveCoverage, coverage, v => imp.mipMapsPreserveCoverage = v);
            if (coverage) Set(imp.alphaTestReferenceValue, 0.5f, v => imp.alphaTestReferenceValue = v);
            if (dirty) imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ------------------------------------------------------------------ surfaces

        static (Color, float) GrassPixel(float u, float v)
        {
            float large = Fbm(u, v, 3, 4, 11);
            float med = Fbm(u, v, 10, 3, 12);
            float fine = Fbm(u, v, 48, 2, 13);
            float blades = Fbm(u, v, 96, 24, 2, 14);
            var green = new Color(0.13f, 0.19f, 0.07f);
            var dry = new Color(0.3f, 0.27f, 0.13f);
            var dirt = new Color(0.19f, 0.14f, 0.1f);
            var c = Color.Lerp(green, dry, Smooth(0.42f, 0.78f, large));
            c = Color.Lerp(c, dirt, Smooth(0.6f, 0.82f, med * 0.65f + large * 0.35f) * 0.85f);
            c *= Mathf.Lerp(0.72f, 1.18f, fine * 0.5f + blades * 0.5f);
            c.a = 1f;
            return (c, fine * 0.4f + blades * 0.6f);
        }

        static (Color, float) AsphaltPixel(float u, float v)
        {
            float grain = Value(u * 256f, v * 256f, 256, 256, 21);
            float speck = Hash(Mathf.FloorToInt(u * 512f), Mathf.FloorToInt(v * 512f), 22);
            float stain = Fbm(u, v, 4, 4, 23);
            float crackN = Fbm(u, v, 5, 4, 24);
            float crack = Smooth(0.965f, 0.995f, 1f - Mathf.Abs(crackN * 2f - 1f));
            float g = 0.1f + grain * 0.045f + (speck > 0.93f ? 0.07f : 0f);
            g *= Mathf.Lerp(1.12f, 0.62f, Smooth(0.5f, 0.8f, stain));
            g *= 1f - crack * 0.65f;
            var c = new Color(g, g, g * 1.04f, 1f);
            return (c, grain * 0.5f + (speck > 0.93f ? 0.25f : 0f) - crack * 1.2f);
        }

        static (Color, float) PavingPixel(float u, float v)
        {
            const int tiles = 4;
            float tu = u * tiles, tv = v * tiles;
            int cx = Mathf.FloorToInt(tu), cy = Mathf.FloorToInt(tv);
            float lx = tu - cx, ly = tv - cy;
            float edge = Mathf.Min(Mathf.Min(lx, 1f - lx), Mathf.Min(ly, 1f - ly));
            float grout = 1f - Smooth(0.012f, 0.035f, edge);
            float tint = Hash(Mod(cx, tiles), Mod(cy, tiles), 31);
            float dirt = Fbm(u, v, 6, 4, 32);
            float fine = Fbm(u, v, 64, 2, 33);
            var stone = new Color(0.47f, 0.45f, 0.42f) * Mathf.Lerp(0.82f, 1.08f, tint);
            stone *= Mathf.Lerp(1.08f, 0.62f, Smooth(0.45f, 0.85f, dirt));
            stone *= Mathf.Lerp(0.9f, 1.06f, fine);
            var c = Color.Lerp(stone, new Color(0.16f, 0.15f, 0.14f), grout);
            c.a = 1f;
            return (c, (1f - grout) * 0.8f + fine * 0.2f);
        }

        static (Color, float) PlasterPixel(float u, float v)
        {
            float blot = Fbm(u, v, 4, 4, 41);
            float streak = Fbm(u, v, 48, 3, 3, 42);
            float fine = Fbm(u, v, 96, 2, 43);
            var c = new Color(0.74f, 0.7f, 0.62f);
            c *= Mathf.Lerp(1.06f, 0.86f, Smooth(0.4f, 0.8f, blot));
            c *= Mathf.Lerp(1f, 0.9f, Smooth(0.62f, 0.88f, streak));
            c *= Mathf.Lerp(0.94f, 1.04f, fine);
            c.a = 1f;
            return (c, fine * 0.6f + blot * 0.2f);
        }

        static (Color, float) ConcretePixel(float u, float v)
        {
            float blot = Fbm(u, v, 5, 5, 51);
            float fine = Fbm(u, v, 80, 2, 52);
            float pits = Hash(Mathf.FloorToInt(u * 384f), Mathf.FloorToInt(v * 384f), 53) > 0.97f ? 1f : 0f;
            float g = Mathf.Lerp(0.44f, 0.3f, Smooth(0.35f, 0.8f, blot)) * Mathf.Lerp(0.9f, 1.06f, fine) * (1f - pits * 0.35f);
            return (new Color(g, g * 0.98f, g * 0.95f, 1f), fine * 0.5f - pits * 0.6f);
        }

        static (Color, float) BrickPixel(float u, float v)
        {
            const int rows = 16, cols = 5;
            float rv = v * rows;
            int row = Mathf.FloorToInt(rv);
            float ly = rv - row;
            float cu = u * cols + (row % 2 == 0 ? 0f : 0.5f);
            int col = Mathf.FloorToInt(cu);
            float lx = cu - col;
            float edge = Mathf.Min(Mathf.Min(lx * 3.2f, (1f - lx) * 3.2f), Mathf.Min(ly, 1f - ly));
            float mortar = 1f - Smooth(0.07f, 0.13f, edge);
            float tint = Hash(Mod(col, cols), Mod(row, rows), 61);
            float burnt = Hash(Mod(col, cols), Mod(row, rows), 62) > 0.85f ? 1f : 0f;
            float fine = Fbm(u, v, 64, 2, 63);
            var b = new Color(0.4f, 0.16f, 0.1f) * Mathf.Lerp(0.78f, 1.12f, tint) * Mathf.Lerp(0.9f, 1.05f, fine);
            b = Color.Lerp(b, new Color(0.17f, 0.09f, 0.07f), burnt * 0.7f);
            var c = Color.Lerp(b, new Color(0.36f, 0.34f, 0.3f), mortar);
            c.a = 1f;
            return (c, (1f - mortar) + fine * 0.15f);
        }

        /// <summary>Vertical ribbed metal facade panels (white / light grey, one tone per rib, soft streaks)
        /// like the reference building.</summary>
        static (Color, float) CladdingPixel(float u, float v)
        {
            const int ribs = 12;
            float ru = u * ribs;
            int rib = Mathf.FloorToInt(ru);
            float lx = ru - rib;
            float profile = Mathf.Sin(lx * Mathf.PI);
            float groove = 1f - Smooth(0f, 0.09f, Mathf.Min(lx, 1f - lx));
            float tone = Hash(Mod(rib, ribs), 0, 81);
            float streak = Fbm(u, v, 24, 2, 3, 82);
            float fine = Fbm(u, v, 96, 2, 83);
            float g = Mathf.Lerp(0.58f, 0.84f, tone) * Mathf.Lerp(0.93f, 1.03f, fine) * Mathf.Lerp(1f, 0.86f, Smooth(0.6f, 0.9f, streak));
            g *= Mathf.Lerp(1f, 0.5f, groove);
            return (new Color(g, g, g * 1.02f, 1f), profile * 0.8f - groove * 0.5f);
        }

        static (Color, float) MetalPixel(float u, float v)
        {
            float scratch = Fbm(u, v, 64, 4, 3, 71);
            float rust = Fbm(u, v, 6, 4, 72);
            float fine = Fbm(u, v, 64, 2, 73);
            var c = new Color(0.1f, 0.105f, 0.11f) * Mathf.Lerp(0.9f, 1.15f, fine);
            c = Color.Lerp(c, new Color(0.17f, 0.17f, 0.17f), Smooth(0.68f, 0.8f, scratch) * 0.6f);
            c = Color.Lerp(c, new Color(0.28f, 0.13f, 0.06f), Smooth(0.58f, 0.78f, rust));
            c.a = 1f;
            return (c, fine * 0.3f + Smooth(0.58f, 0.78f, rust) * 0.4f);
        }

        static (Color, float) BarkPixel(float u, float v)
        {
            float ridges = Fbm(u, v, 12, 2, 4, 81);
            float fine = Fbm(u, v, 48, 2, 82);
            var c = new Color(0.17f, 0.12f, 0.09f) * Mathf.Lerp(0.55f, 1.2f, ridges) * Mathf.Lerp(0.9f, 1.05f, fine);
            c.a = 1f;
            return (c, ridges);
        }

        static (Color, float) LeavesPixel(float u, float v)
        {
            float clumps = Fbm(u, v, 12, 3, 91);
            float fine = Fbm(u, v, 48, 2, 92);
            var c = Color.Lerp(new Color(0.05f, 0.09f, 0.04f), new Color(0.17f, 0.22f, 0.08f), Smooth(0.35f, 0.75f, clumps));
            c *= Mathf.Lerp(0.8f, 1.15f, fine);
            c.a = 1f;
            return (c, clumps * 0.7f + fine * 0.3f);
        }

        // ------------------------------------------------------------------ singles

        static Color SoftPixel(float u, float v)
        {
            float r = new Vector2(u - 0.5f, v - 0.5f).magnitude * 2f;
            float n = Fbm(u, v, 4, 3, 101);
            float a = Mathf.Pow(Mathf.Clamp01(1f - r), 1.6f) * Mathf.Lerp(0.6f, 1f, n);
            return new Color(1f, 1f, 1f, a);
        }

        static Color BloodPixel(float u, float v)
        {
            var p = new Vector2(u - 0.5f, v - 0.5f);
            float ang = Mathf.Atan2(p.y, p.x);
            float edge = 0.27f + 0.09f * Mathf.Sin(ang * 5f + 1.3f) + 0.05f * Mathf.Sin(ang * 11f) +
                         0.06f * (Fbm(u, v, 8, 3, 111) - 0.5f) * 2f;
            float a = 1f - Smooth(edge - 0.02f, edge + 0.01f, p.magnitude);
            // droplets around the main splat
            for (int i = 0; i < 14; i++)
            {
                float da = Hash(i, 0, 112) * Mathf.PI * 2f;
                float dd = Mathf.Lerp(0.3f, 0.47f, Hash(i, 1, 112));
                float dr = Mathf.Lerp(0.008f, 0.03f, Hash(i, 2, 112));
                var c = new Vector2(Mathf.Cos(da), Mathf.Sin(da)) * dd;
                a = Mathf.Max(a, 1f - Smooth(dr * 0.7f, dr, (p - c).magnitude));
            }
            float shade = Mathf.Lerp(0.55f, 1f, Fbm(u, v, 16, 3, 113));
            return new Color(0.32f * shade, 0.015f, 0.012f, a * 0.92f);
        }

        /// <summary>Alpha-tested grass tuft: tapered blades bending to the sides.</summary>
        static void TuftTexture()
        {
            const int W = 256, H = 256;
            var col = new Color[W * H];
            for (int i = 0; i < col.Length; i++) col[i] = new Color(0.2f, 0.24f, 0.1f, 0f);
            var rng = new System.Random(5);
            for (int b = 0; b < 26; b++)
            {
                float x0 = 40f + (float)rng.NextDouble() * (W - 80f);
                float height = H * (0.45f + (float)rng.NextDouble() * 0.5f);
                float bend = ((float)rng.NextDouble() - 0.5f) * 90f;
                float width = 5f + (float)rng.NextDouble() * 4f;
                float tint = (float)rng.NextDouble();
                for (int y = 0; y < height; y++)
                {
                    float t = y / height;
                    float cx = x0 + bend * t * t;
                    float half = width * (1f - t) * 0.5f + 0.4f;
                    var shade = Color.Lerp(new Color(0.07f, 0.1f, 0.04f), Color.Lerp(new Color(0.3f, 0.33f, 0.13f),
                        new Color(0.38f, 0.33f, 0.16f), tint), t);
                    for (int x = Mathf.FloorToInt(cx - half - 1); x <= Mathf.CeilToInt(cx + half + 1); x++)
                    {
                        if (x < 0 || x >= W) continue;
                        float cover = Mathf.Clamp01(half + 0.5f - Mathf.Abs(x + 0.5f - cx));
                        if (cover <= 0f) continue;
                        int idx = y * W + x;
                        var c = shade;
                        c.a = Mathf.Max(col[idx].a, cover);
                        col[idx] = Color.Lerp(col[idx], c, cover);
                        col[idx].a = c.a;
                    }
                }
            }
            Write("Tuft", W, H, col);
        }
    }
}
