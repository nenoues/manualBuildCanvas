using Dummiesman;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

public class StoneLoader : MonoBehaviour
{
    public BaseModelPath stoneBaseModelPath = new BaseModelPath();
    private readonly string ConnectionString =
        "Data Source=localhost;Initial Catalog=Stone_component_DB;Integrated Security=True;";

    // ✅基础路径（你已有）
    private string MainDirectory => stoneBaseModelPath.baseModelPath;
    private const string ThumbnailFolderName = "thumbnail";

    // ✅缩略图缓存：避免重复读盘/重复创建 Texture/Sprite
    private readonly Dictionary<string, Sprite> _thumbCache = new();

    // StoneLoader.cs 内新增
    private Transform _runtimeLibraryRoot;

    [Header("Debug Logs")]
    [Tooltip("开启后会输出加载流程中的所有问题分支日志（建议开发期打开，上线可关闭）")]
    public bool enableProblemBranchLogs = true;

    [Tooltip("是否输出成功分支日志（很吵，默认关闭）")]
    public bool enableSuccessLogs = false;

    private const string LOG = "[StoneLoader]";

    private void LogInfo(string msg)
    {
        if (!enableSuccessLogs) return;
        Debug.Log($"{LOG} {msg}");
    }

    private void LogWarn(string msg)
    {
        if (!enableProblemBranchLogs) return;
        Debug.LogWarning($"{LOG} {msg}");
    }

    private void LogErr(string msg)
    {
        // Error 通常都建议输出，不受 enableProblemBranchLogs 影响也可以
        if (!enableProblemBranchLogs) { Debug.LogError($"{LOG} {msg}"); return; }
        Debug.LogError($"{LOG} {msg}");
    }

