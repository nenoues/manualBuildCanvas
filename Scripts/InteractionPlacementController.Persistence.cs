using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

public partial class InteractionPlacementController
{
    private void SaveSnapshotNow(string status, PlacementItemData newRecord = null)
    {
        if (_persistence == null || _logService == null)
        {
            SetStatusBase(status + " (缺少持久化或日志组件).");
            return;
        }

        string oldTimestamp = _activeProgressVersionTimestamp;
        string remark = string.IsNullOrWhiteSpace(_activeProgressRemark)
            ? "自动保存进度"
            : _activeProgressRemark;

        string newTimestamp = _persistence.CreateVersionTimestamp();

        if (newRecord != null)
        {
            string recordTimestamp = string.IsNullOrWhiteSpace(oldTimestamp) ? newTimestamp : oldTimestamp;
            _persistence.SaveRecord(newRecord, recordTimestamp);
        }

        var snapshot = BuildCurrentSnapshot(newTimestamp, remark);

        var info = _persistence.SaveSnapshotVersion(
            snapshot,
            newTimestamp,
            remark,
            sourceRecordsTimestamp: oldTimestamp,
            replaceTimestamp: oldTimestamp,
            removeReplacedVersion: !string.IsNullOrWhiteSpace(oldTimestamp));

        _activeProgressVersionTimestamp = info.timestamp;
        _activeProgressRemark = info.remark;

        SetStatusBase(status);
        RefreshProgressVersionListPanelIfOpen();
    }

    private PlacementSnapshot BuildCurrentSnapshot(string timestamp, string remark)
    {
        return new PlacementSnapshot
        {
            remark = remark ?? "",
            versionTimestamp = timestamp ?? "",
            savedAtUnixMs = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
            baseRootPosition = _baseRootPos,
            baseRootRotationEuler = _baseRootRot.eulerAngles,
            baseRootScale = _baseRootScale,
            items = new List<PlacementItemData>(_logService.PlacedItems)
        };
    }

    private void SaveManualSnapshotWithRemark(string remark)
    {
        if (_persistence == null || _logService == null)
        {
            SetStatusBase("归安进程保存失败(缺少持久化或日志组件).");
            return;
        }

        remark = string.IsNullOrWhiteSpace(remark)
            ? $"手动保存 {DateTime.Now:yyyyMMdd_HHmmss}"
            : remark.Trim();

        string timestamp = _persistence.CreateVersionTimestamp();
        var snapshot = BuildCurrentSnapshot(timestamp, remark);

        var info = _persistence.SaveSnapshotVersion(
            snapshot,
            timestamp,
            remark,
            sourceRecordsTimestamp: _activeProgressVersionTimestamp,
            replaceTimestamp: null,
            removeReplacedVersion: false);

        _activeProgressVersionTimestamp = info.timestamp;
        _activeProgressRemark = info.remark;

        DestroySaveRemarkPanel();
        SetStatusBase($"归安进程已保存:{info.snapshotFileName},备注:{info.remark}");
        RefreshProgressVersionListPanelIfOpen();
    }

    private void LoadSnapshotNow(string versionTimestamp = null)
    {

        SetPlacedVisibility(true); // ✅点击“恢复归安进程”后强制显示已归安件

        if (_persistence == null)
        {
            SetStatusBase("缺少 PlacementPersistenceService.");
            return;
        }

        if (!_persistence.TryLoadSnapshotVersion(versionTimestamp, out var snapshot, out var versionInfo))
        {
            SetStatusBase("未找到可恢复的归安进度.");
            return;
        }


        _progressResumedExplicitly = true;
        ClearOverwriteGuard();
        ApplyBaseFrameFromSnapshot(snapshot);

        foreach (var kv in spawnedById)
            if (kv.Value != null) Destroy(kv.Value);
        spawnedById.Clear();

        if (snapshot.items != null)
        {
            foreach (var data in snapshot.items)
            {
                var stone = Stones.Find(s => s != null && s.Id == data.stoneId);
                if (stone == null)
                {
                    Debug.LogWarning($"[LoadSnapshot] 找不到 stoneId={data.stoneId} 的 StoneInfo,跳过.");
                    continue;
                }

                if (stone.Prefab == null)
                {
                    var loader = GetStoneLoader();
                    if (loader == null || loader.EnsurePrefabLoaded(stone) == null)
                    {
                        Debug.LogWarning($"[LoadSnapshot] stoneId={data.stoneId} Prefab为空且加载失败,跳过.");
                        continue;
                    }
                }


                Transform parent = keepPlacedUnderModelRoot && modelRootObject != null ? modelRootObject : null;
                var go = Instantiate(stone.Prefab, parent);
                go.name = data.id;

                if (parent != null)
                {
                    go.transform.localPosition = data.localPosition;
                    go.transform.localRotation = Quaternion.Euler(data.localRotationEuler);
                }
                else
                {
                    go.transform.position = data.worldPosition;
                    go.transform.rotation = Quaternion.Euler(data.worldRotationEuler);
                }

                ApplyLayerRecursive(go.transform, LayerMask.NameToLayer(stoneLayerName));
                EnsureStoneMeshColliders(go);
                go.SetActive(_placedVisible);

                spawnedById[data.id] = go;
            }
        }

        _logService?.SetPlacedItemsFromSnapshot(snapshot.items);

        _stoneChooseArmed = false;
        _hasSelectedPoint = false;
        _currentStone = null;
        ClearRepeatUseConfirm();
        _activeProgressVersionTimestamp = versionInfo != null ? versionInfo.timestamp : snapshot.versionTimestamp;
        _activeProgressRemark = snapshot.remark ?? "";

        SetState(PlacementState.Placed);
        BuildStoneList();
        UpdateUI();
        DestroyProgressVersionListPanel();
        SetStatusBase($"已恢复归安进程:{versionInfo?.snapshotFileName ?? snapshot.versionTimestamp}.件数={snapshot.items?.Count ?? 0},备注:{_activeProgressRemark}");
    }

}
