// StonePointExtractor.cs
// 用途：为“石构件”提取一批代表性点（本地坐标），用于重叠检测（采样点 + 小范围探测）。
//
// 重要：很多导入模型默认关闭 Read/Write，直接访问 mesh.vertices / mesh.triangles 会报错。
// 本脚本做了兼容：
// 1) mesh 可读：按三角面面积在表面随机取点（分布更均匀）
// 2) mesh 不可读：改用 Collider.Raycast 从外向内射线“摸到表面”取点（不依赖 Read/Write）
//
// 说明：不要求网格封闭；分块/多 MeshFilter 结构也支持。

using System.Collections.Generic;
using UnityEngine;

public static class StonePointExtractor
{
    /// <summary>
    /// 提取石构件表面采样点（stoneRoot 本地坐标）。
    /// targetCount：目标点数（建议 150~400）
    /// minSpacing：点间最小间隔（越大越稀疏，越快）
    /// </summary>
    public static List<Vector3> ExtractSurfacePointsLocal(Transform stoneRoot, int targetCount = 200, float minSpacing = 0.05f)
    {
        if (stoneRoot == null) return new List<Vector3>();

        // 优先走“按三角面面积采样”（分布更均匀）
        if (TryExtractByReadableMesh(stoneRoot, targetCount, minSpacing, out var ptsByMesh))
            return ptsByMesh;

        // mesh 不可读：走 collider raycast 采样（不依赖 Read/Write）
        return ExtractByColliderRaycast(stoneRoot, targetCount, minSpacing);
    }

    // 兼容旧版/控制器调用：如果你那边还传了第 4 个参数（不同版本可能用于调试/开关/seed等），
    // 这里提供几个常见类型的重载，全部忽略第 4 个参数，保持行为一致。
    public static List<Vector3> ExtractSurfacePointsLocal(Transform stoneRoot, int targetCount, float minSpacing, bool _)
        => ExtractSurfacePointsLocal(stoneRoot, targetCount, minSpacing);

    public static List<Vector3> ExtractSurfacePointsLocal(Transform stoneRoot, int targetCount, float minSpacing, int _)
        => ExtractSurfacePointsLocal(stoneRoot, targetCount, minSpacing);

    public static List<Vector3> ExtractSurfacePointsLocal(Transform stoneRoot, int targetCount, float minSpacing, float _)
        => ExtractSurfacePointsLocal(stoneRoot, targetCount, minSpacing);


    // =========================
    // 路径 1：mesh 可读 => 三角面采样
    // =========================
    private struct Tri
    {
        public Vector3 a, b, c;
        public float area;
    }

    private static bool TryExtractByReadableMesh(Transform root, int targetCount, float minSpacing, out List<Vector3> points)
    {
        points = null;

        // 收集三角面（需要 mesh.isReadable）
        if (!TryCollectTrianglesLocal(root, out var tris, out float totalArea))
            return false;

        if (tris.Count == 0 || totalArea <= 0f)
            return false;

        // 多采一些再筛选，保证点更均匀
        int rawCount = Mathf.Max(targetCount * 3, targetCount);
        var raw = new List<Vector3>(rawCount);

        for (int i = 0; i < rawCount; i++)
            raw.Add(SamplePointOnSurface(tris, totalArea));

        var filtered = GridFilter(raw, minSpacing);
        if (filtered.Count > targetCount)
            filtered.RemoveRange(targetCount, filtered.Count - targetCount);

        points = filtered;
        return true;
    }

    private static bool TryCollectTrianglesLocal(Transform root, out List<Tri> tris, out float totalArea)
    {
        tris = new List<Tri>(2048);
        totalArea = 0f;

        var mfs = root.GetComponentsInChildren<MeshFilter>(true);
        if (mfs == null || mfs.Length == 0) return false;

        for (int m = 0; m < mfs.Length; m++)
        {
            var mf = mfs[m];
            if (mf == null) continue;

            var mesh = mf.sharedMesh;
            if (mesh == null) continue;

            // 如果 mesh 不可读，就直接失败，交给 collider 路径
            if (!mesh.isReadable)
                return false;

            var verts = mesh.vertices;
            var idx = mesh.triangles;
            if (verts == null || verts.Length == 0 || idx == null || idx.Length < 3) continue;

            // 把子物体 mesh 坐标统一转换到 root 本地坐标
            Matrix4x4 toRootLocal = root.worldToLocalMatrix * mf.transform.localToWorldMatrix;

            for (int i = 0; i < idx.Length; i += 3)
            {
                int i0 = idx[i];
                int i1 = idx[i + 1];
                int i2 = idx[i + 2];
                if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length) continue;

                Vector3 a = toRootLocal.MultiplyPoint3x4(verts[i0]);
                Vector3 b = toRootLocal.MultiplyPoint3x4(verts[i1]);
                Vector3 c = toRootLocal.MultiplyPoint3x4(verts[i2]);

                float area = Vector3.Cross(b - a, c - a).magnitude * 0.5f;
                if (area <= 1e-8f) continue;

                tris.Add(new Tri { a = a, b = b, c = c, area = area });
                totalArea += area;
            }
        }

