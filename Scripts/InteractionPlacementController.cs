// InteractionPlacementController_MeshSuspectTint_V2.cs
// 可直接替换版本：回到“MeshCollider 为主”的重叠检测。
// - 优先精判：当两侧 Collider 组合支持时，用 Physics.ComputePenetration
// - 无法精判：非凸 MeshCollider vs 非凸 MeshCollider 时，用 Bounds 相交作为“疑似重叠”
// - 一律二次确认：检测到（含疑似）重叠时，第一次点【确认归安】提示，第二次才允许强制归安
// - 提示方式：预览石件表面变红（OverlapTintHighlighter）；未重叠恢复正常
// - 状态栏文案按需求：
//   重叠：检测到石件重叠，【确认归安】需要再次确认
//   未重叠：未检测到石件重叠
//
// 依赖：OverlapTintHighlighter.cs（已在你工程中）
// 备注：本脚本保留你之前的“路线2 选点、键盘操控、Undo/Redo、快照保存/加载”等结构（按常见字段命名）。
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

public class InteractionPlacementController : MonoBehaviour
{
    // =========================
    // Fields / Headers
    // =========================
    private enum PlacementState { Idle, ChoosingPosition, ChoosingStone, PreviewManipulating, Placed }

    [Header("模型")]
    public Transform modelRootObject;      // ModelContainer
    public Camera modelCamera;

    [Header("ModelDisplay(RawImage)")]
    public RectTransform modelDisplayRect;
    public Canvas rootCanvas;
    public LayerMask modelRaycastMask;

    [Header("输入(路线2/Viewport)")]
    public float clickThresholdPixels = 10f;
    public bool ignorePointerOverUI = true;

    [Header("位置标记(可选)")]
    public Transform placementLocationMarker;

    [Header("石件配置(运行时填充)")]
    [Tooltip("该列表由运行时 OBJ 导入/加载逻辑填充;不要在 Inspector 手动配置.")]
    [HideInInspector]
    public List<StoneInfo> Stones = new List<StoneInfo>();

    [Header("UI 文本")]
    public TMP_Text txtStatus;
    public TMP_Text txtCoord;
    public TMP_Text txtRotation;
    public TMP_Text txtControls; // 操作提示栏(键位说明)

    [Header("操作提示显示")]
    [Tooltip("是否在独立的操作提示栏里显示键位说明(不写入状态栏)")]
    public bool showControlsHint = true;

    [Tooltip("仅在预览操控时显示操作提示;关闭则一直显示(只要 txtControls 有绑定)")]
    public bool showControlsOnlyDuringPreview = true;

    [Header("右侧列表")]
    public RectTransform rightListRoot;
    public GameObject listItemPrefab;

    [SerializeField]
    private StoneLoader stoneLoader;

    [Header("按钮(可选)")]
    public Button btnChoosePosition;
    public Button btnChooseStone;
    public Button btnConfirm;
    public Button btnCancelPreview;
    public Button btnUndo;
    public Button btnRedo;
    public Button btnSaveProgress;
    public Button btnLoadProgress;

    [Header("归安进度版本UI(运行时生成)")]
    [SerializeField] private TMP_FontAsset runtimeGeneratedUiFont;
    [SerializeField] private Vector2 progressVersionPanelSize = new Vector2(560f, 360f);
    [SerializeField] private Vector2 progressRemarkPanelSize = new Vector2(520f, 170f);
    [SerializeField] private float progressPanelMargin = 8f;

    [Header("图层")]
    public string stoneLayerName = "Model";

    [Header("MeshCollider(自动补齐)")]
    public bool autoAddMeshCollidersToStones = true;
    public bool stoneMeshColliderConvex = false;
    public bool skipAutoAddIfAnyColliderExists = true;

    [Header("行为")]
    public float previewSpawnOffsetY = 0.0f;

    [Header("操控坐标系")]
    public StoneManipulator.SpaceMode manipulationSpace = StoneManipulator.SpaceMode.ModelRoot;

    [Header("归安操控速度(检查器)")]
    public float manipBaseMoveSpeed = 0.05f;
    public float manipBaseRotateSpeedDeg = 10f;
    [Range(1.25f, 2.0f)] public float manipAccelRatio = 1.5f;
    [Range(0.01f, 0.75f)] public float manipDecelRatio = 0.25f;
    public bool liveUpdateManipSpeed = true;

    [Header("速度面板倍率(运行时)")]
    public SpeedControlPanelUI speedControlUI;     // 可手动拖引用;不拖也会自动找
    public bool useSpeedPanelMultiplier = true;    // 总开关

    private float _uiSpeedMultiplier = 1f;         // 来自滑条的倍率
    private bool _speedUIHooked = false;

    [Header("重叠检测(Mesh为主,疑似提醒)")]
    public bool enableLiveOverlapCheck = true;

    [Tooltip("检测间隔(秒).越小越实时,但更耗.")]
    public float overlapCheckInterval = 0.08f;

    [Tooltip("只在预览发生移动/旋转时检查")]
    public bool overlapCheckOnlyWhenMoved = true;


    public float overlapMoveEps = 0.0005f;
    public float overlapRotDegEps = 0.1f;

    [Tooltip("ComputePenetration 判定的最小穿透距离(容差).")]
    public float overlapMinPenetration = 0.0001f;

    [Tooltip("检测到重叠/疑似重叠时:第一次确认仅提示,第二次确认才允许强制归安")]
    public bool requireSecondConfirmWhenOverlap = true;

    [Header("重叠时表面变色")]
    public bool overlapTintPreview = true;
    public Color overlapTintColor = Color.red;

    [Header("归安后是否保持挂在 modelRoot 下")]
    public bool keepPlacedUnderModelRoot = true;

    [Header("返回主界面时隐藏已归安石件")]
    [Tooltip("当该页面被隐藏/禁用时,隐藏已归安石件(不撤销记录)")]
    public bool hidePlacedOnLeave = true;

    [Tooltip("当该页面重新可见时,显示已归安石件")]
    public bool showPlacedOnEnter = true;

