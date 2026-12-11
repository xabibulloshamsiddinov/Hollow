using System.Collections.Generic;
using UnityEngine;

namespace Hallow.Combat
{
    public enum TargetType : byte { None, Player, Structure, Building, Breach }

    /// <summary>Zombie target priority (pure logic, unit tested):
    /// a living player inside the aggro radius, else a turret/barricade inside the
    /// structure radius, else the university building.</summary>
    public static class TargetSelector
    {
        public struct Candidate
        {
            public Vector3 position;
            public bool alive;

            public Candidate(Vector3 p, bool a)
            {
                position = p;
                alive = a;
            }
        }

        public static TargetType Choose(Vector3 from, IReadOnlyList<Candidate> players, IReadOnlyList<Candidate> structures,
            float aggroRadius, float structureRadius, bool buildingStanding, out int index)
        {
            index = Nearest(from, players, aggroRadius);
            if (index >= 0) return TargetType.Player;
            index = Nearest(from, structures, structureRadius);
            if (index >= 0) return TargetType.Structure;
            index = -1;
            return buildingStanding ? TargetType.Building : TargetType.None;
        }

        public static int Nearest(Vector3 from, IReadOnlyList<Candidate> list, float radius)
        {
            int best = -1;
            float bestD = radius * radius;
            if (list == null) return -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (!list[i].alive) continue;
                Vector3 d = list[i].position - from;
                d.y = 0f;
                float sq = d.sqrMagnitude;
                if (sq <= bestD)
                {
                    bestD = sq;
                    best = i;
                }
            }
            return best;
        }
    }

    /// <summary>Building placement helpers (pure logic, unit tested).</summary>
    public static class PlacementRules
    {
        public static Vector3 Snap(Vector3 p, float grid)
        {
            if (grid <= 0f) return p;
            return new Vector3(Mathf.Round(p.x / grid) * grid, p.y, Mathf.Round(p.z / grid) * grid);
        }

        public static float SnapYaw(float yaw, float step = 45f)
        {
            float y = Mathf.Round(yaw / step) * step;
            return Mathf.Repeat(y, 360f);
        }

        public static bool WithinReach(Vector3 player, Vector3 point, float reach)
        {
            Vector3 d = point - player;
            d.y = 0f;
            return d.sqrMagnitude <= reach * reach;
        }

        /// <summary>Inside the campus play area (axis-aligned square around the centre).</summary>
        public static bool InsideArea(Vector3 p, Vector3 centre, float halfSize)
        {
            return Mathf.Abs(p.x - centre.x) <= halfSize && Mathf.Abs(p.z - centre.z) <= halfSize;
        }
    }
}
