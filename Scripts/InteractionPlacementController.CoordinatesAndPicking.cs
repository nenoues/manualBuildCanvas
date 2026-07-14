using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

public partial class InteractionPlacementController
{
    // =========================
    private void CaptureBaseFrameOnce()
    {
        if (_hasBaseFrame) return;
        if (modelRootObject == null) return;

        _hasBaseFrame = true;
        _baseRootPos = modelRootObject.position;
        _baseRootRot = modelRootObject.rotation;
        _baseRootScale = modelRootObject.lossyScale;
        _baseLocalToWorld = Matrix4x4.TRS(_baseRootPos, _baseRootRot, _baseRootScale);
    }

    private void ApplyBaseFrameFromSnapshot(PlacementSnapshot snapshot)
    {
        if (snapshot == null) return;

        _hasBaseFrame = true;
        _baseRootPos = snapshot.baseRootPosition;
        _baseRootRot = Quaternion.Euler(snapshot.baseRootRotationEuler);
        _baseRootScale = snapshot.baseRootScale == Vector3.zero ? Vector3.one : snapshot.baseRootScale;
        _baseLocalToWorld = Matrix4x4.TRS(_baseRootPos, _baseRootRot, _baseRootScale);
    }

    private Vector3 BaseWorldFromLocal(Vector3 localPos)
    {
        if (!_hasBaseFrame) CaptureBaseFrameOnce();
        return _baseLocalToWorld.MultiplyPoint3x4(localPos);
    }

    private Quaternion BaseWorldRotFromLocal(Quaternion localRot)
    {
        if (!_hasBaseFrame) CaptureBaseFrameOnce();
        return _baseRootRot * localRot;
    }

    // =========================
    // 底栏显示
    // =========================
    private void UpdateBottomBar()
    {
        if ((txtCoord == null && txtRotation == null) || modelRootObject == null) return;

        Transform target = _previewInstance != null ? _previewInstance.transform : placementLocationMarker;
        if (target == null) return;

        Vector3 localPos = (target.parent == modelRootObject)
            ? target.localPosition
            : modelRootObject.InverseTransformPoint(target.position);

        Quaternion localRotQ = (target.parent == modelRootObject)
            ? target.localRotation
            : (Quaternion.Inverse(modelRootObject.rotation) * target.rotation);

        Vector3 worldPos = BaseWorldFromLocal(localPos);
        Vector3 worldEuler = BaseWorldRotFromLocal(localRotQ).eulerAngles;

        if (txtCoord != null) txtCoord.text = $"坐标(world): {worldPos.x:F3}, {worldPos.y:F3}, {worldPos.z:F3}";
        if (txtRotation != null) txtRotation.text = $"旋转(world): {worldEuler.x:F1}, {worldEuler.y:F1}, {worldEuler.z:F1}";
    }

    // =========================
    // 位置选择
    // =========================
    private void TryPickPosition(Vector2 screenPos)
    {
        if (!TryGetRayFromModelView(screenPos, out var ray)) return;

        RaycastHit bestHit = default;
        bool found = false;

        var hits = Physics.RaycastAll(ray, 100000f, modelRaycastMask, QueryTriggerInteraction.Ignore);
        if (hits != null && hits.Length > 0)
        {
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (IsIgnoredRaycastHit(h.transform)) continue;

                bestHit = h;
                found = true;
                break;
            }
        }