    [Tooltip("如果页面不是 Disable,而是 CanvasGroup.alpha=0 等方式隐藏,也自动触发隐藏/恢复")]
    public bool autoHideWhenInvisible = true;

    // =========================
    private PlacementState _state = PlacementState.Idle;

    private StoneInfo _currentStone;
    private GameObject _previewInstance;
    private StoneManipulator _previewManipulator;
    private OverlapTintHighlighter _previewTint;
    private Coroutine _metadataLoadCoroutine;
    private bool _stoneLoadInProgress;

    private bool _hasSelectedPoint;

    // 只有点击了[石件选择]按钮后，才允许从右侧列表真正选石件
    private bool _stoneChooseArmed = false;
    private string _repeatUseConfirmStoneId;

    private Vector3 _selectedPointLocal;

    private PlacementLogService _logService;
    private PlacementPersistenceService _persistence;
    private InteractionCameraControlOverride _cameraControlOverride;

    private string _activeProgressVersionTimestamp;
    private string _activeProgressRemark;
    private GameObject _progressVersionListPanel;
    private GameObject _saveRemarkPanel;
    private TMP_InputField _saveRemarkInput;
    private const string RuntimeGeneratedUiFontGuid = "cdf58204525877b42ba7aaaad11a269f";

    // =========================
    // Overwrite guard: prevent accidental overwrite when snapshot exists on disk.
    // =========================
    private bool _progressResumedExplicitly = false;
    private bool _overwriteConfirmArmed = false;

    private readonly Dictionary<string, GameObject> spawnedById = new();

    // =========================
    // 点选撤销/恢复（已归安石件）
    // =========================
    private bool _pickPlacedToUndoMode = false;

    private struct PickedUndoEntry
    {
        public PlacementItemData data;
        public int index;
        public PickedUndoEntry(PlacementItemData d, int i) { data = d; index = i; }
    }

    // 点选撤销产生的“可恢复”栈（LIFO：最后一次点选撤销，最先恢复）
    private readonly Stack<PickedUndoEntry> _pickedUndoStack = new();

    private bool _placedVisible = true;

    private bool _preparedForLeave;
    private Canvas _myCanvas;
    private CanvasGroup _myCanvasGroup;

    // 重叠检测运行态
    private float _lastOverlapCheckTime;
    private Vector3 _lastOverlapLocalPos;
    private Quaternion _lastOverlapLocalRot = Quaternion.identity;

    private bool _isOverlapping;
    private bool _overlapConfirmArmed;
    private Vector3 _overlapArmedLocalPos;
    private Quaternion _overlapArmedLocalRot;

    // Base World（用于你底栏 world 显示稳定）
    private bool _hasBaseFrame;
    private Vector3 _baseRootPos;
    private Quaternion _baseRootRot;
    private Vector3 _baseRootScale;
    private Matrix4x4 _baseLocalToWorld;

    // 点击/拖拽判定
    private bool _mouseDown;
    private Vector2 _mouseDownPos;
    private bool _mouseDownInModelView;

    private void Awake()
    {
        AutoBindUiRefsIfNeeded();
        _logService = GetComponent<PlacementLogService>();
        _persistence = GetComponent<PlacementPersistenceService>();
        _cameraControlOverride = GetComponent<InteractionCameraControlOverride>();
        if (_cameraControlOverride == null)
            _cameraControlOverride = gameObject.AddComponent<InteractionCameraControlOverride>();

        CaptureBaseFrameOnce();

        _myCanvas = GetComponentInParent<Canvas>(true);
        _myCanvasGroup = GetComponentInParent<CanvasGroup>();

        BuildStoneList();
        SetState(PlacementState.Idle);
        SetStatusBase("准备就绪. 请先点击[位置选择].");
        RefreshControlsHintUI();
        HookSpeedUIIfNeeded();
    }

    private void OnEnable()
    {
        if (stoneLoader == null)
        {
            // 在启用时查找 StoneLoader 脚本
            stoneLoader = FindObjectOfType<StoneLoader>();
        }
        // 进入页面时：强制右侧回到列表模式，避免速度面板残留；并清理“石件选择门禁/选点”残留状态
        RestoreRightPanelToList();

        _stoneChooseArmed = false;
        _hasSelectedPoint = false;
        _stoneChooseArmed = false;
        _hasSelectedPoint = false;
        _currentStone = null;
        CancelPreviewInternal();



        // 加载所有石件数据
        RefreshStonesFromExternal();
        _preparedForLeave = false;
        AutoBindUiRefsIfNeeded();
        BuildStoneList();
        UpdateUI();
        if (showPlacedOnEnter) SetPlacedVisibility(true);
        RefreshControlsHintUI();
        HookSpeedUIIfNeeded();
        _cameraControlOverride?.Activate(modelCamera);

        ShowEnterHint();
    }

    // 加载所有石件模型并更新列表
    public void RefreshStonesFromExternal()
    {
        // 兜底：stoneLoader 没拖引用就自动找
        if (stoneLoader == null)
            stoneLoader = FindObjectOfType<StoneLoader>();

        if (stoneLoader == null)
        {
            Debug.LogError("RefreshStonesFromExternal: 找不到 StoneLoader(请确保场景里有挂载 StoneLoader 的物体)");
            return;
        }

        if (_metadataLoadCoroutine != null)
            StopCoroutine(_metadataLoadCoroutine);

        _metadataLoadCoroutine = StartCoroutine(RefreshStonesFromExternalAsync());
    }

    private IEnumerator RefreshStonesFromExternalAsync()
    {
        Stones.Clear();
        BuildStoneList();
        SetStatusBase("正在后台读取石件数据库...");

        List<StoneInfo> loaded = null;
        Exception loadError = null;
        yield return stoneLoader.QueryAllStoneMetasAsync(
            result => loaded = result,
            error => loadError = error);

        _metadataLoadCoroutine = null;

        if (loadError != null)
        {
            SetStatusBase("石件数据库读取失败: " + loadError.Message);
            yield break;
        }

        if (loaded != null)
            Stones.AddRange(loaded);

        BuildStoneList();
        SetStatusBase(Stones.Count > 0
            ? $"石件列表加载完成,共 {Stones.Count} 件."
            : "石件列表为空,请检查数据库和模型路径.");
    }

