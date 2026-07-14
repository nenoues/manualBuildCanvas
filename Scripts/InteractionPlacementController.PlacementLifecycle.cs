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
    private void ConfirmPlacement()
    {
        if (_previewInstance == null || _currentStone == null || _logService == null)
        {
            SetStatusBase("确认失败. 没有预览或缺少日志服务.");
            return;
        }

        if (enableLiveOverlapCheck)
            _isOverlapping = ComputePreviewOverlapSuspect();

        if (_isOverlapping && requireSecondConfirmWhenOverlap)
        {
            if (_overlapConfirmArmed && IsPreviewUnchangedSinceArmed())
            {
                // 第二次确认且预览未变化：放行
            }
            else
            {
                _overlapConfirmArmed = true;
                _overlapArmedLocalPos = _previewInstance.transform.localPosition;
                _overlapArmedLocalRot = _previewInstance.transform.localRotation;
                ApplyOverlapTint(true);
                SetStatusBase("检测到石件重叠,[确认归安]需要再次确认");
                return;
            }
        }
        else
        {
            ClearOverlapConfirmArm();
        }

        string guid = Guid.NewGuid().ToString("N");
        string placedName = $"Placed_{guid}";

        EnablePreviewManipulation(false);

        Vector3 localPos = _previewInstance.transform.localPosition;
        Vector3 localEuler = _previewInstance.transform.localEulerAngles;

        Vector3 worldPos = BaseWorldFromLocal(localPos);
        Vector3 worldEuler = BaseWorldRotFromLocal(_previewInstance.transform.localRotation).eulerAngles;

        // 归安前恢复正常颜色，避免把“红色状态”带进已归安件
        if (_previewTint != null) _previewTint.SetOverlapping(false, true);

        _previewInstance.name = placedName;

        if (!keepPlacedUnderModelRoot)
            _previewInstance.transform.SetParent(null, true);

        spawnedById[placedName] = _previewInstance;

        var data = new PlacementItemData
        {
            guid = guid,
            stoneId = _currentStone.Id,
            stoneName = _currentStone.Name,
            worldPosition = worldPos,
            worldRotationEuler = worldEuler,
            id = placedName,
            localPosition = localPos,
            localRotationEuler = localEuler
        };

        // 关键：用你现有的 RecordConfirm（避免 Append 不存在）
        _logService.RecordConfirm(data);

        SaveSnapshotNow("已确认归安.", data);

        _previewInstance = null;
        _previewManipulator = null;
        _previewTint = null;

        ClearOverlapConfirmArm();
        _isOverlapping = false;

        _stoneChooseArmed = false;
        _hasSelectedPoint = false;
        ClearRepeatUseConfirm();

        SetState(PlacementState.Placed);
        BuildStoneList();
    }

    private void Undo()
    {
        if (_logService == null) return;

        if (_logService.TryUndo(out var data))
        {
            if (data != null && spawnedById.TryGetValue(data.id, out var go) && go != null)
                Destroy(go);

            if (data != null) spawnedById.Remove(data.id);

            SaveSnapshotNow("撤销成功.");
            SetState(PlacementState.Placed);
            BuildStoneList();
        }
        else SetStatusBase("没有可撤销记录.");
    }

    private void Redo()
    {
        if (_logService == null) return;

        if (_logService.TryRedo(out var data))
        {
            var stone = Stones.Find(s => s != null && s.Id == data.stoneId);
            if (stone == null)
            {
                SetStatusBase($"Redo 失败. 找不到 stoneId={data.stoneId} 的 StoneInfo.");
                return;
            }

            if (stone.Prefab == null)
            {
                var loader = GetStoneLoader();
                if (loader == null || loader.EnsurePrefabLoaded(stone) == null)
                {
                    SetStatusBase($"Redo 失败. stoneId={data.stoneId} 模型尚未加载且加载失败.");
                    return;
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

            SaveSnapshotNow("恢复成功.");
            SetState(PlacementState.Placed);
            BuildStoneList();
        }
        else SetStatusBase("没有可恢复记录.");
    }

}