        return tris.Count > 0;
    }

    private static Vector3 SamplePointOnSurface(List<Tri> tris, float totalArea)
    {
        float pick = Random.value * totalArea;
        Tri t = tris[0];

        for (int i = 0; i < tris.Count; i++)
        {
            pick -= tris[i].area;
            if (pick <= 0f) { t = tris[i]; break; }
        }

        // 三角形内随机点（面积均匀）
        float r1 = Mathf.Sqrt(Random.value);
        float r2 = Random.value;
        return (1 - r1) * t.a + (r1 * (1 - r2)) * t.b + (r1 * r2) * t.c;
    }

    // =========================
    // 路径 2：mesh 不可读 => Collider.Raycast 采样
    // =========================
    private static List<Vector3> ExtractByColliderRaycast(Transform root, int targetCount, float minSpacing)
    {
        // 注意：要求该石构件上已经有 Collider（MeshCollider/Box/...）
        var cols = root.GetComponentsInChildren<Collider>(true);
        var validCols = new List<Collider>(cols.Length);
        for (int i = 0; i < cols.Length; i++)
        {
            var c = cols[i];
            if (c == null || !c.enabled) continue;
            if (c.isTrigger) continue;
            validCols.Add(c);
        }

        if (validCols.Count == 0)
        {
            Debug.LogWarning("[StonePointExtractor] 无法采样：该石构件没有可用 Collider。请确保预览/已归安对象已补齐 MeshCollider。");
            return new List<Vector3>();
        }

        // 用 collider bounds 合并一个总体 bounds
        Bounds wb = validCols[0].bounds;
        for (int i = 1; i < validCols.Count; i++)
            wb.Encapsulate(validCols[i].bounds);

        float radius = wb.extents.magnitude;
        float castDist = Mathf.Max(0.01f, radius * 2.2f); // 从外向内，足够穿过整个物体

        int rawTarget = Mathf.Max(targetCount * 3, targetCount);
        int maxAttempts = rawTarget * 6; // 防止某些形状射线很难命中

        var raw = new List<Vector3>(rawTarget);

        int attempts = 0;
        while (raw.Count < rawTarget && attempts < maxAttempts)
        {
            attempts++;

            // 随机方向，从 bounds 外一圈向内打
            Vector3 dir = Random.onUnitSphere;
            Vector3 start = wb.center + dir * (radius * 1.3f + 0.05f);
            Ray ray = new Ray(start, -dir);

            bool hitAny = false;
            RaycastHit best = default;
            float bestDist = float.PositiveInfinity;

            // 使用 Collider.Raycast：只测本石构件的 collider，避免被场景其它物体干扰
            for (int i = 0; i < validCols.Count; i++)
            {
                var col = validCols[i];
                if (col == null) continue;

                if (col.Raycast(ray, out var hit, castDist))
                {
                    if (hit.distance < bestDist)
                    {
                        bestDist = hit.distance;
                        best = hit;
                        hitAny = true;
                    }
                }
            }

            if (!hitAny) continue;

            Vector3 local = root.InverseTransformPoint(best.point);
            raw.Add(local);
        }

        // 均匀筛选
        var filtered = GridFilter(raw, minSpacing);
        if (filtered.Count > targetCount)
            filtered.RemoveRange(targetCount, filtered.Count - targetCount);

        // 兜底：如果过滤后太少，放宽 spacing 再来一次
        if (filtered.Count < Mathf.Max(16, targetCount / 4) && raw.Count > 0)
        {
            float relaxed = Mathf.Max(0.001f, minSpacing * 0.5f);
            filtered = GridFilter(raw, relaxed);
            if (filtered.Count > targetCount)
                filtered.RemoveRange(targetCount, filtered.Count - targetCount);
        }

        return filtered;
    }

    // =========================
    // 工具：网格筛（去扎堆）
    // =========================
    private static List<Vector3> GridFilter(List<Vector3> points, float cellSize)
    {
        var result = new List<Vector3>(points.Count);
        var used = new HashSet<Vector3Int>();

        float inv = 1f / Mathf.Max(1e-6f, cellSize);

        for (int i = 0; i < points.Count; i++)
        {
            Vector3 p = points[i];
            var key = new Vector3Int(
                Mathf.FloorToInt(p.x * inv),
                Mathf.FloorToInt(p.y * inv),
                Mathf.FloorToInt(p.z * inv));

            if (used.Add(key))
                result.Add(p);
        }

        return result;
    }
}