    public Sprite GetStoneThumbnailSprite(StoneInfo stone)
    {
        if (stoneLoader == null) stoneLoader = FindObjectOfType<StoneLoader>();
        return stoneLoader != null ? stoneLoader.GetThumbnailSprite(stone) : null;
    }

    private void ClearRepeatUseConfirm()
    {
        _repeatUseConfirmStoneId = null;
    }

    private bool IsStoneUsed(StoneInfo stone)
    {
        if (stone == null || string.IsNullOrEmpty(stone.Id)) return false;
        if (_logService == null || _logService.PlacedItems == null) return false;

        foreach (var item in _logService.PlacedItems)
        {
            if (item != null && item.stoneId == stone.Id)
                return true;
        }

        return false;
    }



    private void OnDisable()
    {
        RestoreRightPanelToList();

        // ① 先解除速度面板事件订阅，避免下次启用时重复订阅/泄漏
        UnhookSpeedUI();

        // ✅离开时退出“点选撤销”模式
        _pickPlacedToUndoMode = false;
        ClearRepeatUseConfirm();
        DestroyProgressVersionListPanel();
        DestroySaveRemarkPanel();
        _cameraControlOverride?.Deactivate();

        // ② 保留你原来的逻辑
        if (hidePlacedOnLeave) PrepareForLeaveIfNeeded();
    }

    private void LateUpdate()
    {
        if (!autoHideWhenInvisible) return;

        if (!_preparedForLeave && !IsPageVisible())
        {
            if (hidePlacedOnLeave) PrepareForLeaveIfNeeded();
        }
        else if (_preparedForLeave && IsPageVisible())
        {
            _preparedForLeave = false;
            if (showPlacedOnEnter) SetPlacedVisibility(true);
            RefreshControlsHintUI();
            _cameraControlOverride?.Activate(modelCamera);
        }
    }

    private bool IsPageVisible()
    {
        if (!gameObject.activeInHierarchy) return false;
        if (_myCanvas != null && !_myCanvas.enabled) return false;
        if (_myCanvasGroup != null && _myCanvasGroup.alpha <= 0.001f) return false;
        return true;
    }

    private void PrepareForLeaveIfNeeded()
    {
        if (_preparedForLeave) return;
        _preparedForLeave = true;

        // 取消预览，避免带到主界面
        CancelPreviewInternal();
        _cameraControlOverride?.Deactivate();

        // 隐藏已归安（不撤销记录）
        SetPlacedVisibility(false);

        RefreshControlsHintUI();
    }

    // 如果页面切换系统能在“离开时”调用一个事件，可直接绑定这个
    public void UI_OnLeavePage()
    {
        RestoreRightPanelToList();


        _stoneChooseArmed = false;
        _hasSelectedPoint = false;
        ClearRepeatUseConfirm();
        DestroyProgressVersionListPanel();
        DestroySaveRemarkPanel();
        // ✅离开页面时退出“点选撤销”模式，并恢复右侧列表（防残留）
        _pickPlacedToUndoMode = false;
        RestoreRightPanelAfterConfirm();
        _cameraControlOverride?.Deactivate();

        if (hidePlacedOnLeave) PrepareForLeaveIfNeeded();
    }


    private void Update()
    {
        if (HandleSaveRemarkInputShortcuts())
            return;

        // 点击/拖拽区分
        if (Input.GetMouseButtonDown(0))
        {
            _mouseDown = true;
            _mouseDownPos = Input.mousePosition;
            _mouseDownInModelView = IsScreenPosInModelView(_mouseDownPos);
        }

        if (Input.GetMouseButtonUp(0) && _mouseDown)
        {
            var upPos = (Vector2)Input.mousePosition;
            bool isClick = (upPos - _mouseDownPos).sqrMagnitude <= clickThresholdPixels * clickThresholdPixels;

            bool overUI = ignorePointerOverUI && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

            if (!overUI && isClick && _mouseDownInModelView)
            {
                if (_state == PlacementState.ChoosingPosition)
                    TryPickPosition(upPos);

                // ✅点选撤销模式：点击已归安石件进行撤销
                else if (_pickPlacedToUndoMode && _state == PlacementState.Placed)
                    TryPickPlacedStone(upPos);
            }

            _mouseDown = false;
        }

        if (_previewManipulator != null && _state == PlacementState.PreviewManipulating)
        {
            if (liveUpdateManipSpeed) ApplyManipulatorSpeed(_previewManipulator);
        }

        UpdateLiveOverlapCheck();
        UpdateBottomBar();
    }

    // =========================
    // UI 入口
    // =========================
    // =========================
    // Overwrite guard helpers
    // =========================
    private void ClearOverwriteGuard()
    {
        _overwriteConfirmArmed = false;
    }

    private bool HasAnyInMemoryProgress()
    {
        if (spawnedById != null && spawnedById.Count > 0) return true;
        if (_logService == null) return false;

        var placed = _logService.PlacedItems;
        if (placed == null) return false;

        if (placed is System.Collections.ICollection col) return col.Count > 0;

        foreach (var _ in placed) return true;
        return false;
    }

    private bool HasAnySnapshotOnDisk(out int count)
    {
        count = 0;
        if (_persistence == null) return false;
        var versions = _persistence.GetProgressVersions(migrateLegacy: true);
        count = versions != null ? versions.Count : 0;
        return count > 0;
    }

    private bool TryGetLatestProgressVersion(out PlacementProgressVersionInfo version)
    {
        version = null;
        if (_persistence == null) return false;

        var versions = _persistence.GetProgressVersions(migrateLegacy: true);
        if (versions == null || versions.Count == 0) return false;

        version = versions[0];
        return version != null;
    }

