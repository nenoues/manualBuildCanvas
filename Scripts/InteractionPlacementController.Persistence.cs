using System;
using System.Collections.Generic;
using UnityEngine;

public partial class InteractionPlacementController
{
    private void SaveSnapshotNow(string status, PlacementItemData newRecord = null)
    {
        if (_pageProgressIoBusy)
        {
            SetStatusBase("页面归安进度正在处理中,请稍候.");
            return;
        }

        string remark = string.IsNullOrWhiteSpace(_activeProgressRemark)
            ? "自动保存进度"
            : _activeProgressRemark;
        if (!TryBuildPageSnapshot(
                remark,
                "Auto",
                out PagePlacementSnapshot snapshot,
                out List<PlacementItemData> records,
                out Dictionary<string, GameObject> recognized,
                out string error))
        {
            SetStatusBase(string.IsNullOrWhiteSpace(error) ? "页面归安进度保存失败." : error);
            return;
        }

        PagePlacementVersionInfo info;
        try
        {
            info = GetPageProgressStorage().Save(snapshot, records);
        }
        catch (Exception ex)
        {
            Debug.LogError("[页面归安进度]自动保存失败,异常信息:" + ex);
            SetStatusBase("页面归安进度保存失败:" + ex.Message);
            return;
        }
        _activeProgressVersionTimestamp = info.timestamp;
        _activeProgressRemark = info.remark;
        _activeProgressVersionByPage[info.pageIndex] = info.timestamp;
        _activeProgressRemarkByPage[info.pageIndex] = info.remark;
        SyncPageProgressRuntimeState(records, recognized);
        SetStatusBase(status + "版本:" + FormatProgressTimestampForDisplay(info.timestamp));
        RefreshProgressVersionListPanelIfOpen();
    }

    private void SaveManualSnapshotWithRemark(int pageIndex, string remark)
    {
        if (_pageProgressIoBusy)
        {
            SetStatusBase("页面归安进度正在处理中,请稍候.");
            return;
        }

        string normalizedRemark = string.IsNullOrWhiteSpace(remark)
            ? "手动保存 " + DateTime.Now.ToString("yyyyMMdd_HHmmss")
            : remark.Trim();
        if (!TryBuildPageSnapshot(
                pageIndex,
                normalizedRemark,
                "Manual",
                out PagePlacementSnapshot snapshot,
                out List<PlacementItemData> records,
                out Dictionary<string, GameObject> recognized,
                out string error))
        {
            SetStatusBase(string.IsNullOrWhiteSpace(error) ? "页面归安进度保存失败." : error);
            return;
        }

        PagePlacementVersionInfo info;
        try
        {
            info = GetPageProgressStorage().Save(snapshot, records);
        }
        catch (Exception ex)
        {
            Debug.LogError("[页面归安进度]手动保存失败,异常信息:" + ex);
            SetStatusBase("页面归安进度保存失败:" + ex.Message);
            return;
        }
        _activeProgressVersionByPage[pageIndex] = info.timestamp;
        _activeProgressRemarkByPage[pageIndex] = info.remark;
        if (pageIndex == ResolveProgressPageIndex())
        {
            _activeProgressVersionTimestamp = info.timestamp;
            _activeProgressRemark = info.remark;
            SyncPageProgressRuntimeState(records, recognized);
        }
        DestroySaveRemarkPanel();
        SetStatusBase("页面" + pageIndex + "归安进度已保存,版本:" + FormatProgressTimestampForDisplay(info.timestamp) + ",备注:" + info.remark);
        RefreshProgressVersionListPanelIfOpen();
    }

    private void LoadSnapshotNow(string versionTimestamp = null)
    {
        LoadSnapshotNow(ResolveProgressPageIndex(), versionTimestamp);
    }

    private void LoadSnapshotNow(int pageIndex, string versionTimestamp)
    {
        if (_pageProgressIoBusy)
        {
            SetStatusBase("页面归安进度正在处理中,请稍候.");
            return;
        }

        if (pageIndex == ResolveProgressPageIndex()) SetPlacedVisibility(true);
        StartCoroutine(RestorePageVersionCoroutine(pageIndex, versionTimestamp));
    }

    private void SyncPageProgressRuntimeState(
        List<PlacementItemData> records,
        Dictionary<string, GameObject> recognized)
    {
        spawnedById.Clear();
        if (recognized != null)
        {
            foreach (KeyValuePair<string, GameObject> pair in recognized)
            {
                if (pair.Value != null) spawnedById[pair.Key] = pair.Value;
            }
        }
        BuildStoneList();
        UpdateUI();
    }
}
