using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 面向大体量石件的运行时 OBJ 导入器.
/// 文本解析和文件读取放到工作线程;Mesh,Material,Texture2D 等 Unity 对象
/// 仍在主线程创建,并按组/材质分帧执行,避免长时间独占单帧.
/// </summary>
public static class AsyncStoneObjImporter
{
    private sealed class ParseProgress
    {
        public volatile string Stage = "准备读取模型";
        public volatile int Percent;
    }

    private sealed class ParsedObj
    {
        public string Name;
        public readonly List<MeshChunk> Chunks = new List<MeshChunk>();
        public readonly Dictionary<string, ParsedMaterial> Materials =
            new Dictionary<string, ParsedMaterial>(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class MeshChunk
    {
        public string Name;
        public Vector3[] Vertices;
        public Vector3[] Normals;
        public Vector2[] UVs;
        public string[] MaterialNames;
        public int[][] Triangles;
        public bool RecalculateNormals;
    }

    private sealed class ParsedMaterial
    {
        public string Name;
        public Color Diffuse = new Color(0.8f, 0.8f, 0.8f, 1f);
        public string TexturePath;
    }

    private struct VertexKey : IEquatable<VertexKey>
    {
        public int Vertex;
        public int UV;
        public int Normal;

        public bool Equals(VertexKey other)
        {
            return Vertex == other.Vertex && UV == other.UV && Normal == other.Normal;
        }

        public override bool Equals(object obj)
        {
            return obj is VertexKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Vertex;
                hash = (hash * 397) ^ UV;
                hash = (hash * 397) ^ Normal;
                return hash;
            }
        }
    }

    private sealed class ChunkBuilder
    {
        private readonly List<Vector3> _sourceVertices;
        private readonly List<Vector3> _sourceNormals;
        private readonly List<Vector2> _sourceUVs;
        private readonly Dictionary<VertexKey, int> _remap = new Dictionary<VertexKey, int>();
        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Vector3> _normals = new List<Vector3>();
        private readonly List<Vector2> _uvs = new List<Vector2>();
        private readonly Dictionary<string, List<int>> _triangles =
            new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _materialOrder = new List<string>();
        private bool _recalculateNormals;

        public readonly string Name;
        public int FaceCount { get; private set; }

        public ChunkBuilder(
            string name,
            List<Vector3> sourceVertices,
            List<Vector3> sourceNormals,
            List<Vector2> sourceUVs)
        {
            Name = string.IsNullOrWhiteSpace(name) ? "default" : name;
            _sourceVertices = sourceVertices;
            _sourceNormals = sourceNormals;
            _sourceUVs = sourceUVs;
        }

        public void PushFace(string materialName, List<VertexKey> face)
        {
            if (face == null || face.Count < 3) return;

            if (string.IsNullOrWhiteSpace(materialName)) materialName = "default";
            if (!_triangles.TryGetValue(materialName, out var indices))
            {
                indices = new List<int>();
                _triangles.Add(materialName, indices);
                _materialOrder.Add(materialName);
            }

            int[] remapped = new int[face.Count];
            for (int i = 0; i < face.Count; i++)
                remapped[i] = GetOrCreateVertex(face[i]);

            if (remapped.Length == 4)
            {
                indices.Add(remapped[0]);
                indices.Add(remapped[1]);
                indices.Add(remapped[2]);
                indices.Add(remapped[2]);
                indices.Add(remapped[3]);
                indices.Add(remapped[0]);
            }
            else
            {
                for (int i = 2; i < remapped.Length; i++)
                {
                    indices.Add(remapped[0]);
                    indices.Add(remapped[i - 1]);
                    indices.Add(remapped[i]);
                }
            }

            FaceCount++;
        }

        private int GetOrCreateVertex(VertexKey key)
        {
            if (_remap.TryGetValue(key, out int index)) return index;

            index = _vertices.Count;
            _remap.Add(key, index);

            _vertices.Add(key.Vertex >= 0 && key.Vertex < _sourceVertices.Count
                ? _sourceVertices[key.Vertex]
                : Vector3.zero);

            if (key.Normal >= 0 && key.Normal < _sourceNormals.Count)
                _normals.Add(_sourceNormals[key.Normal]);
            else
            {
                _normals.Add(Vector3.zero);
                _recalculateNormals = true;
            }

            _uvs.Add(key.UV >= 0 && key.UV < _sourceUVs.Count
                ? _sourceUVs[key.UV]
                : Vector2.zero);

            return index;
        }