    // 进入二级页面时的引导提示：有进度 -> 提示恢复；无进度 -> 提示选点
    private void ShowEnterHint()
    {
        // 如果已经在预览/已选点流程里，就别覆盖提示
        if (_previewInstance != null) return;
        if (_hasSelectedPoint) return;

        bool hasInMemory = HasAnyInMemoryProgress();
        bool hasDisk = TryGetLatestProgressVersion(out var latestVersion);

        if (hasInMemory || hasDisk)
        {
            // 统一引导：优先提示恢复（避免用户误以为要从头开始）
            if (hasDisk)
                SetStatusBase($"已检测到最新进度:{latestVersion.snapshotFileName},备注:{latestVersion.remark}");
            else
                SetStatusBase("检测到已有归安石件,请点击[恢复进度]继续.若要重新开始再点[位置选择].");
        }
        else
        {
            SetStatusBase("准备就绪,请点击[位置选择](Step1).");
        }
    }

    private bool GuardOverwriteBeforeChoosePosition()
    {
        if (_progressResumedExplicitly) return false;

        // If in-memory already has progress, treat as resumed (continuing this session).
        if (HasAnyInMemoryProgress())
        {
            _progressResumedExplicitly = true;
            _overwriteConfirmArmed = false;
            return false;
        }

        if (!TryGetLatestProgressVersion(out var latestVersion)) return false;

        if (!_overwriteConfirmArmed)
        {
            _overwriteConfirmArmed = true;
            SetStatusBase($"已检测到最新进度:{latestVersion.snapshotFileName},备注:{latestVersion.remark}.再次点击[位置选择]继续,或先点击[恢复归安进程].");
            return true;
        }

        _overwriteConfirmArmed = false;
        _progressResumedExplicitly = true;
        return false;
    }

    public void UI_BeginChoosePosition()
    {
        RestoreRightPanelToList();


        _stoneChooseArmed = false;
        ClearRepeatUseConfirm();
        if (GuardOverwriteBeforeChoosePosition()) return;
        _progressResumedExplicitly = true;
        ClearOverwriteGuard();

        SetPlacedVisibility(true);
        CancelPreviewInternal();
        _currentStone = null;
        _hasSelectedPoint = false;

        SetState(PlacementState.ChoosingPosition);
        SetStatusBase("Step1: 请在主模型画面上点击选择位置.");
    }

    public void UI_BeginChooseStone()
    {
        ClearOverwriteGuard();
        ClearRepeatUseConfirm();
        SetPlacedVisibility(true);
        if (!_hasSelectedPoint)
        {
            SetStatusBase("请先完成 Step1: 位置选择.");
            return;
        }


        _stoneChooseArmed = true;
        CancelPreviewInternal();
        SetState(PlacementState.ChoosingStone);
        SetStatusBase("Step2: 请从右侧列表选择石件.");
    }

    public void UI_ConfirmPlacement()
    {
        ClearOverwriteGuard();
        ConfirmPlacement();

        // 只有真正确认成功时（ConfirmPlacement 内部 SetState(Placed)）才恢复右侧列表
        if (_state == PlacementState.Placed)
            RestoreRightPanelAfterConfirm();
    }

    private void RestoreRightPanelAfterConfirm()
    {
        // 归安确认成功后：右侧回到列表模式
        RestoreRightPanelToList();
    }

    // =========================
    // 右侧面板：由 Controller 统一控制“何时显示速度面板”
    // 规则：只有在成功选中石件并进入预览操控(PreviewManipulating)后才显示
    // =========================
    [Header("右侧速度面板显示控制(Controller统一管理)")]
    [SerializeField] private string rightSpeedPanelName = "SpeedControlPanel";

    [Tooltip("显示速度面板时是否禁用 ScrollRect(避免滚动抢输入)")]
    [SerializeField] private bool disableScrollRectWhenSpeedPanelShown = true;

    private void ShowRightSpeedPanel()
    {
        if (rightListRoot == null) return;

        var scrollRect = rightListRoot.GetComponentInParent<ScrollRect>(true);
        if (scrollRect == null) return;

        var viewport = scrollRect.viewport != null
            ? scrollRect.viewport
            : scrollRect.transform.Find("Viewport") as RectTransform;

        if (viewport == null) return;

        // 1) 隐藏列表 Content
        if (scrollRect.content != null)
            scrollRect.content.gameObject.SetActive(false);

        // 2) 显示速度面板（Viewport 下与 Content 同级）
        Transform speedPanelTr = viewport.Find(rightSpeedPanelName);

        // 兜底：按组件找（避免命名/层级微调导致找不到）
        if (speedPanelTr == null)
        {
            var sp = viewport.GetComponentInChildren<SpeedControlPanelUI>(true);
            if (sp != null) speedPanelTr = sp.transform;
        }

        if (speedPanelTr != null)
        {
            speedPanelTr.gameObject.SetActive(true);
            speedPanelTr.SetAsLastSibling();
        }

        // 3) 可选：禁用滚动
        if (disableScrollRectWhenSpeedPanelShown)
            scrollRect.enabled = false;
    }

    /// <summary>
    /// 右侧回到列表模式：
    /// - 显示 Content（列表）
    /// - 隐藏 SpeedControlPanel
    /// - 恢复 ScrollRect.enabled
    /// </summary>
    private void RestoreRightPanelToList()
    {
        if (rightListRoot == null) return;

        var scrollRect = rightListRoot.GetComponentInParent<UnityEngine.UI.ScrollRect>(true);
        if (scrollRect == null) return;

        var viewport = scrollRect.viewport != null
            ? scrollRect.viewport
            : scrollRect.transform.Find("Viewport") as RectTransform;

        if (viewport == null) return;

        // 1) 显示列表 Content
        if (scrollRect.content != null)
        {
            scrollRect.content.gameObject.SetActive(true);
        }
        else
        {
            var contentTr = viewport.Find("Content");
            if (contentTr != null) contentTr.gameObject.SetActive(true);
        }

        // 2) 隐藏速度面板
        Transform speedPanelTr = viewport.Find(rightSpeedPanelName);
        if (speedPanelTr == null)
        {
            var sp = viewport.GetComponentInChildren<SpeedControlPanelUI>(true);
            if (sp != null) speedPanelTr = sp.transform;
        }

        if (speedPanelTr != null)
            speedPanelTr.gameObject.SetActive(false);

        // 3) 恢复滚动
        scrollRect.enabled = true;
    }

