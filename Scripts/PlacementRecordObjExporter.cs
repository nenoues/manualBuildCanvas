using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public static class PlacementRecordObjExporter
{
    private struct MeshEntry
    {
        public Mesh mesh;
        public Matrix4x4 localToWorld;
        public Material[] materials;
        public Renderer renderer;
        public bool ownsMesh;
    }

    public static string Export(GameObject[] selection, string folder, string baseName,
        int atlasSize = 2048, int padding = 2, int maxAtlasSize = 8192)
    {
        if (selection == null || selection.Length == 0)
            throw new InvalidOperationException("没有可导出的模型.");
        Directory.CreateDirectory(folder);

        List<MeshEntry> entries = CollectMeshes(selection);
        if (entries.Count == 0)
            throw new InvalidOperationException("没有找到可导出的网格.");
        bool hasReadableMesh = false;
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].mesh != null && entries[i].mesh.isReadable) { hasReadableMesh = true; break; }
        if (!hasReadableMesh)
            throw new InvalidOperationException("网格不可读,无法导出OBJ.");

        string objPath = Path.Combine(folder, baseName + ".obj");
        string mtlPath = Path.Combine(folder, baseName + ".mtl");
        string atlasPath = Path.Combine(folder, baseName + "_atlas.png");
        var temporaryTextures = new List<Texture2D>();

        try
        {
            Dictionary<Material, int> materialIndices;
            List<Texture2D> textures = CollectTextures(entries, temporaryTextures, out materialIndices);
            atlasSize = Mathf.NextPowerOfTwo(Mathf.Clamp(atlasSize, 512, maxAtlasSize));
            atlasSize = Mathf.Max(atlasSize, SuggestAtlasSize(textures, padding, maxAtlasSize));

            var atlas = new Texture2D(atlasSize, atlasSize, TextureFormat.RGBA32, false);
            temporaryTextures.Add(atlas);
            Rect[] rects = atlas.PackTextures(textures.ToArray(), padding, atlasSize, false);
            atlas.Apply(false, false);
            File.WriteAllBytes(atlasPath, atlas.EncodeToPNG());

            WriteMtl(mtlPath, Path.GetFileName(atlasPath));
            WriteObjStreamed(objPath, Path.GetFileName(mtlPath), baseName,
                entries, ComputePivot(entries), rects, materialIndices);

            return "导出完成,OBJ:" + objPath + ",MTL:" + mtlPath + ",纹理:" + atlasPath;
        }
        finally
        {
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].ownsMesh && entries[i].mesh != null)
                    UnityEngine.Object.Destroy(entries[i].mesh);
            for (int i = 0; i < temporaryTextures.Count; i++)
                if (temporaryTextures[i] != null)
                    UnityEngine.Object.Destroy(temporaryTextures[i]);
        }
    }

    private static List<MeshEntry> CollectMeshes(GameObject[] selection)
    {
        var entries = new List<MeshEntry>();
        var seen = new HashSet<int>();
        for (int i = 0; i < selection.Length; i++)
        {
            GameObject root = selection[i];
            if (root == null) continue;

            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(true);
            for (int j = 0; j < filters.Length; j++)
            {
                MeshFilter filter = filters[j];
                MeshRenderer renderer = filter != null ? filter.GetComponent<MeshRenderer>() : null;
                if (filter == null || filter.sharedMesh == null || renderer == null || !seen.Add(filter.GetInstanceID())) continue;
                entries.Add(new MeshEntry
                {
                    mesh = filter.sharedMesh,
                    localToWorld = filter.transform.localToWorldMatrix,
                    materials = renderer.sharedMaterials,
                    renderer = renderer,
                    ownsMesh = false
                });
            }

            SkinnedMeshRenderer[] skinned = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int j = 0; j < skinned.Length; j++)
            {
                SkinnedMeshRenderer renderer = skinned[j];
                if (renderer == null || renderer.sharedMesh == null || !seen.Add(renderer.GetInstanceID())) continue;
                var baked = new Mesh { name = renderer.sharedMesh.name + "_Baked" };
                renderer.BakeMesh(baked);
                entries.Add(new MeshEntry
                {
                    mesh = baked,
                    localToWorld = renderer.transform.localToWorldMatrix,
                    materials = renderer.sharedMaterials,
                    renderer = renderer,
                    ownsMesh = true
                });
            }
        }
        return entries;
    }

    private static List<Texture2D> CollectTextures(List<MeshEntry> entries,
        List<Texture2D> temporaryTextures, out Dictionary<Material, int> materialIndices)
    {
        var textures = new List<Texture2D>();
        var textureKeys = new Dictionary<int, int>();
        materialIndices = new Dictionary<Material, int>();

        Texture2D white = MakeSolidTexture(Color.white);
        textures.Add(white);
        temporaryTextures.Add(white);

        for (int e = 0; e < entries.Count; e++)
        {
            Material[] materials = entries[e].materials;
            if (materials == null) continue;
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null || materialIndices.ContainsKey(material)) continue;
                Texture2D source = GetDiffuseTexture(material);
                int key = source != null ? source.GetInstanceID() : material.GetInstanceID();
                if (!textureKeys.TryGetValue(key, out int index))
                {
                    Texture2D readable = source != null
                        ? MakeReadableCopy(source)
                        : MakeSolidTexture(GetMaterialColor(material));
                    if (readable == null) readable = MakeSolidTexture(Color.white);
                    index = textures.Count;
                    textureKeys[key] = index;
                    textures.Add(readable);
                    temporaryTextures.Add(readable);
                }
                materialIndices[material] = index;
            }
        }
        return textures;
    }

    private static Vector3 ComputePivot(List<MeshEntry> entries)
    {
        bool found = false;
        Bounds bounds = default;
        for (int i = 0; i < entries.Count; i++)
        {
            Renderer renderer = entries[i].renderer;
            if (renderer == null) continue;
            if (!found) { bounds = renderer.bounds; found = true; }
            else bounds.Encapsulate(renderer.bounds);
        }
        return found ? bounds.center : Vector3.zero;
    }

    private static void WriteObjStreamed(string path, string mtlFileName, string baseName,
        List<MeshEntry> entries, Vector3 pivot, Rect[] rects, Dictionary<Material, int> materialIndices)
    {
        var utf8NoBom = new UTF8Encoding(false);
        using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024))
        using (var writer = new StreamWriter(stream, utf8NoBom, 1024 * 1024))
        {
            writer.NewLine = "\n";
            writer.WriteLine("mtllib " + mtlFileName);
            writer.WriteLine("g " + baseName);
            writer.WriteLine("usemtl AtlasMat");
            writer.WriteLine("s off");

            int nextIndex = 1;
            for (int e = 0; e < entries.Count; e++)
            {
                MeshEntry entry = entries[e];
                Mesh mesh = entry.mesh;
                if (mesh == null || !mesh.isReadable) continue;

                Vector3[] vertices = mesh.vertices;
                Vector3[] normals = mesh.normals;
                Vector2[] uvs = mesh.uv;
                bool hasNormals = normals != null && normals.Length == vertices.Length;
                bool hasUvs = uvs != null && uvs.Length == vertices.Length;
                Matrix4x4 normalMatrix = entry.localToWorld.inverse.transpose;
                bool mirrored = entry.localToWorld.determinant < 0f;

                int subMeshCount = Mathf.Max(1, mesh.subMeshCount);
                for (int sub = 0; sub < subMeshCount; sub++)
                {
                    int[] triangles;
                    try { triangles = mesh.GetTriangles(sub); }
                    catch { triangles = mesh.triangles; }
                    if (triangles == null || triangles.Length == 0) continue;

                    Material material = entry.materials != null && sub < entry.materials.Length
                        ? entry.materials[sub] : null;
                    int textureIndex = material != null && materialIndices.TryGetValue(material, out int foundIndex)
                        ? foundIndex : 0;
                    Rect atlasRect = rects != null && textureIndex < rects.Length
                        ? rects[textureIndex] : new Rect(0f, 0f, 1f, 1f);
                    GetTextureTransform(material, out Vector2 tiling, out Vector2 offset);

                    var indexMap = new Dictionary<int, int>();
                    var orderedVertices = new List<int>();
                    for (int i = 0; i < triangles.Length; i++)
                    {
                        int original = GetTriangleVertex(triangles, i, mirrored);
                        if (indexMap.ContainsKey(original)) continue;
                        indexMap[original] = nextIndex++;
                        orderedVertices.Add(original);
                    }

                    for (int i = 0; i < orderedVertices.Count; i++)
                    {
                        Vector3 v = entry.localToWorld.MultiplyPoint3x4(vertices[orderedVertices[i]]) - pivot;
                        WriteVector3(writer, "v", v.x, v.y, -v.z);
                    }
                    for (int i = 0; i < orderedVertices.Count; i++)
                    {
                        int original = orderedVertices[i];
                        Vector2 uv = hasUvs ? uvs[original] : Vector2.zero;
                        uv = uv * tiling + offset;
                        uv.x = Mathf.Repeat(uv.x, 1f);
                        uv.y = Mathf.Repeat(uv.y, 1f);
                        WriteVector2(writer, "vt",
                            atlasRect.x + uv.x * atlasRect.width,
                            atlasRect.y + uv.y * atlasRect.height);
                    }
                    for (int i = 0; i < orderedVertices.Count; i++)
                    {
                        int original = orderedVertices[i];
                        Vector3 n = hasNormals
                            ? normalMatrix.MultiplyVector(normals[original]).normalized
                            : Vector3.up;
                        WriteVector3(writer, "vn", n.x, n.y, -n.z);
                    }

                    for (int i = 0; i + 2 < triangles.Length; i += 3)
                    {
                        int a = indexMap[GetTriangleVertex(triangles, i, mirrored)];
                        int b = indexMap[GetTriangleVertex(triangles, i + 1, mirrored)];
                        int c = indexMap[GetTriangleVertex(triangles, i + 2, mirrored)];
                        writer.Write("f "); WriteFaceIndex(writer, a);
                        writer.Write(' '); WriteFaceIndex(writer, c);
                        writer.Write(' '); WriteFaceIndex(writer, b);
                        writer.WriteLine();
                    }
                }
            }
        }
    }

    private static int GetTriangleVertex(int[] triangles, int index, bool mirrored)
    {
        if (!mirrored) return triangles[index];
        int position = index % 3;
        if (position == 1) return triangles[index + 1];
        if (position == 2) return triangles[index - 1];
        return triangles[index];
    }

    private static void WriteVector3(StreamWriter writer, string prefix, float x, float y, float z)
    {
        writer.Write(prefix); writer.Write(' ');
        writer.Write(x.ToString("R", CultureInfo.InvariantCulture)); writer.Write(' ');
        writer.Write(y.ToString("R", CultureInfo.InvariantCulture)); writer.Write(' ');
        writer.WriteLine(z.ToString("R", CultureInfo.InvariantCulture));
    }

    private static void WriteVector2(StreamWriter writer, string prefix, float x, float y)
    {
        writer.Write(prefix); writer.Write(' ');
        writer.Write(x.ToString("R", CultureInfo.InvariantCulture)); writer.Write(' ');
        writer.WriteLine(y.ToString("R", CultureInfo.InvariantCulture));
    }

    private static void WriteFaceIndex(StreamWriter writer, int index)
    {
        writer.Write(index); writer.Write('/'); writer.Write(index); writer.Write('/'); writer.Write(index);
    }

    private static void WriteMtl(string path, string atlasFileName)
    {
        using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
        {
            writer.NewLine = "\n";
            writer.WriteLine("newmtl AtlasMat");
            writer.WriteLine("Ka 1 1 1");
            writer.WriteLine("Kd 1 1 1");
            writer.WriteLine("Ks 0 0 0");
            writer.WriteLine("d 1");
            writer.WriteLine("illum 2");
            writer.WriteLine("map_Kd " + atlasFileName);
        }
    }

    private static void GetTextureTransform(Material material, out Vector2 tiling, out Vector2 offset)
    {
        tiling = Vector2.one;
        offset = Vector2.zero;
        if (material == null) return;
        string property = material.HasProperty("_BaseMap_ST") ? "_BaseMap_ST" :
            (material.HasProperty("_MainTex_ST") ? "_MainTex_ST" : null);
        if (property == null) return;
        Vector4 st = material.GetVector(property);
        tiling = new Vector2(st.x, st.y);
        offset = new Vector2(st.z, st.w);
    }

    private static Texture2D GetDiffuseTexture(Material material)
    {
        if (material == null) return null;
        if (material.HasProperty("_BaseMap")) return material.GetTexture("_BaseMap") as Texture2D;
        if (material.HasProperty("_MainTex")) return material.GetTexture("_MainTex") as Texture2D;
        return material.mainTexture as Texture2D;
    }

    private static Color GetMaterialColor(Material material)
    {
        if (material == null) return Color.white;
        if (material.HasProperty("_BaseColor")) return material.GetColor("_BaseColor");
        if (material.HasProperty("_Color")) return material.GetColor("_Color");
        return Color.white;
    }

    private static Texture2D MakeReadableCopy(Texture2D source)
    {
        RenderTexture temporary = RenderTexture.GetTemporary(
            Mathf.Max(1, source.width), Mathf.Max(1, source.height), 0, RenderTextureFormat.ARGB32);
        RenderTexture previous = RenderTexture.active;
        try
        {
            Graphics.Blit(source, temporary);
            RenderTexture.active = temporary;
            var copy = new Texture2D(temporary.width, temporary.height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, temporary.width, temporary.height), 0, 0);
            copy.Apply(false, false);
            return copy;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(temporary);
        }
    }

    private static Texture2D MakeSolidTexture(Color color)
    {
        var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        texture.SetPixel(0, 0, color);
        texture.Apply(false, false);
        return texture;
    }

    private static int SuggestAtlasSize(List<Texture2D> textures, int padding, int maximum)
    {
        long area = 0;
        int maximumDimension = 1;
        for (int i = 0; i < textures.Count; i++)
        {
            Texture2D texture = textures[i];
            if (texture == null) continue;
            int width = Mathf.Max(1, texture.width);
            int height = Mathf.Max(1, texture.height);
            maximumDimension = Mathf.Max(maximumDimension, Mathf.Max(width, height));
            area += (long)(width + padding * 2) * (height + padding * 2);
        }
        int size = Mathf.NextPowerOfTwo(Mathf.CeilToInt(Mathf.Sqrt((float)(area / 0.75f))));
        size = Mathf.Max(size, Mathf.NextPowerOfTwo(maximumDimension));
        return Mathf.Clamp(size, 512, Mathf.NextPowerOfTwo(maximum));
    }
}
