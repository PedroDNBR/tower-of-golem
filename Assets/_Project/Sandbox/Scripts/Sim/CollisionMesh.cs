using System;
using System.Collections.Generic;

namespace TW.Sandbox.Sim
{
    /// <summary>
    /// The level's collision geometry as a fixed-point triangle soup, so a body can roll on real terrain
    /// instead of one flat plane. Everything here is deterministic: the vertices are Fix64 (baked from the
    /// mesh once, stored as raw longs), and every query is +, -, *, /, dot and one sqrt. Two peers holding
    /// the same asset build the same mesh and get bit-identical contacts.
    ///
    /// Two problems, two structures:
    ///   * BROAD PHASE - a uniform grid over the XZ plane. A boss arena can be thousands of triangles; a
    ///     body only ever touches a handful. Each triangle is bucketed into the grid cells its footprint
    ///     covers, and a query gathers only the triangles under the body's little XZ box. The grid ignores
    ///     Y on purpose: a wall is tall but thin in XZ, so it lands in one column of cells and the cheap
    ///     narrow-phase rejects it by height.
    ///   * NARROW PHASE - closest point on a triangle to the sphere centre (Ericson's routine). If that
    ///     point is within the radius, it's a contact; the normal and penetration go straight into the
    ///     same impulse solver the flat ground already used.
    /// </summary>
    public sealed class CollisionMesh
    {
        private readonly FixVector3[] vertices;
        private readonly int[] indices;      // 3 per triangle
        private readonly FixVector3[] normals; // unit face normal per triangle, from the winding

        public int TriangleCount => indices.Length / 3;

        // --- XZ broad-phase grid ---
        private readonly Fix64 minX, minZ;
        private readonly Fix64 cellSize;
        private readonly int cols, rows;
        private readonly int[][] cells;      // triangle indices per cell, row-major [row * cols + col]

        // Stamp-based dedup so a triangle bucketed into several cells is still returned once per query,
        // without allocating a HashSet every tick. queryStamp increments per gather; a triangle whose
        // stamp already equals it this query is skipped.
        private readonly int[] triStamp;
        private int queryStamp;

        public CollisionMesh(FixVector3[] vertices, int[] indices, Fix64 cellSize = default)
        {
            this.vertices = vertices ?? Array.Empty<FixVector3>();
            this.indices = indices ?? Array.Empty<int>();
            this.cellSize = cellSize > Fix64.Zero ? cellSize : SimConfig.MeshCellSize;

            int triCount = TriangleCount;
            normals = new FixVector3[triCount];
            triStamp = new int[triCount];

            for (int t = 0; t < triCount; t++)
            {
                FixVector3 a = Vertex(t, 0), b = Vertex(t, 1), c = Vertex(t, 2);
                normals[t] = FixVector3.Cross(b - a, c - a).Normalized;
            }

            if (this.vertices.Length == 0 || triCount == 0)
            {
                minX = minZ = Fix64.Zero;
                cols = rows = 1;
                cells = new int[1][] { Array.Empty<int>() };
                return;
            }

            // Bounds over XZ.
            Fix64 maxX = Fix64.MinValue, maxZ = Fix64.MinValue;
            minX = Fix64.MaxValue; minZ = Fix64.MaxValue;
            foreach (FixVector3 v in this.vertices)
            {
                minX = Fix64.Min(minX, v.X); maxX = Fix64.Max(maxX, v.X);
                minZ = Fix64.Min(minZ, v.Z); maxZ = Fix64.Max(maxZ, v.Z);
            }

            cols = ((maxX - minX) / this.cellSize).ToInt() + 1;
            rows = ((maxZ - minZ) / this.cellSize).ToInt() + 1;
            if (cols < 1) cols = 1;
            if (rows < 1) rows = 1;

            var buckets = new List<int>[cols * rows];
            for (int i = 0; i < buckets.Length; i++) buckets[i] = new List<int>();

            for (int t = 0; t < triCount; t++)
            {
                FixVector3 a = Vertex(t, 0), b = Vertex(t, 1), c = Vertex(t, 2);
                Fix64 tMinX = Fix64.Min(a.X, Fix64.Min(b.X, c.X));
                Fix64 tMaxX = Fix64.Max(a.X, Fix64.Max(b.X, c.X));
                Fix64 tMinZ = Fix64.Min(a.Z, Fix64.Min(b.Z, c.Z));
                Fix64 tMaxZ = Fix64.Max(a.Z, Fix64.Max(b.Z, c.Z));

                int c0 = Col(tMinX), c1 = Col(tMaxX);
                int r0 = Row(tMinZ), r1 = Row(tMaxZ);
                for (int r = r0; r <= r1; r++)
                    for (int col = c0; col <= c1; col++)
                        buckets[r * cols + col].Add(t);
            }

            cells = new int[cols * rows][];
            for (int i = 0; i < buckets.Length; i++) cells[i] = buckets[i].ToArray();
        }

