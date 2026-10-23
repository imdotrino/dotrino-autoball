using System.Collections.Generic;
using UnityEngine;

namespace Autoball.Client
{
    // Arma una malla de cubos de colores. Solo dibuja las caras que no tocan otro cubo.
    public sealed class VoxelMesh
    {
        readonly Dictionary<Vector3Int, Color32> _voxels = new Dictionary<Vector3Int, Color32>();

        public void Set(int x, int y, int z, Color32 c) => _voxels[new Vector3Int(x, y, z)] = c;

        public void Box(Vector3Int min, Vector3Int max, Color32 c)
        {
            for (int x = min.x; x <= max.x; x++)
                for (int y = min.y; y <= max.y; y++)
                    for (int z = min.z; z <= max.z; z++)
                        Set(x, y, z, c);
        }

        static readonly Vector3Int[] Dirs =
        {
            Vector3Int.right, Vector3Int.left, Vector3Int.up, Vector3Int.down, new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1),
        };

        // size = lado del cubo en metros; origin = qué punto de la rejilla queda en (0,0,0).
        public Mesh Build(float size, Vector3 origin)
        {
            var verts = new List<Vector3>();
            var colors = new List<Color32>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            foreach (var kv in _voxels)
            {
                for (int d = 0; d < 6; d++)
                {
                    if (_voxels.ContainsKey(kv.Key + Dirs[d])) continue;
                    Vector3 n = Dirs[d];
                    Vector3 center = ((Vector3)kv.Key + Vector3.one * 0.5f - origin + n * 0.5f) * size;
                    Vector3 u = d < 2 ? Vector3.forward : Vector3.right;
                    Vector3 v = Vector3.Cross(n, u);
                    int b = verts.Count;
                    verts.Add(center + (-u - v) * 0.5f * size);
                    verts.Add(center + (u - v) * 0.5f * size);
                    verts.Add(center + (u + v) * 0.5f * size);
                    verts.Add(center + (-u + v) * 0.5f * size);
                    // Una pizca de sombreado por cara para que se lean los volúmenes.
                    float shade = d == 2 ? 1f : d == 3 ? 0.6f : d < 2 ? 0.85f : 0.75f;
                    Color32 c = kv.Value;
                    var sc = new Color32((byte)(c.r * shade), (byte)(c.g * shade), (byte)(c.b * shade), 255);
                    for (int i = 0; i < 4; i++) { colors.Add(sc); normals.Add(n); }
                    // Unity: cara frontal = horario visto desde fuera.
                    tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
                    tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
                }
            }
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetColors(colors);
            mesh.SetNormals(normals);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
