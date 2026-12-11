using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Hallow.EditorTools
{
    /// <summary>Meshes for the blockout campus, stored as sub-assets of one file. Boxes carry UVs in
    /// metres (one unit = one metre on every face), so tiling textures keep the same size on a
    /// 200 m ground slab and on a 2 m wall piece instead of stretching like the built-in cube.</summary>
    public static class BlockoutMeshes
    {
        public const string AssetPath = "Assets/Hallow/Art/Blockout/BlockoutMeshes.asset";
        static readonly Dictionary<Vector3Int, Mesh> Boxes = new();
        static readonly Dictionary<Vector3Int, Mesh> Cones = new();
        static Mesh container;

        /// <summary>Start a fresh mesh file (call after the scene is created).</summary>
        public static void Begin()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AssetPath)!);
            AssetDatabase.DeleteAsset(AssetPath);
            Boxes.Clear();
            Cones.Clear();
            container = new Mesh { name = "BlockoutMeshes" };
            AssetDatabase.CreateAsset(container, AssetPath);
        }

        public static void End() => AssetDatabase.SaveAssets();

        public static Mesh Add(Mesh m)
        {
            if (container == null) Begin();
            AssetDatabase.AddObjectToAsset(m, container);
            return m;
        }

        static Vector3Int Key(Vector3 v) => Vector3Int.RoundToInt(v * 1000f);

        public static Mesh Box(Vector3 size)
        {
            var key = Key(size);
            if (Boxes.TryGetValue(key, out var cached) && cached != null) return cached;

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            Vector3 h = size * 0.5f;
            void Face(Vector3 n, Vector3 u, Vector3 v, float hn, float hu, float hv)
            {
                int i0 = verts.Count;
                Vector3 c = n * hn;
                Vector3[] corners =
                {
                    c - u * hu - v * hv, c - u * hu + v * hv, c + u * hu + v * hv, c + u * hu - v * hv,
                };
                foreach (var p in corners)
                {
                    verts.Add(p);
                    norms.Add(n);
                    uvs.Add(new Vector2(Vector3.Dot(p, u), Vector3.Dot(p, v)));
                }
                // keep the winding facing outwards
                bool flip = Vector3.Dot(Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0]), n) < 0f;
                if (!flip) tris.AddRange(new[] { i0, i0 + 1, i0 + 2, i0, i0 + 2, i0 + 3 });
                else tris.AddRange(new[] { i0, i0 + 2, i0 + 1, i0, i0 + 3, i0 + 2 });
            }
            Face(Vector3.right, Vector3.back, Vector3.up, h.x, h.z, h.y);
            Face(Vector3.left, Vector3.forward, Vector3.up, h.x, h.z, h.y);
            Face(Vector3.up, Vector3.right, Vector3.forward, h.y, h.x, h.z);
            Face(Vector3.down, Vector3.right, Vector3.back, h.y, h.x, h.z);
            Face(Vector3.forward, Vector3.right, Vector3.up, h.z, h.x, h.y);
            Face(Vector3.back, Vector3.left, Vector3.up, h.z, h.x, h.y);

            var m = new Mesh { name = $"Box_{size.x:0.##}x{size.y:0.##}x{size.z:0.##}" };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateTangents();
            m.RecalculateBounds();
            Boxes[key] = Add(m);
            return m;
        }

        /// <summary>Cone with its base centred on the origin (for pine trees).</summary>
        public static Mesh Cone(float radius, float height, int sides = 9)
        {
            var key = Key(new Vector3(radius, height, sides));
            if (Cones.TryGetValue(key, out var cached) && cached != null) return cached;
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            float slant = Mathf.Sqrt(radius * radius + height * height);
            float circ = 2f * Mathf.PI * radius;
            for (int i = 0; i <= sides; i++)
            {
                float a = i / (float)sides * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                var n = (dir * height + Vector3.up * radius).normalized;
                verts.Add(dir * radius);
                norms.Add(n);
                uvs.Add(new Vector2(i / (float)sides * circ, 0f));
                verts.Add(Vector3.up * height);
                norms.Add(n);
                uvs.Add(new Vector2(i / (float)sides * circ, slant));
            }
            for (int i = 0; i < sides; i++)
            {
                int b = i * 2;
                tris.AddRange(new[] { b, b + 1, b + 2 });
            }
            // fix winding so the sides face outwards
            var test = Vector3.Cross(verts[1] - verts[0], verts[2] - verts[0]);
            if (Vector3.Dot(test, norms[0]) < 0f)
                for (int i = 0; i < tris.Count; i += 3) (tris[i + 1], tris[i + 2]) = (tris[i + 2], tris[i + 1]);
            // bottom cap
            int center = verts.Count;
            verts.Add(Vector3.zero);
            norms.Add(Vector3.down);
            uvs.Add(Vector2.zero);
            for (int i = 0; i < sides; i++)
            {
                int a = i * 2, b = (i + 1) * 2;
                var nrm = Vector3.Cross(verts[a] - verts[center], verts[b] - verts[center]);
                if (Vector3.Dot(nrm, Vector3.down) > 0f) tris.AddRange(new[] { center, a, b });
                else tris.AddRange(new[] { center, b, a });
            }
            var m = new Mesh { name = $"Cone_{radius:0.##}x{height:0.##}" };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateTangents();
            m.RecalculateBounds();
            Cones[key] = Add(m);
            return m;
        }
    }
}