        private FixVector3 Vertex(int tri, int corner) => vertices[indices[tri * 3 + corner]];

        public FixVector3 FaceNormal(int tri) => normals[tri];

        private int Col(Fix64 x)
        {
            int c = ((x - minX) / cellSize).ToInt();
            return c < 0 ? 0 : (c >= cols ? cols - 1 : c);
        }

        private int Row(Fix64 z)
        {
            int r = ((z - minZ) / cellSize).ToInt();
            return r < 0 ? 0 : (r >= rows ? rows - 1 : r);
        }

        /// <summary>
        /// Triangle indices whose cells overlap the XZ box of a sphere at <paramref name="center"/> with
        /// <paramref name="radius"/>, written into <paramref name="outBuffer"/>; returns the count. Each
        /// triangle appears once. Deterministic: cells are visited in row-major order.
        /// </summary>
        public int GatherCandidates(FixVector3 center, Fix64 radius, int[] outBuffer)
        {
            if (TriangleCount == 0) return 0;

            int c0 = Col(center.X - radius), c1 = Col(center.X + radius);
            int r0 = Row(center.Z - radius), r1 = Row(center.Z + radius);

            queryStamp++;
            int count = 0;

            for (int r = r0; r <= r1; r++)
            {
                for (int col = c0; col <= c1; col++)
                {
                    int[] bucket = cells[r * cols + col];
                    for (int k = 0; k < bucket.Length; k++)
                    {
                        int tri = bucket[k];
                        if (triStamp[tri] == queryStamp) continue;
                        triStamp[tri] = queryStamp;

                        if (count < outBuffer.Length) outBuffer[count++] = tri;
                    }
                }
            }

            return count;
        }

        /// <summary>
        /// Does the sphere touch triangle <paramref name="tri"/>? On a hit, <paramref name="normal"/> points
        /// from the surface toward the sphere centre (unit) and <paramref name="penetration"/> is how deep.
        ///
        /// The normal choice is where the "internal edge" problem lives. A floor built from many triangles
        /// shares edges between neighbours; a ball rolling across a seam finds its closest point ON that
        /// edge, and the raw edge-to-centre direction points sideways - a spurious kick that snags the ball.
        /// The fix without storing adjacency: when the closest point is on an edge or vertex, only trust
        /// that sideways direction if the centre is roughly IN the triangle's plane (a real convex lip to
        /// roll over). If the centre is clearly in FRONT of the face - which is exactly the case for a ball
        /// sitting on top of a shared floor seam - use the face normal instead, so the seam pushes straight
        /// up like the flat parts around it.
        /// </summary>
        public bool SphereContact(int tri, FixVector3 center, Fix64 radius, out FixVector3 normal, out Fix64 penetration)
        {
            FixVector3 closest = ClosestPointOnTriangle(tri, center, out bool onFace);

            FixVector3 delta = center - closest;

            normal = FixVector3.Zero;
            penetration = Fix64.Zero;

            // The sphere cannot reach a point whose gap already exceeds the radius on ANY one axis. Bailing
            // here is not just an optimisation: it stops an absurd delta - a body flung to a runaway
            // coordinate, or a stray far vertex in a bad bake - from overflowing the squared magnitude into
            // a negative value, which then slips past the distance test and throws in Sqrt.
            if (Fix64.Abs(delta.X) >= radius || Fix64.Abs(delta.Y) >= radius || Fix64.Abs(delta.Z) >= radius)
                return false;

            Fix64 distSq = delta.SqrMagnitude;
            if (distSq >= radius * radius) return false;

            // Face normal oriented to the side the centre is on, so the mesh blocks from both faces (a
            // rolling ball must never fall through, whichever way a triangle happens to be wound).
            FixVector3 faceN = normals[tri];
            if (FixVector3.Dot(faceN, center - Vertex(tri, 0)) < Fix64.Zero) faceN = -faceN;

            Fix64 dist = Fix64.Sqrt(distSq);

            if (onFace || dist == Fix64.Zero)
            {
                normal = faceN;
            }
            else
            {
                FixVector3 fromEdge = delta / dist;
                // In front of the face -> smooth seam, push along the face normal. Otherwise a genuine
                // edge/corner -> push off it along the geometric direction.
                normal = FixVector3.Dot(faceN, delta) > Fix64.Zero ? faceN : fromEdge;
            }

            penetration = radius - dist;
            return true;
        }

