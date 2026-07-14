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

public partial class InteractionPlacementController : MonoBehaviour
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