        if (found)
        {
            if (modelRootObject == null)
            {
                SetStatusBase("modelRootObject 未设置.");
                return;
            }

            _hasSelectedPoint = true;
            _selectedPointLocal = modelRootObject.InverseTransformPoint(bestHit.point);

            if (placementLocationMarker != null)
                placementLocationMarker.position = bestHit.point;

            _stoneChooseArmed = false;
            SetState(PlacementState.Idle);
            SetStatusBase("位置已选择. 请点击[石件选择](Step2).");
        }
        else
        {
            SetStatusBase("未命中主模型. 请检查 Collider / Layer / RaycastMask.");
        }
    }

    private bool IsScreenPosInModelView(Vector2 screenPos)
    {
        if (modelCamera == null) return false;

        if (modelDisplayRect != null)
        {
            Camera eventCam = null;
            if (rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
            {
                eventCam = rootCanvas.worldCamera;
                if (eventCam == null) eventCam = Camera.main;
            }
            return RectTransformUtility.RectangleContainsScreenPoint(modelDisplayRect, screenPos, eventCam);
        }

        return modelCamera.pixelRect.Contains(screenPos);
    }

    private bool TryGetRayFromModelView(Vector2 screenPos, out Ray ray)
    {
        ray = default;
        if (modelCamera == null) return false;

        if (modelDisplayRect != null)
            return TryGetRayFromModelDisplay(screenPos, out ray);

        Rect pr = modelCamera.pixelRect;
        if (!pr.Contains(screenPos)) return false;

        ray = modelCamera.ScreenPointToRay(screenPos);
        return true;
    }

    private bool TryGetRayFromModelDisplay(Vector2 screenPos, out Ray ray)
    {
        ray = default;
        if (modelDisplayRect == null || modelCamera == null) return false;

        Camera eventCam = null;
        if (rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
        {
            eventCam = rootCanvas.worldCamera;
            if (eventCam == null) eventCam = Camera.main;
        }

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(modelDisplayRect, screenPos, eventCam, out var local))
            return false;

        var rect = modelDisplayRect.rect;
        float u = (local.x - rect.xMin) / rect.width;
        float v = (local.y - rect.yMin) / rect.height;
        if (u < 0f || u > 1f || v < 0f || v > 1f) return false;

        ray = modelCamera.ViewportPointToRay(new Vector3(u, v, 0f));
        return true;
    }

    // 选点时忽略预览/已归安石件（避免被挡住）
    private bool IsIgnoredRaycastHit(Transform hitTransform)
    {
        if (hitTransform == null) return false;

        if (_previewInstance != null && hitTransform.IsChildOf(_previewInstance.transform))
            return true;

        foreach (var kv in spawnedById)
        {
            var go = kv.Value;
            if (go != null && hitTransform.IsChildOf(go.transform))
                return true;
        }

        return false;
    }
    // =========================
    // 点选撤销：命中已归安石件
    // =========================
    private void TryPickPlacedStone(Vector2 screenPos)
    {
        if (_logService == null)
        {
            SetStatusBase("缺少 PlacementLogService,无法点选撤销.");
            _pickPlacedToUndoMode = false;
            return;
        }

        if (!TryGetRayFromModelView(screenPos, out var ray)) return;

        var hits = Physics.RaycastAll(ray, 100000f, modelRaycastMask, QueryTriggerInteraction.Ignore);
        if (hits == null || hits.Length == 0)
        {
            SetStatusBase("未命中任何已归安石件.");
            return;
        }

        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        for (int i = 0; i < hits.Length; i++)
        {
            var h = hits[i];

            // 不要选到预览件
            if (_previewInstance != null && h.transform.IsChildOf(_previewInstance.transform))
                continue;

            if (TryGetPlacedIdFromHit(h.transform, out var placedId))
            {
                UndoPickedPlacedById(placedId);
                return;
            }
        }

        SetStatusBase("未命中任何已归安石件.");
    }

    private bool TryGetPlacedIdFromHit(Transform hitT, out string placedId)
    {
        placedId = null;
        if (hitT == null) return false;

        foreach (var kv in spawnedById)
        {
            var go = kv.Value;
            if (go != null && hitT.IsChildOf(go.transform))
            {
                placedId = kv.Key;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 点选撤销：移除指定已归安石件，并把它压入 _pickedUndoStack，供“恢复已撤销石件”使用。
    /// 说明：这里不再调用 _logService.TryUndo/TryRedo，而是直接基于 PlacedItems 做一次“移除/插入”，再用 SetPlacedItemsFromSnapshot 覆盖回去。
    /// </summary>
    private void UndoPickedPlacedById(string placedId)
    {
        _pickPlacedToUndoMode = false;

        if (_logService == null)
        {
            SetStatusBase("缺少 PlacementLogService,无法点选撤销.");
            return;
        }

        // 从当前日志列表里找到对应数据（用副本操作，保证顺序稳定）
        var items = new List<PlacementItemData>(_logService.PlacedItems);
        int index = items.FindIndex(x => x != null && x.id == placedId);
        if (index < 0)
        {
            SetStatusBase($"点选撤销失败:日志中找不到 {placedId}.");
            return;
        }

        var removed = items[index];
        items.RemoveAt(index);

        // 1) 场景里删掉
        if (spawnedById.TryGetValue(placedId, out var go) && go != null)
            Destroy(go);
        spawnedById.Remove(placedId);

        // 2) 覆盖日志（同时等价于“重置”内部 undo/redo 计数）
        _logService.SetPlacedItemsFromSnapshot(items);
        ClearRepeatUseConfirm();

        // 3) 放入“可恢复栈”
        _pickedUndoStack.Push(new PickedUndoEntry(removed, index));

        SaveSnapshotNow("点选撤销成功.");
        SetState(PlacementState.Placed);
        BuildStoneList();
    }

    /// <summary>
    /// 恢复上一步点选撤销（LIFO）
    /// </summary>
    private void RedoPickedUndo()
    {
        _pickPlacedToUndoMode = false;

        if (_logService == null)
        {
            SetStatusBase("缺少 PlacementLogService,无法恢复.");
            return;
        }

        if (_pickedUndoStack.Count <= 0)
        {
            SetStatusBase("没有可恢复的点选撤销记录.");
            return;
        }

        var entry = _pickedUndoStack.Pop();
        var data = entry.data;
        if (data == null)
        {
            SetStatusBase("恢复失败:数据为空.");
            return;
        }

        if (spawnedById.ContainsKey(data.id))
        {
            SetStatusBase("恢复失败:场景中已存在同 id 的已归安石件.");
            return;
        }

        // 1) 确保 Prefab 可用
        var stone = Stones.Find(s => s != null && s.Id == data.stoneId);
        if (stone == null)
        {
            SetStatusBase($"恢复失败:找不到 stoneId={data.stoneId} 的 StoneInfo.");
            return;
        }

        if (stone.Prefab == null)
        {
            var loader = GetStoneLoader();
            if (loader == null || loader.EnsurePrefabLoaded(stone) == null)
            {
                SetStatusBase($"恢复失败:stoneId={data.stoneId} 模型尚未加载且加载失败.");
                return;
            }
        }

        // 2) 实例化回场景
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

        // 3) 把数据插回日志列表（尽量插回原 index）
        var items = new List<PlacementItemData>(_logService.PlacedItems);
        int insertIndex = Mathf.Clamp(entry.index, 0, items.Count);
        items.Insert(insertIndex, data);
        _logService.SetPlacedItemsFromSnapshot(items);
        ClearRepeatUseConfirm();

        SaveSnapshotNow("恢复成功.");
        SetState(PlacementState.Placed);
        BuildStoneList();
    }


    // =========================
    // 预览与操控
}
