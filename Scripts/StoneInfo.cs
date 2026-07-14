using UnityEngine;

[System.Serializable]
public class StoneInfo
{
    public string Id;               // 石件编号（001）
    public string Name;             // 显示名称
    [TextArea]
    public string Description;      // 描述
    public GameObject Prefab;       // 石件预制体
    // ——新增：延迟加载所需路径（运行时填充）——
    [HideInInspector] public string ObjFullPath;
    [HideInInspector] public string MtlFullPath;
    [HideInInspector] public string TextureFullPath;

    // ✅新增：缩略图相对路径，例如 "thumbnail/1001.png"
    [HideInInspector] public string ThumbnailRelativePath;
}
