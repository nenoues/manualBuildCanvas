using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public partial class InteractionPlacementController
{
    private PagePlacementProgressStorage GetPageProgressStorage()
    {
        string root = string.IsNullOrWhiteSpace(pagePlacementRecordsRoot)
            ? @"E:\Stone_components\StonePlacementRecords"
            : Path.GetFullPath(pagePlacementRecordsRoot.Trim());

        if (_pageProgressStorage == null ||
            !string.Equals(_pageProgressStorageRoot, root, StringComparison.OrdinalIgnoreCase))
        {
            _pageProgressStorageRoot = root;
            _pageProgressStorage = new PagePlacementProgressStorage(root, pageProgressPrettyJson);
        }

        return _pageProgressStorage;
    }

    private int ResolveProgressPageIndex()
    {
        if (pageManager == null) pageManager = FindObjectOfType<UIPageManager>(true);
        if (pageManager != null && pageManager.pages != null)
        {
            for (int i = 0; i < pageManager.pages.Count; i++)
            {
                GameObject page = pageManager.pages[i];
                if (page == null) continue;
                if (transform == page.transform || transform.IsChildOf(page.transform))
                {
                    _resolvedProgressPageIndex = i;
                    return i;
                }
            }
        }

        List<PageProgressRootBinding> bindings = GetConfiguredPageProgressRoots();
        _resolvedProgressPageIndex = bindings.Count > 0 ? bindings[0].pageIndex : 0;
        return _resolvedProgressPageIndex;
    }

    private List<PageProgressRootBinding> GetConfiguredPageProgressRoots()
    {
        var result = new List<PageProgressRootBinding>();
        var seen = new HashSet<int>();
        if (pageProgressRoots == null) return result;

        for (int i = 0; i < pageProgressRoots.Count; i++)
        {
            PageProgressRootBinding binding = pageProgressRoots[i];
            if (binding == null || binding.pageIndex < 0 || !seen.Add(binding.pageIndex)) continue;
            result.Add(binding);
        }

        result.Sort((a, b) => a.pageIndex.CompareTo(b.pageIndex));
        return result;
    }

    private string ResolveProgressPageName(int pageIndex)
    {
        if (pageManager == null) pageManager = FindObjectOfType<UIPageManager>(true);
        if (pageManager != null && pageManager.pages != null &&
            pageIndex >= 0 && pageIndex < pageManager.pages.Count &&
            pageManager.pages[pageIndex] != null)
        {
            return pageManager.pages[pageIndex].name;
        }
        return gameObject.name;
    }

    private Transform GetPageProgressScanRoot(int pageIndex)
    {
        if (pageProgressRoots != null)
        {
            for (int i = 0; i < pageProgressRoots.Count; i++)
            {
                PageProgressRootBinding binding = pageProgressRoots[i];
                if (binding != null && binding.pageIndex == pageIndex)
                    return binding.scanRoot;
            }
        }
        return null;
    }

    private Transform GetPageProgressScanRoot()
    {
        return GetPageProgressScanRoot(ResolveProgressPageIndex());
    }

    private bool TryBuildPageSnapshot(
        string remark,
        string saveType,
        out PagePlacementSnapshot snapshot,
        out List<PlacementItemData> records,
        out Dictionary<string, GameObject> recognized,
        out string error)
    {
        return TryBuildPageSnapshot(
            ResolveProgressPageIndex(),
            remark,
            saveType,
            out snapshot,
            out records,
            out recognized,
            out error);
    }

    private bool TryBuildPageSnapshot(
        int pageIndex,
        string remark,
        string saveType,
        out PagePlacementSnapshot snapshot,
        out List<PlacementItemData> records,
        out Dictionary<string, GameObject> recognized,
        out string error)
    {
        snapshot = null;
        records = new List<PlacementItemData>();
        recognized = new Dictionary<string, GameObject>();
        error = null;

        Transform root = GetPageProgressScanRoot(pageIndex);
        if (root == null)
        {
            error = "页面" + pageIndex + "未配置归安扫描根节点.";
            return false;
        }
        bool hasUnconfirmedPreview = _previewInstance != null &&
                                     _previewInstance.GetComponent<PagePlacementItemMarker>() == null;
        if (hasUnconfirmedPreview || _stoneLoadInProgress)
        {
            error = "检测到正在操作或加载的石件,暂不能保存归安进度.";
            return false;
        }

        PagePlacementProgressStorage storage = GetPageProgressStorage();
        string timestamp = storage.CreateTimestamp(pageIndex);
        snapshot = new PagePlacementSnapshot
        {
            pageIndex = pageIndex,
            pageName = ResolveProgressPageName(pageIndex),
            rootName = root.name,
            rootHierarchyPath = GetHierarchyPath(root),
            versionTimestamp = timestamp,
            savedAtUnixMs = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
            remark = string.IsNullOrWhiteSpace(remark)
                ? "自动保存进度"
                : remark.Trim(),
            saveType = string.IsNullOrWhiteSpace(saveType) ? "Auto" : saveType
        };

        bool isInteractionPage = pageIndex == ResolveProgressPageIndex();
        var stack = new Stack<Transform>();
        foreach (Transform child in root) stack.Push(child);

        while (stack.Count > 0)
        {
            Transform candidate = stack.Pop();
            if (candidate == null) continue;

            bool hasPlacementMarker = candidate.GetComponent<PagePlacementItemMarker>() != null;
            bool isRuntimeRecorded = isInteractionPage && IsRuntimeRecordedPageItem(candidate.gameObject);
            if ((hasPlacementMarker || isRuntimeRecorded) &&
                TryResolvePageStone(candidate.gameObject, out StoneInfo stone, out string modelName))
            {
                PagePlacementItemMarker marker = GetOrAddPageMarker(candidate.gameObject);
                string guid = string.IsNullOrWhiteSpace(marker.guid)
                    ? Guid.NewGuid().ToString("N")
                    : marker.guid;
                string runtimeId = string.IsNullOrWhiteSpace(marker.runtimeId)
                    ? "Placed_" + guid
                    : marker.runtimeId;
                marker.Bind(guid, runtimeId, stone.Id, modelName);

                snapshot.items.Add(new PagePlacementItemData
                {
                    guid = guid,
                    stoneId = stone.Id,
                    modelFileName = modelName,
                    objectName = candidate.name,
                    parentRelativePath = GetRelativePath(root, candidate.parent),
                    localPosition = candidate.localPosition,
                    localRotationEuler = candidate.localEulerAngles,
                    localScale = candidate.localScale,
                    activeSelf = candidate.gameObject.activeSelf
                });

                var record = new PlacementItemData
                {
                    guid = guid,
                    stoneId = stone.Id,
                    stoneName = modelName,
                    modelFileName = modelName,
                    worldPosition = candidate.position,
                    worldRotationEuler = candidate.rotation.eulerAngles,
                    id = runtimeId,
                    localPosition = candidate.localPosition,
                    localRotationEuler = candidate.localEulerAngles,
                    localScale = candidate.localScale
                };
                records.Add(record);
                recognized[runtimeId] = candidate.gameObject;
                continue;
            }

            foreach (Transform child in candidate) stack.Push(child);
        }

        snapshot.hasRecords = records.Count > 0;
        return true;
    }

    private bool IsRuntimeRecordedPageItem(GameObject item)
    {
        if (item == null) return false;
        foreach (KeyValuePair<string, GameObject> pair in spawnedById)
        {
            if (pair.Value != item) continue;
            return FindPlacementRecord(pair.Key) != null;
        }
        return false;
    }

    private void RegisterPagePlacedItem(
        GameObject item,
        StoneInfo stone,
        string guid,
        string runtimeId)
    {
        if (item == null || stone == null) return;
        Transform root = GetPageProgressScanRoot();
        if (root != null && item.transform.parent != root && !item.transform.IsChildOf(root))
            item.transform.SetParent(root, true);

        string modelName = GetPageStoneModelName(stone);
        GetOrAddPageMarker(item).Bind(guid, runtimeId, stone.Id, modelName);
    }

    private static void DetachPageItemBeforeDestroy(GameObject item)
    {
        if (item == null) return;
        item.SetActive(false);
        item.transform.SetParent(null, true);
        Destroy(item);
    }

    private IEnumerator RestorePageVersionCoroutine(int pageIndex, string timestamp)
    {
        if (_pageProgressIoBusy) yield break;
        _pageProgressIoBusy = true;

        Transform root = GetPageProgressScanRoot(pageIndex);
        PagePlacementProgressStorage storage = GetPageProgressStorage();
        if (root == null)
        {
            SetStatusBase("页面" + pageIndex + "未配置归安扫描根节点.");
            _pageProgressIoBusy = false;
            yield break;
        }

        if (string.IsNullOrWhiteSpace(timestamp))
        {
            List<PagePlacementVersionInfo> versions = storage.GetVersions(pageIndex);
            if (versions.Count > 0) timestamp = versions[0].timestamp;
        }

        if (!storage.TryLoad(pageIndex, timestamp, out PagePlacementSnapshot snapshot))
        {
            SetStatusBase("未找到可恢复的页面归安版本.");
            _pageProgressIoBusy = false;
            yield break;
        }

        while (_metadataLoadCoroutine != null)
            yield return null;

        RemovePageSavedObjects(root);
        yield return null;

        bool isInteractionPage = pageIndex == ResolveProgressPageIndex();
        if (isInteractionPage) spawnedById.Clear();
        var restoredRecords = new List<PlacementItemData>();
        List<PlacementItemData> savedRecords = storage.LoadRecords(pageIndex, snapshot.versionTimestamp);
        var recordsByGuid = new Dictionary<string, PlacementItemData>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < savedRecords.Count; i++)
        {
            PlacementItemData record = savedRecords[i];
            if (record != null && !string.IsNullOrWhiteSpace(record.guid))
                recordsByGuid[record.guid] = record;
        }

        int restored = 0;
        if (snapshot.items != null)
        {
            for (int i = 0; i < snapshot.items.Count; i++)
            {
                PagePlacementItemData data = snapshot.items[i];
                if (data == null || !TryResolvePageStone(data, out StoneInfo stone)) continue;

                if (stone.Prefab == null)
                {
                    StoneLoader loader = GetStoneLoader();
                    GameObject loaded = null;
                    Exception loadError = null;
                    if (loader != null)
                    {
                        yield return loader.EnsurePrefabLoadedAsync(
                            stone,
                            value => loaded = value,
                            (progress, stage) =>
                            {
                                int percent = Mathf.RoundToInt(Mathf.Clamp01(progress) * 100f);
                                SetStatusBase("恢复版本:" + stage + ",进度:百分之" + percent);
                            },
                            ex => loadError = ex);
                    }
                    if (loadError != null || loaded == null) continue;
                }

                Transform parent = FindRelative(root, data.parentRelativePath);
                if (parent == null) parent = root;
                GameObject item = Instantiate(stone.Prefab, parent);
                item.name = string.IsNullOrWhiteSpace(data.objectName)
                    ? data.modelFileName
                    : data.objectName;
                item.transform.localPosition = data.localPosition;
                item.transform.localRotation = Quaternion.Euler(data.localRotationEuler);
                item.transform.localScale = data.localScale == Vector3.zero
                    ? Vector3.one
                    : data.localScale;
                item.SetActive(data.activeSelf);

                string guid = string.IsNullOrWhiteSpace(data.guid)
                    ? Guid.NewGuid().ToString("N")
                    : data.guid;
                string runtimeId = recordsByGuid.TryGetValue(guid, out PlacementItemData saved) &&
                                   !string.IsNullOrWhiteSpace(saved.id)
                    ? saved.id
                    : "Placed_" + guid;
                string modelName = GetPageStoneModelName(stone);
                GetOrAddPageMarker(item).Bind(guid, runtimeId, stone.Id, modelName);

                ApplyLayerRecursive(item.transform, LayerMask.NameToLayer(stoneLayerName));
                EnsureStoneMeshColliders(item);
                if (isInteractionPage) spawnedById[runtimeId] = item;
                restoredRecords.Add(new PlacementItemData
                {
                    guid = guid,
                    stoneId = stone.Id,
                    stoneName = modelName,
                    modelFileName = modelName,
                    worldPosition = item.transform.position,
                    worldRotationEuler = item.transform.rotation.eulerAngles,
                    id = runtimeId,
                    localPosition = item.transform.localPosition,
                    localRotationEuler = item.transform.localEulerAngles,
                    localScale = item.transform.localScale
                });
                restored++;
                yield return null;
            }
        }

        _activeProgressVersionByPage[pageIndex] = snapshot.versionTimestamp;
        _activeProgressRemarkByPage[pageIndex] = snapshot.remark ?? "";
        if (isInteractionPage)
        {
            _logService?.SetPlacedItemsFromSnapshot(restoredRecords);
            _pickedUndoStack.Clear();
            _progressResumedExplicitly = true;
            ClearOverwriteGuard();
            _activeProgressVersionTimestamp = snapshot.versionTimestamp;
            _activeProgressRemark = snapshot.remark ?? "";
            _stoneChooseArmed = false;
            _hasSelectedPoint = false;
            _currentStone = null;
            ClearRepeatUseConfirm();
            SetState(PlacementState.Placed);
            BuildStoneList();
            UpdateUI();
        }
        DestroyProgressVersionListPanel();
        SetStatusBase("已恢复页面" + pageIndex + "归安进度,石件数量:" + restored +
                      ",备注:" + (snapshot.remark ?? ""));
        _pageProgressIoBusy = false;
    }

    private void RemovePageSavedObjects(Transform root)
    {
        var remove = new List<GameObject>();
        var stack = new Stack<Transform>();
        foreach (Transform child in root) stack.Push(child);
        while (stack.Count > 0)
        {
            Transform candidate = stack.Pop();
            if (candidate == null) continue;
            if (candidate == _previewInstance) continue;
            // 只清理由归安记录系统创建/恢复并带有标记的对象.
            // 扫描层级中原本存在的主模型或其他石件,即使名称能匹配数据库也绝不删除.
            if (candidate.GetComponent<PagePlacementItemMarker>() != null)
            {
                remove.Add(candidate.gameObject);
                continue;
            }
            foreach (Transform child in candidate) stack.Push(child);
        }
        for (int i = 0; i < remove.Count; i++)
            if (remove[i] != null) Destroy(remove[i]);
    }

    private bool TryResolvePageStone(GameObject item, out StoneInfo stone, out string modelName)
    {
        stone = null;
        modelName = "";
        if (item == null || Stones == null) return false;

        PagePlacementItemMarker marker = item.GetComponent<PagePlacementItemMarker>();
        if (marker != null && !string.IsNullOrWhiteSpace(marker.stoneId))
            stone = Stones.Find(value => value != null && value.Id == marker.stoneId);

        if (stone == null)
        {
            foreach (KeyValuePair<string, GameObject> pair in spawnedById)
            {
                if (pair.Value != item) continue;
                PlacementItemData record = FindPlacementRecord(pair.Key);
                if (record != null)
                    stone = Stones.Find(value => value != null && value.Id == record.stoneId);
                break;
            }
        }

        string normalized = marker != null && !string.IsNullOrWhiteSpace(marker.modelFileName)
            ? NormalizePageModelName(marker.modelFileName)
            : NormalizePageModelName(item.name);
        if (stone == null)
        {
            stone = Stones.Find(value => value != null &&
                string.Equals(GetPageStoneModelName(value), normalized, StringComparison.OrdinalIgnoreCase));
        }

        if (stone == null) return false;
        modelName = GetPageStoneModelName(stone);
        return true;
    }

    private bool TryResolvePageStone(PagePlacementItemData data, out StoneInfo stone)
    {
        stone = null;
        if (data == null || Stones == null) return false;
        if (!string.IsNullOrWhiteSpace(data.stoneId))
            stone = Stones.Find(value => value != null && value.Id == data.stoneId);
        if (stone != null) return true;

        string modelName = NormalizePageModelName(
            !string.IsNullOrWhiteSpace(data.modelFileName) ? data.modelFileName : data.objectName);
        stone = Stones.Find(value => value != null &&
            string.Equals(GetPageStoneModelName(value), modelName, StringComparison.OrdinalIgnoreCase));
        return stone != null;
    }

    private PlacementItemData FindPlacementRecord(string runtimeId)
    {
        if (_logService == null || _logService.PlacedItems == null) return null;
        for (int i = 0; i < _logService.PlacedItems.Count; i++)
        {
            PlacementItemData item = _logService.PlacedItems[i];
            if (item != null && item.id == runtimeId) return item;
        }
        return null;
    }

    private string GetPageStoneModelName(StoneInfo stone)
    {
        if (stone == null) return "";
        if (!string.IsNullOrWhiteSpace(stone.Name)) return NormalizePageModelName(stone.Name);
        if (!string.IsNullOrWhiteSpace(stone.ObjFullPath))
            return NormalizePageModelName(Path.GetFileNameWithoutExtension(stone.ObjFullPath));
        return NormalizePageModelName(stone.Id);
    }

    private static string NormalizePageModelName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        string result = value.Trim();
        if (result.EndsWith("(Clone)", StringComparison.OrdinalIgnoreCase))
            result = result.Substring(0, result.Length - "(Clone)".Length).Trim();
        if (result.EndsWith("_placing", StringComparison.OrdinalIgnoreCase))
            result = result.Substring(0, result.Length - "_placing".Length).Trim();
        return Path.GetFileNameWithoutExtension(result);
    }

    private static PagePlacementItemMarker GetOrAddPageMarker(GameObject item)
    {
        PagePlacementItemMarker marker = item.GetComponent<PagePlacementItemMarker>();
        return marker != null ? marker : item.AddComponent<PagePlacementItemMarker>();
    }

    private static string GetHierarchyPath(Transform item)
    {
        if (item == null) return "";
        var names = new Stack<string>();
        Transform current = item;
        while (current != null)
        {
            names.Push(current.name);
            current = current.parent;
        }
        return string.Join("/", names.ToArray());
    }

    private static string GetRelativePath(Transform root, Transform item)
    {
        if (root == null || item == null || item == root) return "";
        var names = new Stack<string>();
        Transform current = item;
        while (current != null && current != root)
        {
            names.Push(current.name);
            current = current.parent;
        }
        return current == root ? string.Join("/", names.ToArray()) : "";
    }

    private static Transform FindRelative(Transform root, string relativePath)
    {
        if (root == null || string.IsNullOrWhiteSpace(relativePath)) return root;
        Transform current = root;
        string[] parts = relativePath.Split('/');
        for (int i = 0; i < parts.Length; i++)
        {
            current = current.Find(parts[i]);
            if (current == null) return null;
        }
        return current;
    }
}