        public MeshChunk BuildData()
        {
            var triangleSets = new int[_materialOrder.Count][];
            for (int i = 0; i < _materialOrder.Count; i++)
                triangleSets[i] = _triangles[_materialOrder[i]].ToArray();

            return new MeshChunk
            {
                Name = Name,
                Vertices = _vertices.ToArray(),
                Normals = _normals.ToArray(),
                UVs = _uvs.ToArray(),
                MaterialNames = _materialOrder.ToArray(),
                Triangles = triangleSets,
                RecalculateNormals = _recalculateNormals
            };
        }
    }

    public static IEnumerator Load(
        string objPath,
        string mtlPath,
        Action<GameObject> onDone,
        Action<Exception> onError = null,
        Action<float, string> onProgress = null)
    {
        if (string.IsNullOrWhiteSpace(objPath) || !File.Exists(objPath))
        {
            onError?.Invoke(new FileNotFoundException("模型文件不存在", objPath));
            yield break;
        }

        var progress = new ParseProgress();
        Task<ParsedObj> parseTask = Task.Run(() => ParseFiles(objPath, mtlPath, progress));

        while (!parseTask.IsCompleted)
        {
            onProgress?.Invoke(Mathf.Clamp01(progress.Percent / 100f) * 0.7f, progress.Stage);
            yield return null;
        }

        if (parseTask.IsFaulted)
        {
            onError?.Invoke(parseTask.Exception?.GetBaseException() ?? new Exception("模型文件后台解析失败"));
            yield break;
        }

        if (parseTask.IsCanceled)
        {
            onError?.Invoke(new OperationCanceledException("模型文件后台解析已取消"));
            yield break;
        }

        ParsedObj parsed = parseTask.Result;
        var textureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        var materialCache = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        var materialList = new List<ParsedMaterial>(parsed.Materials.Values);

        for (int i = 0; i < materialList.Count; i++)
        {
            ParsedMaterial info = materialList[i];
            Texture2D texture = null;

            if (!string.IsNullOrWhiteSpace(info.TexturePath) && File.Exists(info.TexturePath))
            {
                if (!textureCache.TryGetValue(info.TexturePath, out texture))
                {
                    string texturePath = info.TexturePath;
                    Task<byte[]> readTask = Task.Run(() => File.ReadAllBytes(texturePath));
                    while (!readTask.IsCompleted)
                    {
                        float p = 0.70f + 0.12f * (i / (float)Mathf.Max(1, materialList.Count));
            onProgress?.Invoke(p, $"读取纹理,第{i + 1}项,共{materialList.Count}项");
                        yield return null;
                    }

                    if (!readTask.IsFaulted && readTask.Result != null && readTask.Result.Length > 0)
                    {
                        texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (texture.LoadImage(readTask.Result, true))
                        {
                            texture.name = Path.GetFileName(texturePath);
                            texture.wrapMode = TextureWrapMode.Repeat;
                            texture.filterMode = FilterMode.Bilinear;
                            textureCache[texturePath] = texture;
                        }
                        else
                        {
                            UnityEngine.Object.Destroy(texture);
                            texture = null;
                        }
                    }
                }
            }

            materialCache[info.Name] = CreateMaterial(info.Name, info.Diffuse, texture);
            onProgress?.Invoke(
                0.70f + 0.12f * ((i + 1) / (float)Mathf.Max(1, materialList.Count)),
                $"创建材质,第{i + 1}项,共{materialList.Count}项");
            yield return null;
        }

        var root = new GameObject(string.IsNullOrWhiteSpace(parsed.Name) ? "WavefrontObject" : parsed.Name);
        root.transform.localScale = new Vector3(-1f, 1f, 1f);

        for (int i = 0; i < parsed.Chunks.Count; i++)
        {
            Exception buildError = null;
            try
            {
                MeshChunk chunk = parsed.Chunks[i];
                var child = new GameObject(chunk.Name);
                child.transform.SetParent(root.transform, false);

                var filter = child.AddComponent<MeshFilter>();
                var renderer = child.AddComponent<MeshRenderer>();
                var mesh = new Mesh
                {
                    name = chunk.Name,
                    indexFormat = chunk.Vertices.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                    subMeshCount = chunk.Triangles.Length
                };

                mesh.vertices = chunk.Vertices;
                mesh.uv = chunk.UVs;
                if (!chunk.RecalculateNormals) mesh.normals = chunk.Normals;

                for (int sub = 0; sub < chunk.Triangles.Length; sub++)
                    mesh.SetTriangles(chunk.Triangles[sub], sub, false);

                if (chunk.RecalculateNormals) mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                filter.sharedMesh = mesh;

                var materials = new Material[chunk.MaterialNames.Length];
                for (int m = 0; m < materials.Length; m++)
                {
                    if (!materialCache.TryGetValue(chunk.MaterialNames[m], out materials[m]))
                        materials[m] = CreateMaterial(chunk.MaterialNames[m], new Color(0.8f, 0.8f, 0.8f, 1f), null);
                }
                renderer.sharedMaterials = materials;

                float buildProgress = (i + 1) / (float)Mathf.Max(1, parsed.Chunks.Count);
            onProgress?.Invoke(0.82f + 0.18f * buildProgress, $"创建网格,第{i + 1}项,共{parsed.Chunks.Count}项");
            }
            catch (Exception ex)
            {
                buildError = ex;
            }

            if (buildError != null)
            {
                UnityEngine.Object.Destroy(root);
                onError?.Invoke(buildError);
                yield break;
            }

            yield return null;
        }

        onProgress?.Invoke(1f, "石件加载完成");
        onDone?.Invoke(root);
    }

