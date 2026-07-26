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
    private void CreatePreviewAtSelectedPoint()
    {
        CancelPreviewInternal();
        if (_currentStone == null || _currentStone.Prefab == null) return;
        if (modelRootObject == null) return;

        _previewInstance = Instantiate(_currentStone.Prefab, modelRootObject);
        _previewInstance.name = $"Preview_{_currentStone.Id}";
        _previewInstance.transform.localPosition = _selectedPointLocal + Vector3.up * previewSpawnOffsetY;
        _previewInstance.transform.localRotation = Quaternion.identity;

        ApplyLayerRecursive(_previewInstance.transform, LayerMask.NameToLayer(stoneLayerName));

        EnsureStoneMeshColliders(_previewInstance);

        if (overlapTintPreview)
        {
            _previewTint = _previewInstance.GetComponent<OverlapTintHighlighter>();
            if (_previewTint == null) _previewTint = _previewInstance.AddComponent<OverlapTintHighlighter>();
            _previewTint.Initialize(overlapTintColor);
            _previewTint.SetOverlapping(false, true);
        }

        ClearOverlapConfirmArm();
        _isOverlapping = false;

        _previewManipulator = _previewInstance.GetComponent<StoneManipulator>();
        if (_previewManipulator == null) _previewManipulator = _previewInstance.AddComponent<StoneManipulator>();

        _previewManipulator.Configure(modelRootObject, modelCamera, manipulationSpace, _baseLocalToWorld);
        ApplyManipulatorSpeed(_previewManipulator);
        _previewManipulator.SetActive(false);
        RefreshControlsHintUI();
    }

    private void EnablePreviewManipulation(bool enable)
    {
        if (_previewManipulator != null)
        {
            ApplyManipulatorSpeed(_previewManipulator);
            _previewManipulator.SetActive(enable);
        }
    }

    private void CancelPreviewInternal()
    {
        if (_editingPlacedGroup)
        {
            RestorePlacedOperationForTeardown();
            return;
        }

        RestoreRightPanelToList();

        if (_previewTint != null) _previewTint.SetOverlapping(false, true);
        _previewTint = null;

        if (_previewInstance != null)
        {
            Destroy(_previewInstance);
            _previewInstance = null;
            _previewManipulator = null;
        }

        ClearOverlapConfirmArm();
        _isOverlapping = false;

        // ✅预览结束后应回到右侧列表(速度面板只在预览操控时显示)
        RestoreRightPanelAfterConfirm();

        RefreshControlsHintUI();
    }

    private void ApplyManipulatorSpeed(StoneManipulator manip)
    {
        if (manip == null) return;

        float mul = (useSpeedPanelMultiplier ? _uiSpeedMultiplier : 1f);

        float move = manipBaseMoveSpeed * mul;
        float rot = manipBaseRotateSpeedDeg * mul;

        manip.ApplySpeedSettings(move, rot, manipAccelRatio, manipDecelRatio);
    }

    private void ApplyLayerRecursive(Transform t, int layer)
    {
        if (t == null) return;
        t.gameObject.layer = layer;
        foreach (Transform c in t) ApplyLayerRecursive(c, layer);
    }

    private void EnsureStoneMeshColliders(GameObject root)
    {
        if (!autoAddMeshCollidersToStones || root == null) return;

        var meshFilters = root.GetComponentsInChildren<MeshFilter>(true);
        foreach (var mf in meshFilters)
        {
            if (mf == null) continue;
            var mesh = mf.sharedMesh;
            if (mesh == null) continue;

            var go = mf.gameObject;

            var mc = go.GetComponent<MeshCollider>();
            if (mc != null)
            {
                if (mc.sharedMesh == null) mc.sharedMesh = mesh;
                mc.convex = stoneMeshColliderConvex;
                mc.isTrigger = false;
                continue;
            }

            var anyCol = go.GetComponent<Collider>();
            if (anyCol != null && skipAutoAddIfAnyColliderExists)
                continue;

            mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
            mc.convex = stoneMeshColliderConvex;
            mc.isTrigger = false;
        }
    }

    // =========================
    // 重叠检测(Mesh为主,疑似提醒)
    // =========================
    private void UpdateLiveOverlapCheck()
    {
        if (!enableLiveOverlapCheck) return;

        if (_state != PlacementState.PreviewManipulating || _previewInstance == null)
        {
            if (_isOverlapping)
            {
                _isOverlapping = false;
                ApplyOverlapTint(false);
                RefreshOverlapStatus(force: true);
            }
            return;
        }

        if (overlapCheckInterval > 0f && Time.unscaledTime - _lastOverlapCheckTime < overlapCheckInterval)
            return;

        if (overlapCheckOnlyWhenMoved)
        {
            var p = _previewInstance.transform.localPosition;
            var r = _previewInstance.transform.localRotation;

            if ((p - _lastOverlapLocalPos).sqrMagnitude <= overlapMoveEps * overlapMoveEps &&
                Quaternion.Angle(r, _lastOverlapLocalRot) <= overlapRotDegEps)
                return;
        }

        _lastOverlapCheckTime = Time.unscaledTime;
        _lastOverlapLocalPos = _previewInstance.transform.localPosition;
        _lastOverlapLocalRot = _previewInstance.transform.localRotation;

        bool prev = _isOverlapping;
        _isOverlapping = ComputePreviewOverlapSuspect();

        if (_overlapConfirmArmed && !IsPreviewUnchangedSinceArmed())
            _overlapConfirmArmed = false;

        if (_isOverlapping != prev)
        {
            ApplyOverlapTint(_isOverlapping);
            RefreshOverlapStatus(force: true);
        }
    }

    private void ApplyOverlapTint(bool overlapping)
    {
        if (!overlapTintPreview) return;
        if (_previewTint == null) return;
        _previewTint.SetOverlapping(overlapping);
    }

    private bool IsPreviewUnchangedSinceArmed()
    {
        if (!_overlapConfirmArmed || _previewInstance == null) return false;

        var p = _previewInstance.transform.localPosition;
        var r = _previewInstance.transform.localRotation;

        if ((p - _overlapArmedLocalPos).sqrMagnitude > overlapMoveEps * overlapMoveEps)
            return false;

        if (Quaternion.Angle(r, _overlapArmedLocalRot) > overlapRotDegEps)
            return false;

        return true;
    }

    private void ClearOverlapConfirmArm()
    {
        _overlapConfirmArmed = false;
    }

    private static bool IsValidCollider(Collider c)
    {
        if (c == null) return false;
        if (!c.enabled) return false;
        if (c.isTrigger) return false;
        if (c is MeshCollider mc && mc.sharedMesh == null) return false;
        return true;
    }

    private static bool SupportsPenetration(Collider a, Collider b)
    {
        // ComputePenetration 对 MeshCollider 有限制:
        // - 至少一侧需要是 primitive (Box/Sphere/Capsule) 或 convex MeshCollider
        // - 非凸 Mesh vs 非凸 Mesh 通常无法精判
        return IsPrimaryCollider(a) || IsPrimaryCollider(b);
    }

    private static bool IsPrimaryCollider(Collider c)
    {
        if (c is BoxCollider) return true;
        if (c is SphereCollider) return true;
        if (c is CapsuleCollider) return true;
        if (c is CharacterController) return true;
        if (c is MeshCollider mc) return mc.convex;
        return false;
    }

    private bool ComputePreviewOverlapSuspect()
    {
        if (_previewInstance == null) return false;

        EnsureStoneMeshColliders(_previewInstance);
        var previewCols = _previewInstance.GetComponentsInChildren<Collider>(true);

        foreach (var kv in spawnedById)
        {
            var placedGo = kv.Value;
            if (placedGo == null) continue;
            if (placedGo == _previewInstance ||
                placedGo.transform.IsChildOf(_previewInstance.transform))
                continue;

            EnsureStoneMeshColliders(placedGo);
            var placedCols = placedGo.GetComponentsInChildren<Collider>(true);

            for (int i = 0; i < previewCols.Length; i++)
            {
                var a = previewCols[i];
                if (!IsValidCollider(a)) continue;
                var ab = a.bounds;

                for (int j = 0; j < placedCols.Length; j++)
                {
                    var b = placedCols[j];
                    if (!IsValidCollider(b)) continue;

                    // 快速筛:Bounds 不相交 => 一定不碰
                    if (!ab.Intersects(b.bounds)) continue;

                    // 如果能精判,则用 ComputePenetration
                    if (SupportsPenetration(a, b))
                    {
                        if (Physics.ComputePenetration(
                                a, a.transform.position, a.transform.rotation,
                                b, b.transform.position, b.transform.rotation,
                                out _, out var dist))
                        {
                            if (dist > overlapMinPenetration)
                                return true;
                        }
                    }
                    else
                    {
                        // 无法精判(非凸 Mesh vs 非凸 Mesh):把 Bounds 相交当作"疑似重叠"
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private void RefreshOverlapStatus(bool force)
    {
        if (!enableLiveOverlapCheck)
        {
            SetStatusBase("");
            return;
        }

        if (_state == PlacementState.PreviewManipulating && _previewInstance != null)
        {
            if (_isOverlapping)
                SetStatusBase("检测到石件重叠,[确认归安]需要再次确认.");
            else
                SetStatusBase("未检测到石件重叠");
        }
        else
        {
            // 非预览状态:不强制显示重叠文案(保持之前的流程提示)
            // 这里不做额外输出,避免干扰
        }
    }

    // =========================
    // Confirm / Undo / Redo / Snapshot
}