    public void UI_CancelPreview()
    {
        RestoreRightPanelToList();

        ClearOverwriteGuard();
        ClearRepeatUseConfirm();
        CancelPreviewInternal();
        _currentStone = null;

        _stoneChooseArmed = _hasSelectedPoint;
        SetState(_hasSelectedPoint ? PlacementState.ChoosingStone : PlacementState.Idle);
        SetStatusBase("已取消当前归安预览.");
    }

    // 【撤销已归安石件】按钮：改为“点选撤销”逻辑（进入/退出点选模式）
    public void UI_Undo()
    {
        ClearOverwriteGuard();
        ClearRepeatUseConfirm();
        // 仅在已归安状态允许点选撤销（避免在预览/选点阶段误触）
        if (_state != PlacementState.Placed)
        {
            SetStatusBase("点选撤销仅在[已归安]状态可用.请先完成归安确认.");
            return;
        }

        if (spawnedById.Count <= 0)
        {
            SetStatusBase("当前没有已归安石件可撤销.");
            return;
        }

        _pickPlacedToUndoMode = !_pickPlacedToUndoMode;

        SetStatusBase(_pickPlacedToUndoMode
            ? "点选撤销:请在主模型画面点击一个[已归安石件]进行撤销."
            : "已退出点选撤销模式.");
    }

    // 【恢复已撤销石件】按钮：改为“恢复上一步点选撤销”
    public void UI_Redo() => RedoPickedUndo();

    public void UI_SaveProgress()
    {
        ClearOverwriteGuard();
        ClearRepeatUseConfirm();
        DestroyProgressVersionListPanel();
        ShowSaveRemarkPanel();
    }

    public void UI_LoadProgress()
    {
        RestoreRightPanelToList();


        _stoneChooseArmed = false;
        _hasSelectedPoint = false;
        ClearOverwriteGuard();
        ClearRepeatUseConfirm();
        _pickPlacedToUndoMode = false;
        DestroySaveRemarkPanel();
        ShowProgressVersionListPanel();
    }

private StoneLoader GetStoneLoader()
    {
        if (stoneLoader != null) return stoneLoader;
        stoneLoader = FindObjectOfType<StoneLoader>();
        return stoneLoader;
    }

    // =========================
    // 列表回调
    // =========================
    public void SelectStone(StoneInfo stone)
    {
        if (_stoneLoadInProgress)
        {
            SetStatusBase("已有石件正在加载,请稍候...");
            return;
        }

        // ✅硬门禁：必须先点击[石件选择](Step2)，才允许从右侧列表真正选石件
        if (!_stoneChooseArmed)
        {
            SetStatusBase("请先点击[石件选择](Step2)后再从右侧列表选择石件.");
            return;
        }

        // ✅状态门禁：非石件选择/预览阶段不允许选石件
        if (_state != PlacementState.ChoosingStone && _state != PlacementState.PreviewManipulating)
        {
            SetStatusBase("当前不是石件选择状态,请先点击[石件选择](Step2).");
            return;
        }

        if (!_hasSelectedPoint)
        {
            SetStatusBase("请先选择位置(Step1).");
            return;
        }

        bool stoneUsed = IsStoneUsed(stone);
        if (stoneUsed)
        {
            string stoneId = stone != null ? stone.Id : null;
            if (_repeatUseConfirmStoneId != stoneId)
            {
                _repeatUseConfirmStoneId = stoneId;
                SetStatusBase("该石件已归安过,如需重复使用请再次点击确认.");
                return;
            }

            ClearRepeatUseConfirm();
        }
        else
        {
            ClearRepeatUseConfirm();
        }

        _currentStone = stone;

        // ✅关键：点到某个石件才加载 OBJ
        if (_currentStone != null && _currentStone.Prefab == null)
        {
            var loader = GetStoneLoader();
            if (loader == null)
            {
                SetStatusBase("找不到 StoneLoader(请确保场景里有挂载 StoneLoader 的物体)");
                return;
            }

            _stoneLoadInProgress = true;
            StartCoroutine(LoadStoneAndCreatePreviewAsync(_currentStone, loader));
            return;
        }

        CompleteStoneSelection();
    }

    private IEnumerator LoadStoneAndCreatePreviewAsync(StoneInfo stone, StoneLoader loader)
    {
        GameObject prefab = null;
        Exception loadError = null;

        yield return loader.EnsurePrefabLoadedAsync(
            stone,
            result => prefab = result,
            (progress, stage) =>
            {
                int percent = Mathf.RoundToInt(Mathf.Clamp01(progress) * 100f);
                SetStatusBase($"{stage} {percent}%");
            },
            error => loadError = error);

        _stoneLoadInProgress = false;

        if (loadError != null || prefab == null)
        {
            SetStatusBase("石件加载失败: " + (loadError?.Message ?? "未知错误"));
            yield break;
        }

        if (_currentStone != stone || !_stoneChooseArmed || !_hasSelectedPoint)
        {
            SetStatusBase("石件已载入缓存,但当前选择流程已取消.");
            yield break;
        }

        CompleteStoneSelection();
    }

    private void CompleteStoneSelection()
    {
        CreatePreviewAtSelectedPoint();
        if (_previewInstance == null)
        {
            SetStatusBase("石件预览创建失败(请检查 Prefab 是否为空 / modelRootObject 是否设置).");
            return;
        }

        EnablePreviewManipulation(true);

        // ✅只有在“成功选中石件并进入预览操控”时，才显示右侧速度面板
        ShowRightSpeedPanel();

        SetState(PlacementState.PreviewManipulating);
        RefreshOverlapStatus(force: true);
    }

    // =========================
    // Stone List UI
    // =========================
    private void BuildStoneList()
    {
        if (rightListRoot == null || listItemPrefab == null) return;

        foreach (Transform c in rightListRoot)
            Destroy(c.gameObject);

        if (Stones == null || Stones.Count == 0) return;

        foreach (var stone in Stones)
        {
            // 只跳过空对象，不跳过 Prefab=null
            if (stone == null) continue;

            var go = Instantiate(listItemPrefab, rightListRoot);
            var item = go.GetComponent<StoneListItem>();
            if (item != null) item.Bind(stone, this, IsStoneUsed(stone));
        }
    }