        /// <summary>
        /// Height of the ground directly under (<paramref name="x"/>, <paramref name="z"/>), used to sit
        /// kinematic enemies on the terrain. Returns the highest triangle covering that column; falls back
        /// to <paramref name="fallback"/> when nothing is underneath (off the mesh). Ignores vertical
        /// triangles, which have no meaningful "height".
        /// </summary>
        public Fix64 GroundHeightAt(Fix64 x, Fix64 z, Fix64 fallback)
        {
            if (TriangleCount == 0) return fallback;

            int[] bucket = cells[Row(z) * cols + Col(x)];
            bool found = false;
            Fix64 best = Fix64.MinValue;

            for (int k = 0; k < bucket.Length; k++)
            {
                int tri = bucket[k];
                if (normals[tri].Y == Fix64.Zero) continue; // vertical face: no ground height
                if (!PointInTriangleXZ(tri, x, z)) continue;

                Fix64 y = PlaneHeightAt(tri, x, z);
                if (!found || y > best) { best = y; found = true; }
            }

            return found ? best : fallback;
        }

        /// <summary>Solves the triangle's plane for Y at (x, z). Caller guarantees a non-vertical face.</summary>
        private Fix64 PlaneHeightAt(int tri, Fix64 x, Fix64 z)
        {
            FixVector3 a = Vertex(tri, 0);
            FixVector3 n = normals[tri];
            // n . (P - a) = 0  ->  Y = a.Y - (n.X*(x-a.X) + n.Z*(z-a.Z)) / n.Y
            Fix64 num = n.X * (x - a.X) + n.Z * (z - a.Z);
            return a.Y - num / n.Y;
        }

        private bool PointInTriangleXZ(int tri, Fix64 x, Fix64 z)
        {
            FixVector3 a = Vertex(tri, 0), b = Vertex(tri, 1), c = Vertex(tri, 2);

            // Signed areas (2D cross products) in XZ; consistent sign on all three edges = inside.
            Fix64 d1 = EdgeSignXZ(x, z, a, b);
            Fix64 d2 = EdgeSignXZ(x, z, b, c);
            Fix64 d3 = EdgeSignXZ(x, z, c, a);

            bool anyNeg = d1 < Fix64.Zero || d2 < Fix64.Zero || d3 < Fix64.Zero;
            bool anyPos = d1 > Fix64.Zero || d2 > Fix64.Zero || d3 > Fix64.Zero;
            return !(anyNeg && anyPos);
        }

        private static Fix64 EdgeSignXZ(Fix64 px, Fix64 pz, FixVector3 a, FixVector3 b) =>
            (px - b.X) * (a.Z - b.Z) - (a.X - b.X) * (pz - b.Z);

        /// <summary>
        /// Closest point on the triangle to <paramref name="p"/> (Ericson, Real-Time Collision Detection).
        /// Only dot products and clamps, no sqrt. <paramref name="onFace"/> is true only when the nearest
        /// point is strictly the triangle interior; an edge or vertex sets it false, which the caller uses
        /// to pick the contact normal.
        /// </summary>
        private FixVector3 ClosestPointOnTriangle(int tri, FixVector3 p, out bool onFace)
        {
            onFace = false;
            FixVector3 a = Vertex(tri, 0), b = Vertex(tri, 1), c = Vertex(tri, 2);

            FixVector3 ab = b - a;
            FixVector3 ac = c - a;
            FixVector3 ap = p - a;

            Fix64 d1 = FixVector3.Dot(ab, ap);
            Fix64 d2 = FixVector3.Dot(ac, ap);
            if (d1 <= Fix64.Zero && d2 <= Fix64.Zero) return a; // vertex region A

            FixVector3 bp = p - b;
            Fix64 d3 = FixVector3.Dot(ab, bp);
            Fix64 d4 = FixVector3.Dot(ac, bp);
            if (d3 >= Fix64.Zero && d4 <= d3) return b; // vertex region B

            Fix64 vc = d1 * d4 - d3 * d2;
            if (vc <= Fix64.Zero && d1 >= Fix64.Zero && d3 <= Fix64.Zero)
            {
                Fix64 v = d1 / (d1 - d3);
                return a + ab * v; // edge AB
            }

            FixVector3 cp = p - c;
            Fix64 d5 = FixVector3.Dot(ab, cp);
            Fix64 d6 = FixVector3.Dot(ac, cp);
            if (d6 >= Fix64.Zero && d5 <= d6) return c; // vertex region C

            Fix64 vb = d5 * d2 - d1 * d6;
            if (vb <= Fix64.Zero && d2 >= Fix64.Zero && d6 <= Fix64.Zero)
            {
                Fix64 w = d2 / (d2 - d6);
                return a + ac * w; // edge AC
            }

            Fix64 va = d3 * d6 - d5 * d4;
            if (va <= Fix64.Zero && (d4 - d3) >= Fix64.Zero && (d5 - d6) >= Fix64.Zero)
            {
                Fix64 w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                return b + (c - b) * w; // edge BC
            }

            // Interior: barycentric combination.
            onFace = true;
            Fix64 denom = Fix64.One / (va + vb + vc);
            Fix64 vv = vb * denom;
            Fix64 ww = vc * denom;
            return a + ab * vv + ac * ww;
        }
    }
}
