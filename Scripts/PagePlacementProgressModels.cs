using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class PageProgressRootBinding
{
    [Tooltip("对应页面管理器中页面列表的页面序号.")]
    public int pageIndex;

    [Tooltip("该页面保存扫描与恢复实例化所使用的层级根节点.")]
    public Transform scanRoot;
}

[Serializable]
public class PagePlacementItemData
{
    public string guid;
    public string stoneId;
    public string modelFileName;
    public string objectName;
    public string parentRelativePath;
    public Vector3 localPosition;
    public Vector3 localRotationEuler;
    public Vector3 localScale;
    public bool activeSelf;
}

[Serializable]
public class PagePlacementSnapshot
{
    public int formatVersion = 2;
    public int pageIndex;
    public string pageName;
    public string rootName;
    public string rootHierarchyPath;
    public string versionTimestamp;
    public long savedAtUnixMs;
    public string remark;
    public string saveType;
    public bool hasRecords;
    public List<PagePlacementItemData> items = new List<PagePlacementItemData>();
}

[Serializable]
public class PagePlacementVersionInfo
{
    public int pageIndex;
    public string pageName;
    public string timestamp;
    public string versionFolderName;
    public string versionFolderPath;
    public string snapshotPath;
    public string recordsPath;
    public string remark;
    public string saveType;
    public long savedAtUnixMs;
}