    private void HookSpeedUIIfNeeded()
    {
        if (!useSpeedPanelMultiplier) return;
        if (_speedUIHooked) return;

        // 1) 优先用 Inspector 手动拖的
        if (speedControlUI == null)
        {
            // 2) 优先从右侧列表所在的 ScrollRect -> Viewport 下找
            if (rightListRoot != null)
            {
                var scroll = rightListRoot.GetComponentInParent<ScrollRect>(true);
                if (scroll != null && scroll.viewport != null)
                    speedControlUI = scroll.viewport.GetComponentInChildren<SpeedControlPanelUI>(true);
            }

            // 3) 兜底：全场景找（包含 inactive）
            if (speedControlUI == null)
                speedControlUI = FindObjectOfType<SpeedControlPanelUI>(true);
        }

        if (speedControlUI == null) return;

        speedControlUI.OnSpeedChanged += HandleSpeedChanged;
        _speedUIHooked = true;

        // 初始化一次：让倍率立即生效
        HandleSpeedChanged(speedControlUI.Speed01, speedControlUI.Multiplier);
    }

    private void UnhookSpeedUI()
    {
        if (!_speedUIHooked) return;
        if (speedControlUI != null)
            speedControlUI.OnSpeedChanged -= HandleSpeedChanged;
        _speedUIHooked = false;
    }

    private void HandleSpeedChanged(float speed01, float multiplier)
    {
        _uiSpeedMultiplier = Mathf.Max(0f, multiplier);

        // 如果正在预览操控中：立即刷新操控器速度（不等下一帧）
        if (_previewManipulator != null && _state == PlacementState.PreviewManipulating)
            ApplyManipulatorSpeed(_previewManipulator);
    }

    // =========================
    // Base World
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

        // ✅预览结束后应回到右侧列表（速度面板只在预览操控时显示）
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
    // 重叠检测（Mesh为主，疑似提醒）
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
        // ComputePenetration 对 MeshCollider 有限制：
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

                    // 快速筛：Bounds 不相交 => 一定不碰
                    if (!ab.Intersects(b.bounds)) continue;

