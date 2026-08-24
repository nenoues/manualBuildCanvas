using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

public partial class InteractionPlacementController
{
    private int _progressPanelSelectedPageIndex = -1;

    private void ShowSaveRemarkPanel(int pageIndex)
    {
        DestroySaveRemarkPanel();

        RectTransform root = GetDynamicUiRoot();
        if (root == null)
        {
            SetStatusBase("无法创建备注输入框:找不到画布.");
            return;
        }

        var panel = CreateRuntimePanel("PlacementSaveRemarkPanel", root, progressRemarkPanelSize, btnSaveProgress);
        _saveRemarkPanel = panel.gameObject;

        CreateRuntimeText(panel, "Title", "保存页面" + pageIndex + "归安进度", 20, TextAlignmentOptions.Left, new Rect(14, -12, progressRemarkPanelSize.x - 28, 30));

        _saveRemarkInput = CreateRemarkInput(panel, new Rect(14, -50, progressRemarkPanelSize.x - 28, 52));
        _saveRemarkInput.text = _activeProgressRemarkByPage.TryGetValue(pageIndex, out string activeRemark)
            ? activeRemark
            : "";
        _saveRemarkInput.onSubmit.AddListener(_ =>
        {
            SaveManualSnapshotWithRemark(pageIndex, _saveRemarkInput != null ? _saveRemarkInput.text : "");
        });

        CreateRuntimeButton(panel, "Confirm", "保存", new Rect(progressRemarkPanelSize.x - 188, -122, 82, 38), () =>
        {
            SaveManualSnapshotWithRemark(pageIndex, _saveRemarkInput != null ? _saveRemarkInput.text : "");
        });

        CreateRuntimeButton(panel, "Cancel", "取消", new Rect(progressRemarkPanelSize.x - 96, -122, 82, 38), DestroySaveRemarkPanel);

        if (_saveRemarkInput != null)
        {
            _saveRemarkInput.ActivateInputField();
            _saveRemarkInput.Select();
            _saveRemarkInput.MoveTextEnd(false);
        }

        SetStatusBase("请输入本次归安进度说明,按回车键保存或点击[保存].");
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

    private void ShowSavePageListPanel()
    {
        DestroyProgressVersionListPanel();
        List<PageProgressRootBinding> pages = GetConfiguredPageProgressRoots();
        if (pages.Count == 0)
        {
            SetStatusBase("未配置页面序号与归安扫描根节点.");
            return;
        }

        RectTransform root = GetDynamicUiRoot();
        if (root == null)
        {
            SetStatusBase("无法创建页面保存列表:找不到画布.");
            return;
        }

        var panel = CreateRuntimePanel("PlacementSavePageListPanel", root, progressVersionPanelSize, btnSaveProgress);
        _progressVersionListPanel = panel.gameObject;
        _progressPanelIsSaveMode = true;
        _progressPanelSelectedPageIndex = -1;
        _progressPanelExportMode = false;
        CreateRuntimeText(panel, "Title", "选择要保存归安进度的页面", 20, TextAlignmentOptions.Left, new Rect(14, -10, progressVersionPanelSize.x - 98, 28));
        CreateRuntimeButton(panel, "Close", "关闭", new Rect(progressVersionPanelSize.x - 78, -8, 64, 30), DestroyProgressVersionListPanel);
        Rect scrollRectArea = new Rect(10, -48, progressVersionPanelSize.x - 20, progressVersionPanelSize.y - 58);
        CreatePageSelectionScrollList(panel, scrollRectArea, pages, true);
        SetStatusBase("请先选择要保存的页面序号.");
    }

    private void ShowProgressVersionListPanel()
    {
        DestroyProgressVersionListPanel();

        List<PageProgressRootBinding> pages = GetConfiguredPageProgressRoots();
        if (pages.Count == 0)
        {
            SetStatusBase("未配置页面序号与归安扫描根节点.");
            return;
        }

        PagePlacementVersionInfo latest = null;
        for (int i = 0; i < pages.Count; i++)
        {
            List<PagePlacementVersionInfo> versions = GetPageProgressStorage().GetVersions(pages[i].pageIndex);
            for (int j = 0; j < versions.Count; j++)
            {
                if (latest == null || versions[j].savedAtUnixMs > latest.savedAtUnixMs)
                    latest = versions[j];
            }
        }
        RectTransform root = GetDynamicUiRoot();
        if (root == null)
        {
            SetStatusBase("无法创建进度列表:找不到画布.");
            return;
        }

        if (latest != null)
            SetStatusBase($"已检测到最新进度:页面{latest.pageIndex},版本{FormatProgressTimestampForDisplay(latest.timestamp)},备注:{latest.remark}");
        else
            SetStatusBase("请选择要查看的页面序号.");

        var panel = CreateRuntimePanel("PlacementVersionListPanel", root, progressVersionPanelSize, btnLoadProgress);
        _progressVersionListPanel = panel.gameObject;
        _progressPanelIsSaveMode = false;
        _progressPanelSelectedPageIndex = -1;
        _progressPanelExportMode = false;

        CreateRuntimeText(panel, "Title", "选择要恢复归安进度的页面", 20, TextAlignmentOptions.Left, new Rect(14, -10, progressVersionPanelSize.x - 98, 28));
        CreateRuntimeButton(panel, "Close", "关闭", new Rect(progressVersionPanelSize.x - 78, -8, 64, 30), DestroyProgressVersionListPanel);

        Rect scrollRectArea = new Rect(10, -48, progressVersionPanelSize.x - 20, progressVersionPanelSize.y - 58);
        CreatePageSelectionScrollList(panel, scrollRectArea, pages, false);
    }

    private void ShowPageProgressRecordsPanel(int pageIndex, bool saveMode, bool exportMode = false)
    {
        PageProgressRootBinding binding = null;
        List<PageProgressRootBinding> pages = GetConfiguredPageProgressRoots();
        for (int i = 0; i < pages.Count; i++)
        {
            if (pages[i] != null && pages[i].pageIndex == pageIndex)
            {
                binding = pages[i];
                break;
            }
        }

        if (binding == null)
        {
            SetStatusBase("未找到页面" + pageIndex + "的归安配置.");
            return;
        }

        DestroyProgressVersionListPanel();
        RectTransform root = GetDynamicUiRoot();
        if (root == null)
        {
            SetStatusBase("无法创建归安记录子页面:找不到画布.");
            return;
        }

        Button anchorButton = saveMode ? btnSaveProgress : btnLoadProgress;
        var panel = CreateRuntimePanel("PlacementPageRecordsPanel", root, progressVersionPanelSize, anchorButton);
        _progressVersionListPanel = panel.gameObject;
        _progressPanelIsSaveMode = saveMode;
        _progressPanelSelectedPageIndex = pageIndex;
        _progressPanelExportMode = exportMode;

        CreateRuntimeText(panel, "Title", "页面" + pageIndex + "归安记录", 20,
            TextAlignmentOptions.Left, new Rect(14, -10, progressVersionPanelSize.x - 174, 28));
        CreateRuntimeButton(panel, "Back", "返回", new Rect(progressVersionPanelSize.x - 148, -8, 64, 30),
            saveMode ? (Action)ShowSavePageListPanel : ShowProgressVersionListPanel);
        CreateRuntimeButton(panel, "Close", "关闭", new Rect(progressVersionPanelSize.x - 78, -8, 64, 30), DestroyProgressVersionListPanel);

        float listTop = -90f;
        CreateRuntimeButton(panel, "ExportModel", "导出模型", new Rect(10, -48, 110, 34),
            EnterExportModeForCurrentPage);
        if (saveMode)
        {
            CreateRuntimeButton(panel, "SaveNew", "新增保存", new Rect(130, -48, 110, 34),
                () => ShowSaveRemarkPanel(pageIndex));
            CreateRuntimeText(panel, "SaveHint", "先查看已有记录,再新增本页归安进度.", 15,
                TextAlignmentOptions.Left, new Rect(252, -52, progressVersionPanelSize.x - 266, 28));
        }

        Rect scrollRectArea = new Rect(10, listTop, progressVersionPanelSize.x - 20,
            progressVersionPanelSize.y + listTop - 10f);
        CreatePageRecordScrollList(panel, scrollRectArea, binding, saveMode);

        List<PagePlacementVersionInfo> versions = GetPageProgressStorage().GetVersions(pageIndex);
        SetStatusBase("已进入页面" + pageIndex + "归安记录,记录数量:" + versions.Count + ".");
    }

    private void EnterExportModeForCurrentPage()
    {
        if (_progressPanelSelectedPageIndex < 0) return;
        _progressPanelExportMode = true;
        ShowPageProgressRecordsPanel(_progressPanelSelectedPageIndex, _progressPanelIsSaveMode, true);
        SetStatusBase("请选择要导出的归安记录.");
    }

    private void ShowExportIncludeMainModelDialog(int pageIndex, string timestamp)
    {
        DestroyProgressVersionListPanel();
        RectTransform root = GetDynamicUiRoot();
        if (root == null) return;

        var panel = CreateRuntimePanel("PlacementExportIncludeMainModelPanel", root,
            new Vector2(430f, 190f), btnSaveProgress != null ? btnSaveProgress : btnLoadProgress);
        _progressVersionListPanel = panel.gameObject;
        CreateRuntimeText(panel, "Title", "是否附带主模型一起导出？", 20,
            TextAlignmentOptions.Left, new Rect(14, -14, 400, 32));
        CreateRuntimeText(panel, "Hint", "选择否时只导出当前归安记录中的石件.", 15,
            TextAlignmentOptions.Left, new Rect(14, -54, 400, 28));
        CreateRuntimeButton(panel, "Yes", "是", new Rect(190, -122, 92, 38),
            () => ExportPageVersion(pageIndex, timestamp, true));
        CreateRuntimeButton(panel, "No", "否", new Rect(292, -122, 92, 38),
            () => ExportPageVersion(pageIndex, timestamp, false));
    }

    private void RefreshProgressVersionListPanelIfOpen()
    {
        if (_progressVersionListPanel != null)
        {
            if (_progressPanelSelectedPageIndex >= 0)
                ShowPageProgressRecordsPanel(_progressPanelSelectedPageIndex, _progressPanelIsSaveMode, _progressPanelExportMode);
            else if (_progressPanelIsSaveMode)
                ShowSavePageListPanel();
            else
                ShowProgressVersionListPanel();
        }
    }

    private void DestroyProgressVersionListPanel()
    {
        if (_progressVersionListPanel != null)
            Destroy(_progressVersionListPanel);

        _progressVersionListPanel = null;
        _progressPanelIsSaveMode = false;
        _progressPanelSelectedPageIndex = -1;
        _progressPanelExportMode = false;
    }

}