    private static ParsedObj ParseFiles(string objPath, string mtlPath, ParseProgress progress)
    {
        var result = new ParsedObj { Name = Path.GetFileNameWithoutExtension(objPath) };
        ParseMtl(mtlPath, Path.GetDirectoryName(objPath), result.Materials);

        var sourceVertices = new List<Vector3>();
        var sourceNormals = new List<Vector3>();
        var sourceUVs = new List<Vector2>();
        var builders = new Dictionary<string, ChunkBuilder>(StringComparer.Ordinal);
        var builderOrder = new List<ChunkBuilder>();
        var face = new List<VertexKey>(8);

        ChunkBuilder current = GetBuilder("default", builders, builderOrder, sourceVertices, sourceNormals, sourceUVs);
        string currentMaterial = "default";
        long fileLength = new FileInfo(objPath).Length;

        progress.Stage = "后台解析模型文件";
        using (var stream = new FileStream(objPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.SequentialScan))
        using (var reader = new StreamReader(stream))
        {
            string line;
            int lineCounter = 0;
            while ((line = reader.ReadLine()) != null)
            {
                lineCounter++;
                if (line.Length < 2 || line[0] == '#') continue;

                if (line.StartsWith("v ", StringComparison.Ordinal))
                {
                    if (TryReadVector3(line, 2, out var value))
                        sourceVertices.Add(value);
                }
                else if (line.StartsWith("vn ", StringComparison.Ordinal))
                {
                    if (TryReadVector3(line, 3, out var value))
                        sourceNormals.Add(value);
                }
                else if (line.StartsWith("vt ", StringComparison.Ordinal))
                {
                    if (TryReadVector2(line, 3, out var value))
                        sourceUVs.Add(value);
                }
                else if (line.StartsWith("usemtl ", StringComparison.Ordinal))
                {
                    currentMaterial = line.Substring(7).Trim();
                }
                else if (line.StartsWith("g ", StringComparison.Ordinal) || line.StartsWith("o ", StringComparison.Ordinal))
                {
                    string name = line.Substring(2).Trim();
                    current = GetBuilder(name, builders, builderOrder, sourceVertices, sourceNormals, sourceUVs);
                }
                else if (line.StartsWith("f ", StringComparison.Ordinal))
                {
                    face.Clear();
                    ParseFace(line, 2, sourceVertices.Count, sourceUVs.Count, sourceNormals.Count, face);
                    current.PushFace(currentMaterial, face);
                }

                if ((lineCounter & 0x3FFF) == 0 && fileLength > 0)
                    progress.Percent = Mathf.Clamp((int)(stream.Position * 100L / fileLength), 0, 99);
            }
        }

        progress.Stage = "整理网格数据";
        for (int i = 0; i < builderOrder.Count; i++)
        {
            if (builderOrder[i].FaceCount <= 0) continue;
            result.Chunks.Add(builderOrder[i].BuildData());
            progress.Percent = 99;
        }

        progress.Percent = 100;
        return result;
    }

