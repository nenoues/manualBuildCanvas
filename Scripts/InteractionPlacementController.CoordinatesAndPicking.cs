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
                SetStatusBase("主模型根节点未设置.");
                return;
            }

            _hasSelectedPoint = true;
            _selectedPointLocal = modelRootObject.InverseTransformPoint(bestHit.point);

            if (placementLocationMarker != null)
                placementLocationMarker.position = bestHit.point;

            _stoneChooseArmed = false;
            SetState(PlacementState.Idle);
            SetStatusBase("位置已经选择.请点击[石件选择],进入第二步.");
        }
        else
        {
            SetStatusBase("未命中主模型.请检查碰撞体,图层和射线遮罩.");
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

    // 选点时忽略预览/已归安石件(避免被挡住)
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
    // 已归安石件选择与批量操作
    // =========================
    private void EnterPlacedSelectionMode()
    {
        ClearPlacedSelection();
        _pickPlacedToUndoMode = true;
        DestroyPlacedOperationActionPanel();
        UpdateUI();
        SetStatusBase("已进入已归安石件选择状态.单击选择石件,Ctrl+单击可多选或取消选择,按Esc退出.");
    }

    private void ExitPlacedSelectionMode(bool showStatus)
    {
        _pickPlacedToUndoMode = false;
        ClearPlacedSelection();
        DestroyPlacedOperationActionPanel();
        UpdateUI();
        if (showStatus)
            SetStatusBase("已退出已归安石件选择状态.");
    }

    private void TryPickPlacedStone(Vector2 screenPos)
    {
        if (_logService == null)
        {
            SetStatusBase("缺少归安日志服务,无法选择已归安石件.");
            ExitPlacedSelectionMode(false);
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
                bool additive = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                SelectPlacedStone(placedId, additive);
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

    private void SelectPlacedStone(string placedId, bool additive)
    {
        if (string.IsNullOrWhiteSpace(placedId) || !spawnedById.ContainsKey(placedId))
            return;

        if (!additive)
        {
            var previous = new List<string>(_selectedPlacedIds);
            for (int i = 0; i < previous.Count; i++)
            {
                if (previous[i] != placedId)
                    SetPlacedStoneSelected(previous[i], false);
            }
        }

        bool selected = _selectedPlacedIds.Contains(placedId);
        if (additive || !selected)
            SetPlacedStoneSelected(placedId, additive ? !selected : true);
        RefreshPlacedOperationActionPanel();
        SetStatusBase("已选择" + _selectedPlacedIds.Count + "件已归安石件,可继续Ctrl+单击多选.");
    }

    private void SetPlacedStoneSelected(string placedId, bool selected)
    {
        if (!spawnedById.TryGetValue(placedId, out GameObject instance) || instance == null)
        {
            _selectedPlacedIds.Remove(placedId);
            return;
        }

        OverlapTintHighlighter tint;
        if (selected)
        {
            _selectedPlacedIds.Add(placedId);
            tint = instance.GetComponent<OverlapTintHighlighter>();
            if (tint == null) tint = instance.AddComponent<OverlapTintHighlighter>();
            tint.Initialize(new Color(0.20f, 0.72f, 1f, 1f));
            tint.SetOverlapping(true, true);
            _placedSelectionTints[placedId] = tint;
            return;
        }

        _selectedPlacedIds.Remove(placedId);
        if (_placedSelectionTints.TryGetValue(placedId, out tint) && tint != null)
            tint.SetOverlapping(false, true);
        _placedSelectionTints.Remove(placedId);
    }

    private void ClearPlacedSelection()
    {
        foreach (KeyValuePair<string, OverlapTintHighlighter> pair in _placedSelectionTints)
        {
            if (pair.Value != null) pair.Value.SetOverlapping(false, true);
        }
        _placedSelectionTints.Clear();
        _selectedPlacedIds.Clear();
    }

    private void RefreshPlacedOperationActionPanel()
    {
        if (_selectedPlacedIds.Count <= 0)
        {
            DestroyPlacedOperationActionPanel();
            return;
        }

        if (_placedOperationActionPanel == null)
        {
            RectTransform root = GetDynamicUiRoot();
            if (root == null)
            {
                SetStatusBase("无法创建已归安操作页面:找不到画布.");
                return;
            }

            Vector2 size = new Vector2(320f, 132f);
            RectTransform panel = CreateRuntimePanel("PlacedStoneOperationPanel", root, size, btnUndo);
            _placedOperationActionPanel = panel.gameObject;
            _placedOperationSelectionCountText = CreateRuntimeText(
                panel,
                "SelectedCount",
                "",
                18,
                TextAlignmentOptions.Left,
                new Rect(14, -12, size.x - 28f, 30f));
            CreateRuntimeButton(panel, "UndoSelected", "撤销", new Rect(14, -62, 88, 44), UndoSelectedPlacedStones);
            CreateRuntimeButton(panel, "OperateSelected", "操作", new Rect(116, -62, 88, 44), BeginPlacedGroupOperation);
            CreateRuntimeButton(panel, "CopySelected", "复制", new Rect(218, -62, 88, 44), CopySelectedPlacedStones);
        }

        if (_placedOperationSelectionCountText != null)
            _placedOperationSelectionCountText.text = "已选择石件:" + _selectedPlacedIds.Count + "件";
    }

    private void DestroyPlacedOperationActionPanel()
    {
        if (_placedOperationActionPanel != null)
            Destroy(_placedOperationActionPanel);
        _placedOperationActionPanel = null;
        _placedOperationSelectionCountText = null;
    }

    private void UndoSelectedPlacedStones()
    {
        if (_logService == null || _selectedPlacedIds.Count <= 0)
        {
            SetStatusBase("没有选中可以撤销的已归安石件.");
            return;
        }

        var items = new List<PlacementItemData>(_logService.PlacedItems);
        var batch = new PickedUndoBatch();
        for (int i = 0; i < items.Count; i++)
        {
            PlacementItemData item = items[i];
            if (item != null && _selectedPlacedIds.Contains(item.id))
                batch.entries.Add(new PickedUndoEntry(item, i));
        }

        if (batch.entries.Count <= 0)
        {
            SetStatusBase("撤销失败:归安记录中找不到选中的石件.");
            return;
        }

        batch.entries.Sort((a, b) => b.index.CompareTo(a.index));
        ClearPlacedSelection();
        DestroyPlacedOperationActionPanel();
        _pickPlacedToUndoMode = false;

        for (int i = 0; i < batch.entries.Count; i++)
        {
            PickedUndoEntry entry = batch.entries[i];
            if (entry.index >= 0 && entry.index < items.Count)
                items.RemoveAt(entry.index);

            string placedId = entry.data != null ? entry.data.id : null;
            if (!string.IsNullOrEmpty(placedId) &&
                spawnedById.TryGetValue(placedId, out GameObject instance) &&
                instance != null)
            {
                DetachPageItemBeforeDestroy(instance);
            }
            if (!string.IsNullOrEmpty(placedId)) spawnedById.Remove(placedId);
        }

        batch.entries.Sort((a, b) => a.index.CompareTo(b.index));
        _pickedUndoStack.Push(batch);
        _logService.SetPlacedItemsFromSnapshot(items);
        ClearRepeatUseConfirm();
        SetState(PlacementState.Placed);
        BuildStoneList();
        SaveSnapshotNow("已撤销" + batch.entries.Count + "件已归安石件,归安记录已更新.");
    }

    private void RedoPickedUndo()
    {
        ExitPlacedSelectionMode(false);

        if (_logService == null)
        {
            SetStatusBase("缺少归安日志服务,无法恢复.");
            return;
        }

        if (_pickedUndoStack.Count <= 0)
        {
            SetStatusBase("没有可以恢复的已归安石件撤销记录.");
            return;
        }

        PickedUndoBatch batch = _pickedUndoStack.Peek();
        if (batch == null || batch.entries.Count <= 0)
        {
            _pickedUndoStack.Pop();
            SetStatusBase("恢复失败:批次记录为空.");
            return;
        }

        var stones = new Dictionary<string, StoneInfo>();
        for (int i = 0; i < batch.entries.Count; i++)
        {
            PlacementItemData data = batch.entries[i].data;
            if (data == null)
            {
                SetStatusBase("恢复失败:批次中存在空记录.");
                return;
            }

            if (spawnedById.ContainsKey(data.id))
            {
                SetStatusBase("恢复失败:场景中已经存在编号为" + data.id + "的已归安石件.");
                return;
            }

            StoneInfo stone = Stones.Find(s => s != null && s.Id == data.stoneId);
            if (stone == null)
            {
                SetStatusBase("恢复失败:找不到石件编号为" + data.stoneId + "的石件信息.");
                return;
            }

            if (stone.Prefab == null)
            {
                StoneLoader loader = GetStoneLoader();
                if (loader == null || loader.EnsurePrefabLoaded(stone) == null)
                {
                    SetStatusBase("恢复失败:石件编号为" + data.stoneId + "的模型加载失败.");
                    return;
                }
            }
            stones[data.id] = stone;
        }

        _pickedUndoStack.Pop();
        Transform parent = GetPageProgressScanRoot();
        if (parent == null)
        {
            _pickedUndoStack.Push(batch);
            SetStatusBase("恢复失败:未配置归安扫描层级.");
            return;
        }
        var items = new List<PlacementItemData>(_logService.PlacedItems);
        for (int i = 0; i < batch.entries.Count; i++)
        {
            PickedUndoEntry entry = batch.entries[i];
            PlacementItemData data = entry.data;
            StoneInfo stone = stones[data.id];
            GameObject instance = Instantiate(stone.Prefab, parent);
            instance.name = data.id;
            instance.transform.position = data.worldPosition;
            instance.transform.rotation = Quaternion.Euler(data.worldRotationEuler);
            instance.transform.localScale = data.localScale == Vector3.zero ? Vector3.one : data.localScale;
            RegisterPagePlacedItem(instance, stone, data.guid, data.id);
            ApplyLayerRecursive(instance.transform, LayerMask.NameToLayer(stoneLayerName));
            EnsureStoneMeshColliders(instance);
            instance.SetActive(_placedVisible);
            spawnedById[data.id] = instance;

            int insertIndex = Mathf.Clamp(entry.index, 0, items.Count);
            items.Insert(insertIndex, data);
        }

        _logService.SetPlacedItemsFromSnapshot(items);
        ClearRepeatUseConfirm();
        SetState(PlacementState.Placed);
        BuildStoneList();
        SaveSnapshotNow("已恢复" + batch.entries.Count + "件已归安石件.");
    }

    private void BeginPlacedGroupOperation()
    {
        BeginPlacedGroupOperation(false);
    }

    private void CopySelectedPlacedStones()
    {
        BeginPlacedGroupOperation(true);
    }

    private void BeginPlacedGroupOperation(bool createCopies)
    {
        if (_selectedPlacedIds.Count <= 0 || _logService == null)
        {
            SetStatusBase("请先选择需要操作的已归安石件.");
            return;
        }

        Transform parent = GetPageProgressScanRoot();
        if (parent == null) parent = modelRootObject;
        if (parent == null)
        {
            SetStatusBase("无法开始操作:未配置归安扫描层级.");
            return;
        }

        var selectedIds = new List<string>(_selectedPlacedIds);
        _placedOperationMembers.Clear();
        for (int i = 0; i < selectedIds.Count; i++)
        {
            string placedId = selectedIds[i];
            PlacementItemData sourceRecord = FindPlacementRecord(placedId);
            if (!spawnedById.TryGetValue(placedId, out GameObject instance) ||
                instance == null ||
                sourceRecord == null)
                continue;

            StoneInfo stone = Stones.Find(value =>
                value != null && value.Id == sourceRecord.stoneId);
            if (createCopies && stone == null)
                continue;

            _placedOperationMembers.Add(new PlacedOperationMember
            {
                placedId = placedId,
                stone = stone,
                sourceRecord = sourceRecord,
                instance = instance,
                originalParent = instance.transform.parent,
                originalSiblingIndex = instance.transform.GetSiblingIndex(),
                originalWorldPosition = instance.transform.position,
                originalWorldRotation = instance.transform.rotation,
                originalLocalScale = instance.transform.localScale
            });
        }

        if (_placedOperationMembers.Count <= 0)
        {
            SetStatusBase(createCopies
                ? "无法复制:没有找到有效的已归安石件或石件信息."
                : "无法开始操作:没有找到有效的已归安石件.");
            return;
        }

        if (createCopies)
        {
            // 先清除原件的选择高亮,再创建副本,避免把选择颜色复制到新石件上.
            ClearPlacedSelection();
            DestroyPlacedOperationActionPanel();
            _pickPlacedToUndoMode = false;

            var sourceMembers = new List<PlacedOperationMember>(_placedOperationMembers);
            _placedOperationMembers.Clear();
            for (int i = 0; i < sourceMembers.Count; i++)
            {
                PlacedOperationMember source = sourceMembers[i];
                if (source.instance == null || source.stone == null || source.sourceRecord == null)
                    continue;

                GameObject copy = Instantiate(source.instance, parent);

                // 不依赖Instantiate和父层级换算的默认行为.副本刚生成时必须与
                // 原件的世界位置、世界旋转和当前缩放保持一致.
                copy.transform.position = source.originalWorldPosition;
                copy.transform.rotation = source.originalWorldRotation;
                copy.transform.localScale = source.originalLocalScale;

                OverlapTintHighlighter copiedTint = copy.GetComponent<OverlapTintHighlighter>();
                if (copiedTint != null)
                {
                    copiedTint.SetOverlapping(false, true);
                    Destroy(copiedTint);
                }

                string guid = Guid.NewGuid().ToString("N");
                string placedId = "Placed_" + guid;
                while (spawnedById.ContainsKey(placedId))
                {
                    guid = Guid.NewGuid().ToString("N");
                    placedId = "Placed_" + guid;
                }

                copy.name = "CopyPreview_" + guid;
                ApplyLayerRecursive(copy.transform, LayerMask.NameToLayer(stoneLayerName));
                EnsureStoneMeshColliders(copy);

                _placedOperationMembers.Add(new PlacedOperationMember
                {
                    placedId = placedId,
                    guid = guid,
                    createsNewRecord = true,
                    stone = source.stone,
                    sourceRecord = source.sourceRecord,
                    instance = copy,
                    originalParent = parent,
                    originalSiblingIndex = copy.transform.GetSiblingIndex(),
                    originalWorldPosition = copy.transform.position,
                    originalWorldRotation = copy.transform.rotation,
                    originalLocalScale = copy.transform.localScale
                });
            }

            if (_placedOperationMembers.Count <= 0)
            {
                SetStatusBase("复制失败:没有成功生成石件副本.");
                UpdateUI();
                return;
            }
        }

        Vector3 center = CalculatePlacedOperationCenter(_placedOperationMembers);
        _placedOperationGroup = new GameObject("PlacedStoneOperationGroup");
        _placedOperationGroup.transform.SetParent(parent, false);
        _placedOperationGroup.transform.position = center;
        _placedOperationGroup.transform.localRotation = Quaternion.identity;
        _placedOperationGroup.transform.localScale = Vector3.one;

        if (!createCopies)
        {
            ClearPlacedSelection();
            DestroyPlacedOperationActionPanel();
            _pickPlacedToUndoMode = false;
        }

        for (int i = 0; i < _placedOperationMembers.Count; i++)
        {
            PlacedOperationMember member = _placedOperationMembers[i];
            member.instance.transform.SetParent(_placedOperationGroup.transform, true);

            // 多石件组成临时操作组后再次以原件世界姿态校正,避免旋转或缩放过的
            // 扫描根层级造成副本组在出现瞬间发生偏移.
            if (member.createsNewRecord)
            {
                member.instance.transform.position = member.originalWorldPosition;
                member.instance.transform.rotation = member.originalWorldRotation;
            }
        }

        _editingPlacedGroup = true;
        _copyingPlacedGroup = createCopies;
        _previewInstance = _placedOperationGroup;
        _previewManipulator = _placedOperationGroup.AddComponent<StoneManipulator>();
        _previewManipulator.Configure(modelRootObject, modelCamera, manipulationSpace, _baseLocalToWorld);
        ApplyManipulatorSpeed(_previewManipulator);

        if (overlapTintPreview)
        {
            _previewTint = _placedOperationGroup.AddComponent<OverlapTintHighlighter>();
            _previewTint.Initialize(overlapTintColor);
            _previewTint.SetOverlapping(false, true);
        }

        ClearOverlapConfirmArm();
        _isOverlapping = false;
        SetState(PlacementState.PreviewManipulating);
        EnablePreviewManipulation(true);
        ShowRightSpeedPanel();
        SetStatusBase(createCopies
            ? "已复制" + _placedOperationMembers.Count + "件石件,副本组已进入整体归安操作状态."
            : "正在整体操作" + _placedOperationMembers.Count + "件已归安石件,组内相对位置保持不变.");
    }

    private static Vector3 CalculatePlacedOperationCenter(List<PlacedOperationMember> members)
    {
        bool hasBounds = false;
        Bounds bounds = default;
        Vector3 sum = Vector3.zero;
        int instanceCount = 0;

        for (int i = 0; i < members.Count; i++)
        {
            GameObject instance = members[i].instance;
            if (instance == null) continue;
            sum += instance.transform.position;
            instanceCount++;

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            for (int j = 0; j < renderers.Length; j++)
            {
                Renderer renderer = renderers[j];
                if (renderer == null) continue;
                if (!hasBounds)
                {
                    bounds = renderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }
        }

        if (hasBounds) return bounds.center;
        return instanceCount > 0 ? sum / instanceCount : Vector3.zero;
    }

    private void ConfirmPlacedGroupOperation()
    {
        if (!_editingPlacedGroup || _placedOperationGroup == null || _logService == null)
        {
            SetStatusBase("确认失败:没有正在操作的已归安石件组.");
            return;
        }

        if (enableLiveOverlapCheck)
            _isOverlapping = ComputePreviewOverlapSuspect();

        if (_isOverlapping && requireSecondConfirmWhenOverlap)
        {
            if (!_overlapConfirmArmed || !IsPreviewUnchangedSinceArmed())
            {
                _overlapConfirmArmed = true;
                _overlapArmedLocalPos = _placedOperationGroup.transform.localPosition;
                _overlapArmedLocalRot = _placedOperationGroup.transform.localRotation;
                ApplyOverlapTint(true);
                SetStatusBase("检测到石件组与外部石件重叠,[确认归安]需要再次确认.");
                return;
            }
        }

        EnablePreviewManipulation(false);
        if (_previewTint != null) _previewTint.SetOverlapping(false, true);

        Transform parent = GetPageProgressScanRoot();
        if (parent == null) parent = modelRootObject;
        if (parent == null)
        {
            SetStatusBase("确认失败:归安扫描层级已经失效.");
            return;
        }
        var items = new List<PlacementItemData>(_logService.PlacedItems);
        int updatedCount = 0;
        int copiedCount = 0;
        for (int i = 0; i < _placedOperationMembers.Count; i++)
        {
            PlacedOperationMember member = _placedOperationMembers[i];
            if (member.instance == null) continue;

            member.instance.transform.SetParent(parent, true);
            if (member.createsNewRecord)
            {
                if (member.stone == null) continue;

                member.instance.name = member.placedId;
                RegisterPagePlacedItem(
                    member.instance,
                    member.stone,
                    member.guid,
                    member.placedId);
                spawnedById[member.placedId] = member.instance;

                PlacementItemData source = member.sourceRecord;
                string modelName = GetPageStoneModelName(member.stone);
                items.Add(new PlacementItemData
                {
                    guid = member.guid,
                    // 副本是新的归安记录,不沿用原记录的数据库序号.
                    recordId = 0,
                    stoneId = member.stone.Id,
                    stoneName = source != null && !string.IsNullOrWhiteSpace(source.stoneName)
                        ? source.stoneName
                        : modelName,
                    modelFileName = source != null && !string.IsNullOrWhiteSpace(source.modelFileName)
                        ? source.modelFileName
                        : modelName,
                    worldPosition = member.instance.transform.position,
                    worldRotationEuler = member.instance.transform.rotation.eulerAngles,
                    id = member.placedId,
                    localPosition = member.instance.transform.localPosition,
                    localRotationEuler = member.instance.transform.localEulerAngles,
                    localScale = member.instance.transform.localScale
                });
                copiedCount++;
                continue;
            }

            PlacementItemData data = items.Find(value => value != null && value.id == member.placedId);
            if (data == null) continue;

            data.worldPosition = member.instance.transform.position;
            data.worldRotationEuler = member.instance.transform.rotation.eulerAngles;
            data.localPosition = member.instance.transform.localPosition;
            data.localRotationEuler = member.instance.transform.localEulerAngles;
            data.localScale = member.instance.transform.localScale;
            updatedCount++;
        }

        GameObject group = _placedOperationGroup;
        _editingPlacedGroup = false;
        bool completedCopy = _copyingPlacedGroup;
        _copyingPlacedGroup = false;
        _placedOperationGroup = null;
        _placedOperationMembers.Clear();
        _previewInstance = null;
        _previewManipulator = null;
        _previewTint = null;
        ClearOverlapConfirmArm();
        _isOverlapping = false;
        if (group != null) Destroy(group);

        _logService.SetPlacedItemsFromSnapshot(items);
        _pickedUndoStack.Clear();
        ClearRepeatUseConfirm();
        SetState(PlacementState.Placed);
        RestoreRightPanelAfterConfirm();
        BuildStoneList();
        SaveSnapshotNow(completedCopy
            ? "已复制归安" + copiedCount + "件石件,独立归安记录已生成."
            : "已调整" + updatedCount + "件石件,独立归安记录已更新.");
    }

    private void RestorePlacedOperationForTeardown()
    {
        if (!_editingPlacedGroup) return;

        EnablePreviewManipulation(false);
        if (_previewTint != null) _previewTint.SetOverlapping(false, true);
        for (int i = 0; i < _placedOperationMembers.Count; i++)
        {
            PlacedOperationMember member = _placedOperationMembers[i];
            if (member.instance == null) continue;
            if (member.createsNewRecord)
            {
                DetachPageItemBeforeDestroy(member.instance);
                continue;
            }
            member.instance.transform.SetParent(member.originalParent, true);
            member.instance.transform.position = member.originalWorldPosition;
            member.instance.transform.rotation = member.originalWorldRotation;
            member.instance.transform.localScale = member.originalLocalScale;
            if (member.originalParent != null)
                member.instance.transform.SetSiblingIndex(
                    Mathf.Clamp(member.originalSiblingIndex, 0, member.originalParent.childCount - 1));
        }

        GameObject group = _placedOperationGroup;
        _editingPlacedGroup = false;
        _copyingPlacedGroup = false;
        _placedOperationGroup = null;
        _placedOperationMembers.Clear();
        _previewInstance = null;
        _previewManipulator = null;
        _previewTint = null;
        ClearOverlapConfirmArm();
        _isOverlapping = false;
        if (group != null) Destroy(group);
        RestoreRightPanelToList();
        SetState(PlacementState.Placed);
    }


    // =========================
    // 预览与操控
}