    private Transform GetOrCreateRuntimeLibraryRoot()
    {
        if (_runtimeLibraryRoot != null) return _runtimeLibraryRoot;

        try
        {
            var rootGo = new GameObject("RuntimeStoneLibrary");
            rootGo.transform.SetParent(transform, false);
            rootGo.SetActive(false); // 关键：库节点整体隐藏
            _runtimeLibraryRoot = rootGo.transform;

            LogInfo("已创建 RuntimeStoneLibrary（隐藏库节点）");
            return _runtimeLibraryRoot;
        }
        catch (Exception ex)
        {
            LogErr($"创建 RuntimeStoneLibrary 失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// ✅只查库/拼路径：不加载OBJ，Prefab=null，不会卡
    /// </summary>
    public List<StoneInfo> QueryAllStoneMetas()
    {
        var stones = new List<StoneInfo>();

        // 基础路径检查（常见问题：路径写错/磁盘不存在）
        if (string.IsNullOrEmpty(MainDirectory))
        {
            LogErr("MainDirectory 为空，无法拼接模型/缩略图路径。");
            return stones;
        }

        // 注意：MainDirectory 可能是盘符路径，Directory.Exists 可靠
        if (!Directory.Exists(MainDirectory))
        {
            LogWarn($"MainDirectory 不存在：{MainDirectory}（后续可能导致模型/缩略图找不到）");
            // 不直接 return，因为你可能只是先查元数据
        }

        try
        {
            using (SqlConnection conn = new SqlConnection(ConnectionString))
            {
                // 连接前提示（常见：SQL服务没起/连接串不对）
                LogInfo("开始连接数据库并查询石件元数据...");

                conn.Open();

                string sql = @"SELECT ComponentID, ObjName, MtlName, TextureName, ComponentPath, ThumbnailName 
                               FROM Stone_Components ";

                using (SqlCommand cmd = new SqlCommand(sql, conn))
                using (SqlDataReader reader = cmd.ExecuteReader())
                {
                    int row = 0;

                    while (reader.Read())
                    {
                        row++;

                        string id = reader["ComponentID"]?.ToString() ?? "";
                        string objName = reader["ObjName"]?.ToString() ?? "";
                        string mtlName = reader["MtlName"]?.ToString() ?? "";
                        string textureName = reader["TextureName"]?.ToString() ?? "";
                        string componentPath = reader["ComponentPath"]?.ToString() ?? "";
                        string thumbnailName = reader["ThumbnailName"]?.ToString() ?? "";

                        // ★问题分支：关键字段缺失 -> 当前行跳过
                        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(objName) || string.IsNullOrEmpty(componentPath))
                        {
                            LogWarn(
                                $"QueryAllStoneMetas 跳过第{row}行：关键字段缺失 " +
                                $"(id='{id}', objName='{objName}', componentPath='{componentPath}')"
                            );
                            continue;
                        }

                        // ★问题分支：辅助字段缺失（不致命，但会影响加载效果）
                        if (string.IsNullOrEmpty(mtlName))
                            LogWarn($"第{row}行 id={id} 的 MtlName 为空（可能导致材质不正确）");

                        if (string.IsNullOrEmpty(textureName))
                            LogWarn($"第{row}行 id={id} 的 TextureName 为空（可能导致贴图不正确）");

                        if (string.IsNullOrEmpty(thumbnailName))
                            LogWarn($"第{row}行 id={id} 的 ThumbnailName 为空（可能导致缩略图不显示）");
                        else if (!thumbnailName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                            thumbnailName += ".png";

                        // 拼全路径
                        string fullObjPath = Path.Combine(MainDirectory, componentPath, objName);
                        string fullMtlPath = Path.Combine(MainDirectory, componentPath, mtlName);
                        string fullTexturePath = Path.Combine(MainDirectory, componentPath, textureName);

                        // ✅缩略图相对路径：thumbnail/ThumbnailName
                        string thumbRel = string.IsNullOrEmpty(thumbnailName)
                            ? ""
                            : Path.Combine(ThumbnailFolderName, thumbnailName).Replace("\\", "/");

                        // ★问题分支：OBJ 文件可能不存在（这里只告警，不阻断）
                        if (!File.Exists(fullObjPath))
                            LogWarn($"元数据检查：OBJ 不存在 id={id} path='{fullObjPath}'（EnsurePrefabLoaded 时会失败）");

                        // ★问题分支：MTL/贴图缺失（不阻断）
                        if (!string.IsNullOrEmpty(mtlName) && !File.Exists(fullMtlPath))
                            LogWarn($"元数据检查：MTL 不存在 id={id} path='{fullMtlPath}'（可能材质丢失）");

                        if (!string.IsNullOrEmpty(textureName) && !File.Exists(fullTexturePath))
                            LogWarn($"元数据检查：Texture 不存在 id={id} path='{fullTexturePath}'（可能贴图丢失）");

                        var stone = new StoneInfo
                        {
                            Id = id,
                            Name = Path.GetFileNameWithoutExtension(componentPath),
                            Description = "Description for " + componentPath,

                            Prefab = null, // ✅关键：延迟加载

                            ObjFullPath = fullObjPath,
                            MtlFullPath = fullMtlPath,
                            TextureFullPath = fullTexturePath,

                            ThumbnailRelativePath = thumbRel
                        };

                        stones.Add(stone);
                    }

                    // ★问题分支：查出来为空
                    if (stones.Count == 0)
                        LogWarn("QueryAllStoneMetas 查询结果为空：可能是表无数据/WHERE 条件不匹配/连接到错误数据库。");
                    else
                        LogInfo($"QueryAllStoneMetas 查询完成：{stones.Count} 条。");
                }
            }
        }
        catch (SqlException ex)
        {
            LogErr($"QueryAllStoneMetas SQL 异常：{ex.Number} {ex.Message}");
        }
        catch (Exception ex)
        {
            LogErr($"QueryAllStoneMetas 失败：{ex.Message}");
        }

        return stones;
    }

    /// <summary>
    /// 后台查询数据库并检查外部文件路径，避免进入归安页面时阻塞主线程。
    /// 回调始终由该协程在 Unity 主线程触发。
    /// </summary>
    public IEnumerator QueryAllStoneMetasAsync(
        Action<List<StoneInfo>> onDone,
        Action<Exception> onError = null)
    {
        Task<List<StoneInfo>> task = Task.Run(QueryAllStoneMetas);
        while (!task.IsCompleted)
            yield return null;

        if (task.IsFaulted)
        {
            Exception error = task.Exception?.GetBaseException() ?? new Exception("石件数据库查询失败");
            onError?.Invoke(error);
            onDone?.Invoke(new List<StoneInfo>());
            yield break;
        }

        if (task.IsCanceled)
        {
            var error = new OperationCanceledException("石件数据库查询已取消");
            onError?.Invoke(error);
            onDone?.Invoke(new List<StoneInfo>());
            yield break;
        }

        onDone?.Invoke(task.Result ?? new List<StoneInfo>());
    }

    /// <summary>
    /// ✅给列表用：返回缩略图 Sprite（缓存）
    /// </summary>
    public Sprite GetThumbnailSprite(StoneInfo stone)
    {
        // ★问题分支：入参无效
        if (stone == null)
        {
            LogWarn("GetThumbnailSprite 入参 stone 为 null。");
            return null;
        }

        if (string.IsNullOrEmpty(stone.Id))
        {
            LogWarn("GetThumbnailSprite 入参 stone.Id 为空。");
            return null;
        }

        // 先走缓存
        if (_thumbCache.TryGetValue(stone.Id, out var cached))
        {
            // ★问题分支：缓存命中但值为 null（可能之前加载失败写入了 null，或者 sprite 被销毁）
            if (cached == null)
            {
                LogWarn($"GetThumbnailSprite 缓存命中但 Sprite 为 null：id={stone.Id}（将尝试重新加载）");
            }
            else
            {
                return cached;
            }
        }

        // ★问题分支：相对路径为空
        if (string.IsNullOrEmpty(stone.ThumbnailRelativePath))
        {
            LogWarn($"GetThumbnailSprite ThumbnailRelativePath 为空：id={stone.Id}");
            return null;
        }

        // 计算全路径：基础路径 + 相对路径
        string fullPath = Path.Combine(MainDirectory, stone.ThumbnailRelativePath ?? "");

        // ★问题分支：文件不存在
        if (!File.Exists(fullPath))
        {
            LogWarn($"GetThumbnailSprite 缩略图文件不存在：id={stone.Id} path='{fullPath}'");
            return null;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(fullPath);

            // ★问题分支：读到空文件
            if (bytes == null || bytes.Length == 0)
            {
                LogWarn($"GetThumbnailSprite 缩略图文件为空：id={stone.Id} path='{fullPath}'");
                return null;
            }

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);

#if UNITY_2020_2_OR_NEWER
            bool ok = tex.LoadImage(bytes, markNonReadable: true);
#else
            bool ok = tex.LoadImage(bytes);
#endif

            // ★问题分支：LoadImage 失败
            if (!ok || tex.width <= 2 || tex.height <= 2)
            {
                LogWarn($"GetThumbnailSprite LoadImage 失败或纹理尺寸异常：id={stone.Id} size={tex.width}x{tex.height} path='{fullPath}'");
                return null;
            }

            var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);

            // ★问题分支：Sprite.Create 返回 null（极少见）
            if (sprite == null)
            {
                LogWarn($"GetThumbnailSprite Sprite.Create 返回 null：id={stone.Id} path='{fullPath}'");
                return null;
            }

            _thumbCache[stone.Id] = sprite;
            return sprite;
        }
        catch (Exception ex)
        {
            LogErr($"缩略图加载失败 id={stone.Id} path='{fullPath}'：{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 确保按需加载石件的 Prefab（OBJ）
    /// </summary>
    public GameObject EnsurePrefabLoaded(StoneInfo stone)
    {
        // ★问题分支：入参无效
        if (stone == null)
        {
            LogWarn("EnsurePrefabLoaded 入参 stone 为 null。");
            return null;
        }

        // 已经加载过直接返回
        if (stone.Prefab != null)
            return stone.Prefab;

        // ★问题分支：ObjFullPath 为空
        if (string.IsNullOrEmpty(stone.ObjFullPath))
        {
            LogErr($"ObjFullPath 为空，无法加载：stoneId={stone.Id} name={stone.Name}");
            return null;
        }

        // ★问题分支：OBJ 文件不存在
        if (!File.Exists(stone.ObjFullPath))
        {
            LogErr($"OBJ 文件不存在，无法加载：stoneId={stone.Id} name={stone.Name} path='{stone.ObjFullPath}'");
            return null;
        }

        // MTL/贴图缺失不一定致命，但会影响材质，先告警
        if (!string.IsNullOrEmpty(stone.MtlFullPath) && !File.Exists(stone.MtlFullPath))
            LogWarn($"MTL 不存在：stoneId={stone.Id} path='{stone.MtlFullPath}'（可能材质丢失）");

        if (!string.IsNullOrEmpty(stone.TextureFullPath) && !File.Exists(stone.TextureFullPath))
            LogWarn($"Texture 不存在：stoneId={stone.Id} path='{stone.TextureFullPath}'（可能贴图丢失）");

        try
        {
            // 直接复用主模型侧的公共 OBJ/MTL 加载方法，避免交互归安模块继续维护一份拷贝逻辑。
            GameObject go = ObjImportMini.LoadObjGeometry(stone.ObjFullPath);

            if (go == null)
            {
                LogErr($"ObjImportMini.LoadObjGeometry 返回 null：stoneId={stone.Id} name={stone.Name} obj='{stone.ObjFullPath}'");
                return null;
            }

            ObjImportMini.ApplyMtl(go, stone.MtlFullPath, Path.GetDirectoryName(stone.ObjFullPath));
            go.name = Path.GetFileNameWithoutExtension(stone.ObjFullPath);

            // ★问题分支：库节点创建失败
            var lib = GetOrCreateRuntimeLibraryRoot();
            if (lib == null)
            {
                LogErr($"RuntimeStoneLibrary 创建失败，无法收纳模板：stoneId={stone.Id} name={stone.Name}");
                // 仍然返回 go，但它会出现在场景根下（不理想）
                stone.Prefab = go;
                return go;
            }

            // ✅把“模板”塞进隐藏库，避免它本体出现在视野里
            go.transform.SetParent(lib, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            stone.Prefab = go;
            return go;
        }
        catch (Exception ex)
        {
            LogErr($"加载失败 stoneId={stone.Id} name={stone.Name}：{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 大模型异步加载入口：OBJ/MTL 文本解析与磁盘读取在后台线程执行，
    /// Unity Mesh/Material/Texture 对象在主线程分帧创建。
    /// </summary>
    public IEnumerator EnsurePrefabLoadedAsync(
        StoneInfo stone,
        Action<GameObject> onDone,
        Action<float, string> onProgress = null,
        Action<Exception> onError = null)
    {
        if (stone == null)
        {
            var error = new ArgumentNullException(nameof(stone));
            LogWarn("EnsurePrefabLoadedAsync 入参 stone 为 null。");
            onError?.Invoke(error);
            onDone?.Invoke(null);
            yield break;
        }

        if (stone.Prefab != null)
        {
            onProgress?.Invoke(1f, "石件已在缓存中");
            onDone?.Invoke(stone.Prefab);
            yield break;
        }

        if (string.IsNullOrWhiteSpace(stone.ObjFullPath) || !File.Exists(stone.ObjFullPath))
        {
            var error = new FileNotFoundException("OBJ 文件不存在", stone.ObjFullPath);
            LogErr($"OBJ 文件不存在，无法异步加载：stoneId={stone.Id} path='{stone.ObjFullPath}'");
            onError?.Invoke(error);
            onDone?.Invoke(null);
            yield break;
        }

        GameObject imported = null;
        Exception importError = null;

        yield return AsyncStoneObjImporter.Load(
            stone.ObjFullPath,
            stone.MtlFullPath,
            go => imported = go,
            ex => importError = ex,
            onProgress);

        if (importError != null || imported == null)
        {
            Exception error = importError ?? new Exception("异步 OBJ 导入器返回空对象");
            LogErr($"异步加载失败 stoneId={stone.Id} name={stone.Name}：{error.Message}");
            onError?.Invoke(error);
            onDone?.Invoke(null);
            yield break;
        }

        imported.name = Path.GetFileNameWithoutExtension(stone.ObjFullPath);
        Transform library = GetOrCreateRuntimeLibraryRoot();
        if (library != null)
        {
            imported.transform.SetParent(library, false);
            imported.transform.localPosition = Vector3.zero;
            imported.transform.localRotation = Quaternion.identity;
            imported.transform.localScale = Vector3.one;
        }

        stone.Prefab = imported;
        onProgress?.Invoke(1f, "石件加载完成");
        onDone?.Invoke(imported);
    }

   
}