    private static ChunkBuilder GetBuilder(
        string name,
        Dictionary<string, ChunkBuilder> builders,
        List<ChunkBuilder> order,
        List<Vector3> vertices,
        List<Vector3> normals,
        List<Vector2> uvs)
    {
        if (string.IsNullOrWhiteSpace(name)) name = "default";
        if (builders.TryGetValue(name, out var builder)) return builder;

        builder = new ChunkBuilder(name, vertices, normals, uvs);
        builders.Add(name, builder);
        order.Add(builder);
        return builder;
    }

    private static void ParseFace(
        string line,
        int start,
        int vertexCount,
        int uvCount,
        int normalCount,
        List<VertexKey> output)
    {
        int i = start;
        while (i < line.Length)
        {
            while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
            if (i >= line.Length) break;

            int end = i;
            while (end < line.Length && !char.IsWhiteSpace(line[end])) end++;

            int slash1 = IndexOf(line, '/', i, end);
            int slash2 = slash1 >= 0 ? IndexOf(line, '/', slash1 + 1, end) : -1;

            int vi = ParseInt(line, i, slash1 >= 0 ? slash1 : end);
            int ti = -1;
            int ni = -1;

            if (slash1 >= 0)
            {
                int uvEnd = slash2 >= 0 ? slash2 : end;
                if (uvEnd > slash1 + 1) ti = ParseInt(line, slash1 + 1, uvEnd);
                if (slash2 >= 0 && end > slash2 + 1) ni = ParseInt(line, slash2 + 1, end);
            }

            output.Add(new VertexKey
            {
                Vertex = ResolveObjIndex(vi, vertexCount),
                UV = ResolveObjIndex(ti, uvCount),
                Normal = ResolveObjIndex(ni, normalCount)
            });

            i = end + 1;
        }
    }

    private static int ResolveObjIndex(int value, int count)
    {
        if (value > 0) return value - 1;
        if (value < 0) return count + value;
        return -1;
    }

    private static int IndexOf(string text, char value, int start, int end)
    {
        for (int i = start; i < end; i++)
            if (text[i] == value) return i;
        return -1;
    }

    private static int ParseInt(string text, int start, int end)
    {
        if (start >= end) return 0;
        bool negative = text[start] == '-';
        if (negative || text[start] == '+') start++;
        int value = 0;
        for (int i = start; i < end; i++)
        {
            char c = text[i];
            if (c < '0' || c > '9') break;
            value = value * 10 + (c - '0');
        }
        return negative ? -value : value;
    }

    private static bool TryReadVector3(string line, int start, out Vector3 value)
    {
        value = default;
        int i = start;
        if (!TryReadNextFloat(line, ref i, out float x)) return false;
        if (!TryReadNextFloat(line, ref i, out float y)) return false;
        if (!TryReadNextFloat(line, ref i, out float z)) return false;
        value = new Vector3(x, y, z);
        return true;
    }

    private static bool TryReadVector2(string line, int start, out Vector2 value)
    {
        value = default;
        int i = start;
        if (!TryReadNextFloat(line, ref i, out float x)) return false;
        if (!TryReadNextFloat(line, ref i, out float y)) return false;
        value = new Vector2(x, y);
        return true;
    }

    private static bool TryReadNextFloat(string line, ref int index, out float value)
    {
        value = 0f;
        while (index < line.Length && char.IsWhiteSpace(line[index])) index++;
        if (index >= line.Length) return false;

        int end = index;
        while (end < line.Length && !char.IsWhiteSpace(line[end])) end++;
        bool parsed = float.TryParse(
            line.Substring(index, end - index),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out value);
        index = end;
        return parsed;
    }

