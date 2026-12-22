using Unity.Burst;
using Unity.Mathematics;
using UnityEngine;

namespace OurTaiko.Chara
{
    /// <summary>
    /// The Don's per-vertex loops, run over a few thousand vertices each time its pose changes.
    /// Burst direct calls over the arrays' own memory; without Burst (or in the Editor until it has
    /// compiled) the same code runs as managed code.
    /// </summary>
    [BurstCompile]
    static unsafe class DonSkinning
    {
        /// <summary>
        /// Poses a primitive: each vertex by its up to four weighted joints; one without weights stays
        /// where its bind pose has it.
        /// </summary>
        /// <param name="joints">4 per vertex, into `skin`; one outside it is left out.</param>
        /// <param name="weights">4 per vertex.</param>
        public static void Skin(Vector3[] bind, Vector3[] normals, int[] joints, float[] weights, Matrix4x4[] skin,
            Vector3[] posed, Vector3[] posedNormals)
        {
            if (posed.Length == 0) return;
            fixed (Vector3* b = bind, n = normals, p = posed, pn = posedNormals)
            fixed (int* j = joints)
            fixed (float* w = weights)
            fixed (Matrix4x4* s = skin)
                Skin((float3*)b, (float3*)n, j, w, (float4x4*)s, skin.Length, posed.Length, (float3*)p, (float3*)pn);
        }

        /// <summary>Widens `bounds` (min x, min y, max x, max y) by where `model` puts the positions.</summary>
        public static void Bounds(Vector3[] positions, in Matrix4x4 model, ref Vector4 bounds)
        {
            if (positions.Length == 0) return;
            fixed (Vector3* p = positions)
            fixed (Matrix4x4* m = &model)
            fixed (Vector4* b = &bounds)
                Bounds((float3*)p, positions.Length, (float4x4*)m, (float4*)b);
        }

        [BurstCompile]
        static void Skin([NoAlias] float3* bind, [NoAlias] float3* normals, [NoAlias] int* joints, [NoAlias] float* weights,
            [NoAlias] float4x4* skin, int skinCount, int count, [NoAlias] float3* posed, [NoAlias] float3* posedNormals)
        {
            for (int v = 0; v < count; v++)
            {
                float4 x = 0, y = 0, z = 0, at = 0;
                float total = 0;
                for (int k = v * 4; k < v * 4 + 4; k++)
                {
                    float weight = weights[k];
                    int joint = joints[k];
                    if (weight <= 0 || joint < 0 || joint >= skinCount) continue;
                    x += skin[joint].c0 * weight;
                    y += skin[joint].c1 * weight;
                    z += skin[joint].c2 * weight;
                    at += skin[joint].c3 * weight;
                    total += weight;
                }
                var position = bind[v];
                var normal = normals[v];
                posed[v] = total <= 0 ? position : (x * position.x + y * position.y + z * position.z + at).xyz;
                posedNormals[v] = total <= 0 ? normal : (x * normal.x + y * normal.y + z * normal.z).xyz;
            }
        }

        [BurstCompile]
        static void Bounds([NoAlias] float3* positions, int count, [NoAlias] float4x4* model, [NoAlias] float4* bounds)
        {
            float2 x = model->c0.xy, y = model->c1.xy, z = model->c2.xy, at = model->c3.xy;
            float2 min = bounds->xy, max = bounds->zw;
            for (int v = 0; v < count; v++)
            {
                var placed = x * positions[v].x + y * positions[v].y + z * positions[v].z + at;
                min = math.min(min, placed);
                max = math.max(max, placed);
            }
            *bounds = new float4(min, max);
        }
    }
}
