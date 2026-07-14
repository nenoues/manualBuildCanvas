using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

public partial class InteractionPlacementController
{
    private void ShowSaveRemarkPanel()
    {
        DestroySaveRemarkPanel();

        RectTransform root = GetDynamicUiRoot();
        if (root == null)
        {
            SetStatusBase("无法创建备注输入框:找不到 Canvas.");
            return;
        }

        var panel = CreateRuntimePanel("PlacementSaveRemarkPanel", root, progressRemarkPanelSize, btnSaveProgress);
        _saveRemarkPanel = panel.gameObject;

        CreateRuntimeText(panel, "Title", "保存归安进度说明", 20, TextAlignmentOptions.Left, new Rect(14, -12, progressRemarkPanelSize.x - 28, 30));

        _saveRemarkInput = CreateRemarkInput(panel, new Rect(14, -50, progressRemarkPanelSize.x - 28, 52));
        _saveRemarkInput.text = string.IsNullOrWhiteSpace(_activeProgressRemark) ? "" : _activeProgressRemark;
        _saveRemarkInput.onSubmit.AddListener(_ =>
        {
            SaveManualSnapshotWithRemark(_saveRemarkInput != null ? _saveRemarkInput.text : "");
        });

        CreateRuntimeButton(panel, "Confirm", "保存", new Rect(progressRemarkPanelSize.x - 188, -122, 82, 38), () =>
        {
            SaveManualSnapshotWithRemark(_saveRemarkInput != null ? _saveRemarkInput.text : "");
        });

        CreateRuntimeButton(panel, "Cancel", "取消", new Rect(progressRemarkPanelSize.x - 96, -122, 82, 38), DestroySaveRemarkPanel);

        if (_saveRemarkInput != null)
        {
            _saveRemarkInput.ActivateInputField();
            _saveRemarkInput.Select();
            _saveRemarkInput.MoveTextEnd(false);
        }

        SetStatusBase("请输入本次归安进度说明,按 Enter 保存或点击[保存].");
    }

    private bool HandleSaveRemarkInputShortcuts()
    {
        if (_saveRemarkInput == null) return false;
        if (!IsTypingInTextInput()) return false;

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            DestroySaveRemarkPanel();
            SetStatusBase("已取消保存说明输入.");
        }

        return true;
    }

    private void DestroySaveRemarkPanel()
    {
        if (_saveRemarkInput != null &&
            EventSystem.current != null &&
            EventSystem.current.currentSelectedGameObject == _saveRemarkInput.gameObject)
        {
            EventSystem.current.SetSelectedGameObject(null);
        }

        if (_saveRemarkPanel != null)
            Destroy(_saveRemarkPanel);

        _saveRemarkPanel = null;
        _saveRemarkInput = null;
    }

    private void ShowProgressVersionListPanel()
    {
        DestroyProgressVersionListPanel();

        if (_persistence == null)
        {
            SetStatusBase("缺少 PlacementPersistenceService.");
            return;
        }

        var versions = _persistence.GetProgressVersions(migrateLegacy: true);
        if (versions == null || versions.Count == 0)
        {
            SetStatusBase("未找到可恢复的归安进度.");
            return;
        }

        RectTransform root = GetDynamicUiRoot();
        if (root == null)
        {
            SetStatusBase("无法创建进度列表:找不到 Canvas.");
            return;
        }

        var latest = versions[0];
        SetStatusBase($"已检测到最新进度:{latest.snapshotFileName},备注:{latest.remark}");

        var panel = CreateRuntimePanel("PlacementVersionListPanel", root, progressVersionPanelSize, btnLoadProgress);
        _progressVersionListPanel = panel.gameObject;

        CreateRuntimeText(panel, "Title", "选择归安进度版本", 20, TextAlignmentOptions.Left, new Rect(14, -10, progressVersionPanelSize.x - 98, 28));
        CreateRuntimeButton(panel, "Close", "关闭", new Rect(progressVersionPanelSize.x - 78, -8, 64, 30), DestroyProgressVersionListPanel);

        Rect scrollRectArea = new Rect(10, -48, progressVersionPanelSize.x - 20, progressVersionPanelSize.y - 58);
        CreateVersionScrollList(panel, scrollRectArea, versions);
    }

    private void RefreshProgressVersionListPanelIfOpen()
    {
        if (_progressVersionListPanel != null)
            ShowProgressVersionListPanel();
    }

    private void DestroyProgressVersionListPanel()
    {
        if (_progressVersionListPanel != null)
            Destroy(_progressVersionListPanel);

        _progressVersionListPanel = null;
    }

}
