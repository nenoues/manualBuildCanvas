using UnityEngine;
using System;
using System.Collections.Generic;

[Serializable]
public class PlacementItemData
{
    public string guid;                    // 唯一标识
    public int recordId;

    public string stoneId;
    public string stoneName;
    public string modelFileName;

    // 这是"外层真实世界(Base World)"坐标:不会被 ModelContainer 视角旋转影响
    public Vector3 worldPosition;
    public Vector3 worldRotationEuler;

    // 用于稳定复原(相对主模型 local)
    public string id;
    public Vector3 localPosition;
    public Vector3 localRotationEuler;
    public Vector3 localScale;
}

[Serializable]
public class PlacementSnapshot
{
    public string remark;
    public string versionTimestamp;
    public long savedAtUnixMs;

    // Base World 基准:记录"真实世界中 modelRootObject 的姿态"
    public Vector3 baseRootPosition;
    public Vector3 baseRootRotationEuler;
    public Vector3 baseRootScale;

    public List<PlacementItemData> items = new();
}