                    // 如果能精判，则用 ComputePenetration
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
                        // 无法精判（非凸 Mesh vs 非凸 Mesh）：把 Bounds 相交当作“疑似重叠”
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
                SetStatusBase("检测到石件重叠,[确认归安]需要再次确认");
            else
                SetStatusBase("未检测到石件重叠");
        }
        else
        {
            // 非预览状态：不强制显示重叠文案（保持之前的流程提示）
            // 这里不做额外输出，避免干扰
        }
    }

    // =========================
    // Confirm / Undo / Redo / Snapshot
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

    private RectTransform GetDynamicUiRoot()
    {
        Canvas canvas = rootCanvas != null ? rootCanvas : GetComponentInParent<Canvas>(true);
        if (canvas == null) return transform as RectTransform;
        return canvas.transform as RectTransform;
    }

    private RectTransform CreateRuntimePanel(string name, RectTransform root, Vector2 size, Button anchorButton)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(root, false);

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = size;

        var img = go.GetComponent<Image>();
        img.color = new Color(0.08f, 0.08f, 0.08f, 0.94f);

        PlacePanelNearButton(rt, anchorButton, size);
        return rt;
    }

    private TMP_Text CreateRuntimeText(RectTransform parent, string name, string text, int fontSize, TextAlignmentOptions alignment, Rect rect)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);

        var rt = go.GetComponent<RectTransform>();
        ApplyTopLeftRect(rt, rect);

        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.text = text ?? "";
        tmp.fontSize = fontSize;
        tmp.alignment = alignment;
        tmp.color = Color.white;
        tmp.enableWordWrapping = false;
        tmp.overflowMode = TextOverflowModes.Ellipsis;

        var font = ResolveRuntimeGeneratedUiFont();
        if (font != null) tmp.font = font;

        return tmp;
    }

    private TMP_FontAsset ResolveRuntimeGeneratedUiFont()
    {
        if (runtimeGeneratedUiFont != null) return runtimeGeneratedUiFont;

#if UNITY_EDITOR
        string path = UnityEditor.AssetDatabase.GUIDToAssetPath(RuntimeGeneratedUiFontGuid);
        if (!string.IsNullOrEmpty(path))
            runtimeGeneratedUiFont = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
#endif

        return runtimeGeneratedUiFont;
    }

    public static bool IsTypingInTextInput()
    {
        if (EventSystem.current == null) return false;

        var go = EventSystem.current.currentSelectedGameObject;
        if (go == null) return false;

        var tmpInput = go.GetComponentInParent<TMP_InputField>();
        if (tmpInput != null) return tmpInput.isFocused || tmpInput.isActiveAndEnabled;

        var legacyInput = go.GetComponentInParent<InputField>();
        if (legacyInput != null) return legacyInput.isFocused || legacyInput.isActiveAndEnabled;

        return false;
    }

    private Button CreateRuntimeButton(RectTransform parent, string name, string text, Rect rect, Action onClick)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);

        var rt = go.GetComponent<RectTransform>();
        ApplyTopLeftRect(rt, rect);

        var image = go.GetComponent<Image>();
        image.color = new Color(0.22f, 0.22f, 0.22f, 1f);

        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        if (onClick != null) button.onClick.AddListener(() => onClick());

        CreateRuntimeText(rt, "Text", text, 18, TextAlignmentOptions.Center, new Rect(0, 0, rect.width, rect.height));
        return button;
    }

    private TMP_InputField CreateRemarkInput(RectTransform parent, Rect rect)
    {
        var go = new GameObject("RemarkInput", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Outline), typeof(TMP_InputField));
        go.transform.SetParent(parent, false);

        var rt = go.GetComponent<RectTransform>();
        ApplyTopLeftRect(rt, rect);

        var image = go.GetComponent<Image>();
        image.color = new Color(0.96f, 0.97f, 0.98f, 1f);

        var outline = go.GetComponent<Outline>();
        outline.effectColor = new Color(0.28f, 0.34f, 0.40f, 0.9f);
        outline.effectDistance = new Vector2(1f, -1f);

        var viewportGo = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
        viewportGo.transform.SetParent(go.transform, false);
        var viewport = viewportGo.GetComponent<RectTransform>();
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(12f, 6f);
        viewport.offsetMax = new Vector2(-12f, -6f);

        float textWidth = Mathf.Max(0f, rect.width - 24f);
        float textHeight = Mathf.Max(0f, rect.height - 12f);

        var placeholder = CreateRuntimeText(viewport, "Placeholder", "请输入备注说明", 18, TextAlignmentOptions.MidlineLeft, new Rect(0, 0, textWidth, textHeight));
        StretchToParent(placeholder.rectTransform);
        placeholder.color = new Color(0.34f, 0.38f, 0.42f, 0.72f);
        placeholder.overflowMode = TextOverflowModes.Masking;

        var text = CreateRuntimeText(viewport, "Text", "", 18, TextAlignmentOptions.MidlineLeft, new Rect(0, 0, textWidth, textHeight));
        StretchToParent(text.rectTransform);
        text.color = new Color(0.08f, 0.09f, 0.10f, 1f);
        text.overflowMode = TextOverflowModes.Masking;

        var input = go.GetComponent<TMP_InputField>();
        input.targetGraphic = image;
        input.textViewport = viewport;
        input.textComponent = text;
        input.placeholder = placeholder;
        input.contentType = TMP_InputField.ContentType.Standard;
        input.inputType = TMP_InputField.InputType.Standard;
        input.keyboardType = TouchScreenKeyboardType.Default;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.characterLimit = 80;
        input.richText = false;
        input.resetOnDeActivation = false;
        input.restoreOriginalTextOnEscape = false;
        input.shouldHideMobileInput = true;
        input.customCaretColor = true;
        input.caretColor = new Color(0.05f, 0.10f, 0.18f, 1f);
        input.selectionColor = new Color(0.20f, 0.45f, 0.85f, 0.35f);
        input.caretWidth = 2;

        input.transition = Selectable.Transition.ColorTint;
        var colors = input.colors;
        colors.normalColor = new Color(0.96f, 0.97f, 0.98f, 1f);
        colors.highlightedColor = Color.white;
        colors.selectedColor = Color.white;
        colors.pressedColor = new Color(0.92f, 0.95f, 1f, 1f);
        colors.disabledColor = new Color(0.72f, 0.72f, 0.72f, 1f);
        input.colors = colors;
        return input;
    }

    private void StretchToParent(RectTransform rt)
    {
        if (rt == null) return;

        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private void CreateVersionScrollList(RectTransform panel, Rect rect, List<PlacementProgressVersionInfo> versions)
    {
        var scrollGo = new GameObject("VersionScroll", typeof(RectTransform), typeof(ScrollRect));
        scrollGo.transform.SetParent(panel, false);
        var scrollRt = scrollGo.GetComponent<RectTransform>();
        ApplyTopLeftRect(scrollRt, rect);

        var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Mask));
        viewportGo.transform.SetParent(scrollGo.transform, false);
        var viewport = viewportGo.GetComponent<RectTransform>();
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = Vector2.zero;
        viewport.offsetMax = Vector2.zero;
        viewportGo.GetComponent<Image>().color = new Color(0.04f, 0.04f, 0.04f, 0.85f);
        viewportGo.GetComponent<Mask>().showMaskGraphic = true;

        var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        contentGo.transform.SetParent(viewportGo.transform, false);
        var content = contentGo.GetComponent<RectTransform>();
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = new Vector2(0f, versions.Count * 54f);

        var layout = contentGo.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(6, 6, 6, 6);
        layout.spacing = 6f;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;

        var fitter = contentGo.GetComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var scroll = scrollGo.GetComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;

        for (int i = 0; i < versions.Count; i++)
        {
            var version = versions[i];
            var itemGo = new GameObject("VersionItem", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
            itemGo.transform.SetParent(content, false);

            var itemRt = itemGo.GetComponent<RectTransform>();
            itemRt.sizeDelta = new Vector2(0f, 52f);

            var layoutElement = itemGo.GetComponent<LayoutElement>();
            layoutElement.preferredHeight = 52f;
            layoutElement.minHeight = 52f;

            var image = itemGo.GetComponent<Image>();
            image.color = (version.timestamp == _activeProgressVersionTimestamp)
                ? new Color(0.18f, 0.28f, 0.32f, 1f)
                : new Color(0.13f, 0.13f, 0.13f, 1f);

            var button = itemGo.GetComponent<Button>();
            button.targetGraphic = image;

            string ts = version.timestamp;
            button.onClick.AddListener(() => LoadSnapshotNow(ts));

            string label = $"{version.snapshotFileName}\n备注:{version.remark}";
            var text = CreateRuntimeText(itemRt, "Text", label, 16, TextAlignmentOptions.Left, new Rect(10, -6, progressVersionPanelSize.x - 52, 44));
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
        }
    }

    private void ApplyTopLeftRect(RectTransform rt, Rect rect)
    {
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(rect.x, rect.y);
        rt.sizeDelta = new Vector2(rect.width, rect.height);
    }

    private void PlacePanelNearButton(RectTransform panel, Button anchorButton, Vector2 size)
    {
        RectTransform root = panel.parent as RectTransform;
        if (root == null)
        {
            panel.anchoredPosition = Vector2.zero;
            return;
        }

        Rect rootRect = root.rect;
        float x = rootRect.xMin + progressPanelMargin;
        float y = rootRect.yMax - progressPanelMargin;

        if (anchorButton != null)
        {
            RectTransform anchorRt = anchorButton.GetComponent<RectTransform>();
            if (anchorRt != null && TryGetRectInRoot(root, anchorRt, out var anchorRect))
            {
                x = anchorRect.xMax + progressPanelMargin;
                y = anchorRect.yMax;

                if (x + size.x > rootRect.xMax - progressPanelMargin)
                    x = anchorRect.xMin - size.x - progressPanelMargin;
            }
        }

        x = Mathf.Clamp(x, rootRect.xMin + progressPanelMargin, rootRect.xMax - size.x - progressPanelMargin);
        y = Mathf.Clamp(y, rootRect.yMin + size.y + progressPanelMargin, rootRect.yMax - progressPanelMargin);
        panel.anchoredPosition = new Vector2(x, y);
    }

    private bool TryGetRectInRoot(RectTransform root, RectTransform target, out Rect rect)
    {
        rect = default;
        if (root == null || target == null) return false;

        Camera eventCam = GetCanvasEventCamera();
        Vector3[] corners = new Vector3[4];
        target.GetWorldCorners(corners);

        if (!TryWorldToRootLocal(root, corners[0], eventCam, out var bl)) return false;
        if (!TryWorldToRootLocal(root, corners[2], eventCam, out var tr)) return false;

        rect = Rect.MinMaxRect(bl.x, bl.y, tr.x, tr.y);
        return true;
    }

    private bool TryWorldToRootLocal(RectTransform root, Vector3 world, Camera eventCam, out Vector2 local)
    {
        Vector2 screen = RectTransformUtility.WorldToScreenPoint(eventCam, world);
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, eventCam, out local);
    }

    private Camera GetCanvasEventCamera()
    {
        Canvas canvas = rootCanvas != null ? rootCanvas : GetComponentInParent<Canvas>(true);
        if (canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay) return null;
        return canvas.worldCamera != null ? canvas.worldCamera : Camera.main;
    }


    // =========================
    // UI 自动绑定（防止替换脚本后 Inspector 引用丢失）
    // =========================
    private void AutoBindUiRefsIfNeeded()
    {
        // 状态栏
        if (txtStatus == null)
        {
            // 优先按名字找：Status / status
            var all = GameObject.FindObjectsOfType<TMP_Text>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && string.Equals(all[i].gameObject.name, "Status", StringComparison.OrdinalIgnoreCase))
                {
                    txtStatus = all[i];
                    break;
                }
            }
        }

        // 坐标栏（可选）
        if (txtCoord == null)
        {
            var all = GameObject.FindObjectsOfType<TMP_Text>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && string.Equals(all[i].gameObject.name, "Coord", StringComparison.OrdinalIgnoreCase))
                {
                    txtCoord = all[i];
                    break;
                }
            }
        }

        // 旋转栏（可选）
        if (txtRotation == null)
        {
            var all = GameObject.FindObjectsOfType<TMP_Text>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && string.Equals(all[i].gameObject.name, "Rotation", StringComparison.OrdinalIgnoreCase))
                {
                    txtRotation = all[i];
                    break;
                }
            }
        }


        // 操作提示栏（可选）
        if (txtControls == null)
        {
            var all = GameObject.FindObjectsOfType<TMP_Text>(true);
            for (int i = 0; i < all.Length; i++)
            {
                var t = all[i];
                if (t == null) continue;
                var n = t.gameObject.name;
                if (string.IsNullOrEmpty(n)) continue;

                if (n.IndexOf("Control", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Hint", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.Contains("操作") || n.Contains("提示"))
                {
                    txtControls = t;
                    break;
                }
            }
        }

    }

    // =========================
    // 已归安石件显示/隐藏
    // =========================
    private void SetPlacedVisibility(bool visible)
    {
        _placedVisible = visible;

        foreach (var kv in spawnedById)
        {
            var go = kv.Value;
            if (go == null) continue;
            go.SetActive(visible);
        }

        // 预览件不属于已归安集合，这里不动预览
    }

    // 返回主界面（提供多个别名，便于 Unity 按钮事件继续工作）
    public void UI_BackToHome() => BackToHome();
    public void UI_ReturnHome() => BackToHome();
    public void UI_BackToMain() => BackToHome();
    public void BackToHome()
    {
        if (hidePlacedOnLeave) PrepareForLeaveIfNeeded();
    }

    public bool CanChooseCameraPivot()
    {
        if (_previewInstance != null) return false;
        if (_hasSelectedPoint) return false;

        return _state != PlacementState.ChoosingPosition &&
               _state != PlacementState.ChoosingStone &&
               _state != PlacementState.PreviewManipulating;
    }

    private void RefreshControlsHintUI()
    {
        if (txtControls == null) return;

        if (!showControlsHint)
        {
            txtControls.text = "";
            return;
        }

        bool shouldShow = !showControlsOnlyDuringPreview ||
                          (_state == PlacementState.PreviewManipulating && _previewInstance != null);

        txtControls.gameObject.SetActive(shouldShow);

        if (shouldShow)
            txtControls.text = "";
        else
            txtControls.text = "";
    }


    // =========================
    // UI/状态
    // =========================
    private void SetState(PlacementState s)
    {
        _state = s;
        UpdateUI();
        RefreshControlsHintUI();
    }

    private void UpdateUI()
    {
        if (btnChooseStone != null) btnChooseStone.interactable = _hasSelectedPoint;
        if (btnConfirm != null) btnConfirm.interactable = (_previewInstance != null && _currentStone != null);
        if (btnCancelPreview != null) btnCancelPreview.interactable = (_previewInstance != null);

        // ⚠️ 这两个按钮现在被你改成“点选撤销/恢复点选撤销”，不再使用 _logService 的 Undo/Redo 计数
        if (btnUndo != null) btnUndo.interactable = (_state == PlacementState.Placed && spawnedById.Count > 0);
        if (btnRedo != null) btnRedo.interactable = (_pickedUndoStack.Count > 0);
    }

    private void SetStatusBase(string msg)
    {
        if (txtStatus == null) AutoBindUiRefsIfNeeded();
        if (txtStatus != null) txtStatus.text = msg ?? "";
        else if (!string.IsNullOrEmpty(msg)) Debug.Log("[Placement] " + msg);
    }
}