    private static void ParseMtl(
        string mtlPath,
        string objDirectory,
        Dictionary<string, ParsedMaterial> output)
    {
        if (string.IsNullOrWhiteSpace(mtlPath) || !File.Exists(mtlPath)) return;

        string mtlDirectory = Path.GetDirectoryName(mtlPath);
        ParsedMaterial current = null;

        foreach (string raw in File.ReadLines(mtlPath))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            if (line.StartsWith("newmtl ", StringComparison.OrdinalIgnoreCase))
            {
                string name = line.Substring(7).Trim();
                current = new ParsedMaterial { Name = name };
                output[name] = current;
            }
            else if (current != null && line.StartsWith("Kd ", StringComparison.OrdinalIgnoreCase))
            {
                if (TryReadVector3(line, 3, out var values))
                    current.Diffuse = new Color(values.x, values.y, values.z, 1f);
            }
            else if (current != null && line.StartsWith("map_Kd ", StringComparison.OrdinalIgnoreCase))
            {
                string relative = line.Substring(7).Trim().Trim('"');
                current.TexturePath = ResolveTexturePath(relative, mtlDirectory, objDirectory);
            }
        }
    }

    private static string ResolveTexturePath(string relative, string mtlDirectory, string objDirectory)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        if (Path.IsPathRooted(relative)) return relative;

        string byMtl = string.IsNullOrWhiteSpace(mtlDirectory) ? relative : Path.Combine(mtlDirectory, relative);
        if (File.Exists(byMtl)) return byMtl;

        string byObj = string.IsNullOrWhiteSpace(objDirectory) ? relative : Path.Combine(objDirectory, relative);
        if (File.Exists(byObj)) return byObj;

        return byMtl;
    }

    private static Material CreateMaterial(string name, Color color, Texture2D texture)
    {
        Shader shader = null;
        var pipeline = GraphicsSettings.currentRenderPipeline;
        string pipelineName = pipeline != null ? pipeline.GetType().Name : string.Empty;

        if (pipelineName.IndexOf("Universal", StringComparison.OrdinalIgnoreCase) >= 0)
            shader = Shader.Find("Universal Render Pipeline/Lit");
        else if (pipelineName.IndexOf("HDRender", StringComparison.OrdinalIgnoreCase) >= 0)
            shader = Shader.Find("HDRP/Lit");

        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Unlit/Texture");

        var material = new Material(shader) { name = string.IsNullOrWhiteSpace(name) ? "default" : name };

        if (material.HasProperty("_BaseMap") && texture != null) material.SetTexture("_BaseMap", texture);
        if (material.HasProperty("_BaseColorMap") && texture != null) material.SetTexture("_BaseColorMap", texture);
        if (material.HasProperty("_MainTex") && texture != null) material.SetTexture("_MainTex", texture);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);

        // 石件扫描模型经常是带开放边界的单层表面.默认背面剔除会导致摄像机
        // 转到表面背侧时局部网格消失,因此仅对交互归安运行时创建的石件材质
        // 开启双面显示,不影响场景主模型及其他模块的材质.
        ConfigureDoubleSided(material);

        return material;
    }

    private static void ConfigureDoubleSided(Material material)
    {
        if (material == null) return;

        material.doubleSidedGI = true;

        if (material.HasProperty("_Cull"))
            material.SetInt("_Cull", (int)CullMode.Off);

        // HDRP使用独立的双面开关和前向剔除属性.
        if (material.HasProperty("_DoubleSidedEnable"))
            material.SetFloat("_DoubleSidedEnable", 1f);
        if (material.HasProperty("_DoubleSidedNormalMode"))
            material.SetFloat("_DoubleSidedNormalMode", 1f);
        if (material.HasProperty("_CullMode"))
            material.SetInt("_CullMode", (int)CullMode.Off);
        if (material.HasProperty("_CullModeForward"))
            material.SetInt("_CullModeForward", (int)CullMode.Off);

        material.EnableKeyword("_DOUBLESIDED_ON");
    }
}
