// InteractionPlacementController_MeshSuspectTint_V2.cs
// 可直接替换版本:回到"MeshCollider 为主"的重叠检测.
// - 优先精判:当两侧 Collider 组合支持时,用 Physics.ComputePenetration
// - 无法精判:非凸 MeshCollider vs 非凸 MeshCollider 时,用 Bounds 相交作为"疑似重叠"
// - 一律二次确认:检测到(含疑似)重叠时,第一次点[确认归安]提示,第二次才允许强制归安
// - 提示方式:预览石件表面变红(OverlapTintHighlighter);未重叠恢复正常
// - 状态栏文案按需求:
//   重叠:检测到石件重叠,[确认归安]需要再次确认
//   未重叠:未检测到石件重叠
//
// 依赖:OverlapTintHighlighter.cs(已在你工程中)
// 备注:本脚本保留你之前的"路线2 选点,键盘操控,Undo/Redo,快照保存/加载"等结构(按常见字段命名).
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

    [Header("模型显示图像")]
    public RectTransform modelDisplayRect;
    public Canvas rootCanvas;
    public LayerMask modelRaycastMask;

    [Header("模型视口输入")]
    public float clickThresholdPixels = 10f;
    public bool ignorePointerOverUI = true;

    [Header("位置标记(可选)")]
    public Transform placementLocationMarker;

    [Header("石件配置(运行时填充)")]
    [Tooltip("该列表由运行时模型导入和加载逻辑填充;不要在检查器中手动配置.")]
    [HideInInspector]
    public List<StoneInfo> Stones = new List<StoneInfo>();

    [Header("界面文本")]
    public TMP_Text txtStatus;
    public TMP_Text txtCoord;
    public TMP_Text txtRotation;
    public TMP_Text txtControls; // 操作提示栏(键位说明)

    [Header("操作提示显示")]
    [Tooltip("是否在独立的操作提示栏里显示键位说明(不写入状态栏).")]
    public bool showControlsHint = true;

    [Tooltip("仅在预览操控时显示操作提示;关闭后将一直显示.")]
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

    [Header("归安进度版本界面(运行时生成)")]
    [InspectorName("运行时界面字体")]
    [SerializeField] private TMP_FontAsset runtimeGeneratedUiFont;
    [InspectorName("版本列表面板尺寸")]
    [SerializeField] private Vector2 progressVersionPanelSize = new Vector2(560f, 360f);
    [InspectorName("备注输入面板尺寸")]
    [SerializeField] private Vector2 progressRemarkPanelSize = new Vector2(520f, 170f);
    [InspectorName("面板边距")]
    [SerializeField] private float progressPanelMargin = 8f;

    [Header("页面级全局归安保存")]
    [Tooltip("用于解析页面名称及当前交互归安控制器所属的页面序号.")]
    [InspectorName("页面管理器")]
    [SerializeField] private UIPageManager pageManager;
    [Tooltip("按页面配置保存和恢复层级.页面序号对应页面管理器中页面列表的下标.")]
    [InspectorName("页面归安配置列表")]
    [SerializeField] private List<PageProgressRootBinding> pageProgressRoots = new List<PageProgressRootBinding>
    {
        new PageProgressRootBinding { pageIndex = 3 }
    };
    [InspectorName("归安记录根目录")]
    [SerializeField] private string pagePlacementRecordsRoot = @"E:\Stone_components\StonePlacementRecords";
    [InspectorName("格式化记录文件")]
    [SerializeField] private bool pageProgressPrettyJson = true;

    [Header("图层")]
    public string stoneLayerName = "Model";

    [Header("网格碰撞体(自动补齐)")]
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

    [Header("重叠检测(以网格为主,疑似时提醒)")]
    public bool enableLiveOverlapCheck = true;

    [Tooltip("检测间隔,单位为秒.数值越小越实时,但消耗越高.")]
    public float overlapCheckInterval = 0.08f;

    [Tooltip("只在预览发生移动或旋转时检查.")]
    public bool overlapCheckOnlyWhenMoved = true;


    public float overlapMoveEps = 0.0005f;
    public float overlapRotDegEps = 0.1f;

    [Tooltip("穿透检测判定的最小穿透距离,也就是检测容差.")]
    public float overlapMinPenetration = 0.0001f;

    [Tooltip("检测到重叠或疑似重叠时:第一次确认只提示,第二次确认才允许强制归安.")]
    public bool requireSecondConfirmWhenOverlap = true;

    [Header("重叠时表面变色")]
    public bool overlapTintPreview = true;
    public Color overlapTintColor = Color.red;

    [Header("归安后是否保持在主模型根节点下")]
    public bool keepPlacedUnderModelRoot = true;

    [Header("返回主界面时隐藏已归安石件")]
    [Tooltip("当该页面被隐藏或禁用时,隐藏已归安石件,但不撤销记录.")]
    public bool hidePlacedOnLeave = true;

    [Tooltip("当该页面重新可见时,显示已归安石件.")]
    public bool showPlacedOnEnter = true;

    [Tooltip("如果页面通过画布组透明度等方式隐藏,也自动触发隐藏或恢复.")]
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

    // 只有点击了[石件选择]按钮后,才允许从右侧列表真正选石件
    private bool _stoneChooseArmed = false;
    private string _repeatUseConfirmStoneId;

    private Vector3 _selectedPointLocal;

    private PlacementLogService _logService;
    private PlacementPersistenceService _persistence;
    private InteractionCameraControlOverride _cameraControlOverride;

    private string _activeProgressVersionTimestamp;
    private string _activeProgressRemark;
    private GameObject _progressVersionListPanel;
    private bool _progressPanelIsSaveMode;
    private GameObject _saveRemarkPanel;
    private TMP_InputField _saveRemarkInput;
    private const string RuntimeGeneratedUiFontGuid = "cdf58204525877b42ba7aaaad11a269f";
    private PagePlacementProgressStorage _pageProgressStorage;
    private string _pageProgressStorageRoot;
    private int _resolvedProgressPageIndex = -1;
    private bool _pageProgressIoBusy;
    private bool _progressPanelExportMode;
    private readonly Dictionary<int, string> _activeProgressVersionByPage = new Dictionary<int, string>();
    private readonly Dictionary<int, string> _activeProgressRemarkByPage = new Dictionary<int, string>();

    // =========================
    // Overwrite guard: prevent accidental overwrite when snapshot exists on disk.
    // =========================
    private bool _progressResumedExplicitly = false;
    private bool _overwriteConfirmArmed = false;

    private readonly Dictionary<string, GameObject> spawnedById = new();

    // =========================
    // 已归安石件选择/批量撤销/重新操作
    // =========================
    private bool _pickPlacedToUndoMode = false;
    private readonly HashSet<string> _selectedPlacedIds = new HashSet<string>();
    private readonly Dictionary<string, OverlapTintHighlighter> _placedSelectionTints =
        new Dictionary<string, OverlapTintHighlighter>();
    private GameObject _placedOperationActionPanel;
    private TMP_Text _placedOperationSelectionCountText;

    private struct PickedUndoEntry
    {
        public PlacementItemData data;
        public int index;
        public PickedUndoEntry(PlacementItemData d, int i) { data = d; index = i; }
    }

    private sealed class PickedUndoBatch
    {
        public readonly List<PickedUndoEntry> entries = new List<PickedUndoEntry>();
    }

    private sealed class PlacedOperationMember
    {
        public string placedId;
        public string guid;
        public bool createsNewRecord;
        public StoneInfo stone;
        public PlacementItemData sourceRecord;
        public GameObject instance;
        public Transform originalParent;
        public int originalSiblingIndex;
        public Vector3 originalWorldPosition;
        public Quaternion originalWorldRotation;
        public Vector3 originalLocalScale;
    }

    // 一次多选撤销作为一个批次恢复.
    private readonly Stack<PickedUndoBatch> _pickedUndoStack = new Stack<PickedUndoBatch>();
    private readonly List<PlacedOperationMember> _placedOperationMembers =
        new List<PlacedOperationMember>();
    private GameObject _placedOperationGroup;
    private bool _editingPlacedGroup;
    private bool _copyingPlacedGroup;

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

    // Base World(用于你底栏 world 显示稳定)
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
        SetStatusBase("准备就绪.请先点击[位置选择].");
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
        // 进入页面时:强制右侧回到列表模式,避免速度面板残留;并清理"石件选择门禁/选点"残留状态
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
        // 兜底:stoneLoader 没拖引用就自动找
        if (stoneLoader == null)
            stoneLoader = FindObjectOfType<StoneLoader>();

        if (stoneLoader == null)
        {
            Debug.LogError("[交互归安]找不到石件加载器,请确保场景中已经挂载石件加载器组件.");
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
            SetStatusBase("石件数据库读取失败:" + loadError.Message);
            yield break;
        }

        if (loaded != null)
            Stones.AddRange(loaded);

        BuildStoneList();
        SetStatusBase(Stones.Count > 0
            ? $"石件列表加载完成,共{Stones.Count}件."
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
        RestorePlacedOperationForTeardown();
        RestoreRightPanelToList();

        // ① 先解除速度面板事件订阅,避免下次启用时重复订阅/泄漏
        UnhookSpeedUI();

        ExitPlacedSelectionMode(false);
        ClearRepeatUseConfirm();
        DestroyProgressVersionListPanel();
        DestroySaveRemarkPanel();
        _cameraControlOverride?.Deactivate();

        // ② 保留你原来的逻辑
        if (hidePlacedOnLeave) PrepareForLeaveIfNeeded();
    }

    private void LateUpdate()
    {
        bool pageVisible = IsPageVisible();
        if (!pageVisible)
        {
            // 不论是否配置离开页面时隐藏石件,相机替换控制都必须立即退出,
            // 避免交互归安的速度控制影响其他页面.
            _cameraControlOverride?.Deactivate();

            if (autoHideWhenInvisible && !_preparedForLeave && hidePlacedOnLeave)
                PrepareForLeaveIfNeeded();

            return;
        }

        // 页面重新显示但没有触发OnEnable时也能恢复交互归安专用相机控制.
        _cameraControlOverride?.Activate(modelCamera);

        if (!autoHideWhenInvisible) return;

        if (_preparedForLeave)
        {
            _preparedForLeave = false;
            if (showPlacedOnEnter) SetPlacedVisibility(true);
            RefreshControlsHintUI();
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

        // 取消预览,避免带到主界面
        CancelPreviewInternal();
        _cameraControlOverride?.Deactivate();

        // 隐藏已归安(不撤销记录)
        SetPlacedVisibility(false);

        RefreshControlsHintUI();
    }

    // 如果页面切换系统能在"离开时"调用一个事件,可直接绑定这个
    public void UI_OnLeavePage()
    {
        RestorePlacedOperationForTeardown();
        RestoreRightPanelToList();


        _stoneChooseArmed = false;
        _hasSelectedPoint = false;
        ClearRepeatUseConfirm();
        DestroyProgressVersionListPanel();
        DestroySaveRemarkPanel();
        ExitPlacedSelectionMode(false);
        RestoreRightPanelAfterConfirm();
        _cameraControlOverride?.Deactivate();

        if (hidePlacedOnLeave) PrepareForLeaveIfNeeded();
    }


    private void Update()
    {
        if (HandleSaveRemarkInputShortcuts())
            return;

        if (_pickPlacedToUndoMode && !_editingPlacedGroup &&
            !IsTypingInTextInput() && Input.GetKeyDown(KeyCode.Escape))
        {
            ExitPlacedSelectionMode(true);
            return;
        }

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

                // 已归安操作选择模式:点击已归安石件进行单选或多选.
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
        var versions = GetPageProgressStorage().GetVersions(ResolveProgressPageIndex());
        count = versions != null ? versions.Count : 0;
        return count > 0;
    }

    private bool TryGetLatestProgressVersion(out PagePlacementVersionInfo version)
    {
        version = null;
        var versions = GetPageProgressStorage().GetVersions(ResolveProgressPageIndex());
        if (versions == null || versions.Count == 0) return false;

        version = versions[0];
        return version != null;
    }

    // 进入二级页面时的引导提示:有进度 -> 提示恢复;无进度 -> 提示选点
    private void ShowEnterHint()
    {
        // 如果已经在预览/已选点流程里,就别覆盖提示
        if (_previewInstance != null) return;
        if (_hasSelectedPoint) return;

        bool hasInMemory = HasAnyInMemoryProgress();
        bool hasDisk = TryGetLatestProgressVersion(out var latestVersion);

        if (hasInMemory || hasDisk)
        {
            // 统一引导:优先提示恢复(避免用户误以为要从头开始)
            if (hasDisk)
                SetStatusBase($"已检测到最新进度:版本{FormatProgressTimestampForDisplay(latestVersion.timestamp)},备注:{latestVersion.remark}");
            else
                SetStatusBase("检测到已有归安石件,请点击[恢复进度]继续.若要重新开始,请点击[位置选择].");
        }
        else
        {
            SetStatusBase("准备就绪,请点击[位置选择],完成第一步.");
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
            SetStatusBase($"已检测到最新进度:版本{FormatProgressTimestampForDisplay(latestVersion.timestamp)},备注:{latestVersion.remark}.再次点击[位置选择]继续,或先点击[恢复归安进程].");
            return true;
        }

        _overwriteConfirmArmed = false;
        _progressResumedExplicitly = true;
        return false;
    }

    public void UI_BeginChoosePosition()
    {
        if (_editingPlacedGroup) return;
        ExitPlacedSelectionMode(false);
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
        SetStatusBase("第一步:请在主模型画面上点击选择位置.");
    }

    public void UI_BeginChooseStone()
    {
        if (_editingPlacedGroup) return;
        ExitPlacedSelectionMode(false);
        ClearOverwriteGuard();
        ClearRepeatUseConfirm();
        SetPlacedVisibility(true);
        if (!_hasSelectedPoint)
        {
            SetStatusBase("请先完成第一步:位置选择.");
            return;
        }


        _stoneChooseArmed = true;
        CancelPreviewInternal();
        SetState(PlacementState.ChoosingStone);
        SetStatusBase("第二步:请从右侧列表选择石件.");
    }

    public void UI_ConfirmPlacement()
    {
        ClearOverwriteGuard();
        ConfirmPlacement();

        // 只有真正确认成功时(ConfirmPlacement 内部 SetState(Placed))才恢复右侧列表
        if (_state == PlacementState.Placed)
            RestoreRightPanelAfterConfirm();
    }

    private void RestoreRightPanelAfterConfirm()
    {
        // 归安确认成功后:右侧回到列表模式
        RestoreRightPanelToList();
    }

    // =========================
    // 右侧面板:由 Controller 统一控制"何时显示速度面板"
    // 规则:只有在成功选中石件并进入预览操控(PreviewManipulating)后才显示
    // =========================
    [Header("右侧速度面板显示控制(由控制器统一管理)")]
    [SerializeField] private string rightSpeedPanelName = "SpeedControlPanel";

    [Tooltip("显示速度面板时是否禁用滚动区域,避免滚动操作抢占输入.")]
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

        // 2) 显示速度面板(Viewport 下与 Content 同级)
        Transform speedPanelTr = viewport.Find(rightSpeedPanelName);

        // 兜底:按组件找(避免命名/层级微调导致找不到)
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

        // 3) 可选:禁用滚动
        if (disableScrollRectWhenSpeedPanelShown)
            scrollRect.enabled = false;
    }

    /// <summary>
    /// 右侧回到列表模式:
    /// - 显示 Content(列表)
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

    // 保留原按钮入口.当前行为为进入/退出"已归安石件操作"选择模式.
    public void UI_Undo()
    {
        ClearOverwriteGuard();
        ClearRepeatUseConfirm();

        if (_state != PlacementState.Placed)
        {
            SetStatusBase("已归安操作只在[已归安]状态可用.请先完成归安确认.");
            return;
        }

        if (spawnedById.Count <= 0)
        {
            SetStatusBase("当前没有可以选择的已归安石件.");
            return;
        }

        if (_pickPlacedToUndoMode)
            ExitPlacedSelectionMode(true);
        else
            EnterPlacedSelectionMode();
    }

    // 保留原按钮入口.恢复上一次整批撤销.
    public void UI_Redo() => RedoPickedUndo();

    public void UI_SaveProgress()
    {
        if (_editingPlacedGroup)
        {
            SetStatusBase("请先点击[确认归安]完成已归安石件操作.");
            return;
        }
        ExitPlacedSelectionMode(false);
        ClearOverwriteGuard();
        ClearRepeatUseConfirm();
        DestroyProgressVersionListPanel();
        ShowSavePageListPanel();
    }

    public void UI_LoadProgress()
    {
        if (_editingPlacedGroup)
        {
            SetStatusBase("请先点击[确认归安]完成已归安石件操作.");
            return;
        }
        RestoreRightPanelToList();


        _stoneChooseArmed = false;
        _hasSelectedPoint = false;
        ClearOverwriteGuard();
        ClearRepeatUseConfirm();
        ExitPlacedSelectionMode(false);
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

        // ✅硬门禁:必须先点击[石件选择](Step2),才允许从右侧列表真正选石件
        if (!_stoneChooseArmed)
        {
            SetStatusBase("请先点击[石件选择]进入第二步,再从右侧列表选择石件.");
            return;
        }

        // ✅状态门禁:非石件选择/预览阶段不允许选石件
        if (_state != PlacementState.ChoosingStone && _state != PlacementState.PreviewManipulating)
        {
            SetStatusBase("当前不是石件选择状态,请先点击[石件选择]进入第二步.");
            return;
        }

        if (!_hasSelectedPoint)
        {
            SetStatusBase("请先完成第一步:选择位置.");
            return;
        }

        bool stoneUsed = IsStoneUsed(stone);
        if (stoneUsed)
        {
            string stoneId = stone != null ? stone.Id : null;
            if (_repeatUseConfirmStoneId != stoneId)
            {
                _repeatUseConfirmStoneId = stoneId;
                SetStatusBase("该石件已经归安过.如需重复使用,请再次点击确认.");
                return;
            }

            ClearRepeatUseConfirm();
        }
        else
        {
            ClearRepeatUseConfirm();
        }

        _currentStone = stone;

        // ✅关键:点到某个石件才加载 OBJ
        if (_currentStone != null && _currentStone.Prefab == null)
        {
            var loader = GetStoneLoader();
            if (loader == null)
            {
                SetStatusBase("找不到石件加载器,请确认场景中已经挂载石件加载器组件.");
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
                SetStatusBase($"{stage},进度:百分之{percent}");
            },
            error => loadError = error);

        _stoneLoadInProgress = false;

        if (loadError != null || prefab == null)
        {
            SetStatusBase("石件加载失败:" + (loadError?.Message ?? "未知错误"));
            yield break;
        }

        if (_currentStone != stone || !_stoneChooseArmed || !_hasSelectedPoint)
        {
            SetStatusBase("石件已经载入缓存,但当前选择流程已经取消.");
            yield break;
        }

        CompleteStoneSelection();
    }

    private void CompleteStoneSelection()
    {
        CreatePreviewAtSelectedPoint();
        if (_previewInstance == null)
        {
            SetStatusBase("石件预览创建失败.请检查预制体和主模型根节点是否已经设置.");
            return;
        }

        EnablePreviewManipulation(true);

        // ✅只有在"成功选中石件并进入预览操控"时,才显示右侧速度面板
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
            // 只跳过空对象,不跳过 Prefab=null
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

            // 3) 兜底:全场景找(包含 inactive)
            if (speedControlUI == null)
                speedControlUI = FindObjectOfType<SpeedControlPanelUI>(true);
        }

        if (speedControlUI == null) return;

        // Unity 不保证不同物体间的 Awake 顺序.先确保速度面板已经读取本地值并计算出真实倍率.
        speedControlUI.EnsureInitialized();

        speedControlUI.OnSpeedChanged += HandleSpeedChanged;
        _speedUIHooked = true;

        // 初始化一次:让倍率立即生效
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

        // 如果正在预览操控中:立即刷新操控器速度(不等下一帧)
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
            // 优先按名字找:Status / status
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

        // 坐标栏(可选)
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

        // 旋转栏(可选)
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


        // 操作提示栏(可选)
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

        // 预览件不属于已归安集合,这里不动预览
    }

    // 返回主界面(提供多个别名,便于 Unity 按钮事件继续工作)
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

    public bool IsInteractionPageVisibleForCameraControl()
    {
        return IsPageVisible();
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
        bool placedSelectionBusy = _pickPlacedToUndoMode || _editingPlacedGroup;
        if (btnChoosePosition != null) btnChoosePosition.interactable = !placedSelectionBusy;
        if (btnChooseStone != null) btnChooseStone.interactable = _hasSelectedPoint && !placedSelectionBusy;
        if (btnConfirm != null)
            btnConfirm.interactable =
                (_previewInstance != null && _currentStone != null) ||
                (_editingPlacedGroup && _placedOperationGroup != null);
        if (btnCancelPreview != null)
            btnCancelPreview.interactable = _previewInstance != null && !_editingPlacedGroup;

        if (btnUndo != null)
            btnUndo.interactable =
                !_editingPlacedGroup && _state == PlacementState.Placed && spawnedById.Count > 0;
        if (btnRedo != null)
            btnRedo.interactable = !_editingPlacedGroup && !_pickPlacedToUndoMode && _pickedUndoStack.Count > 0;
        if (btnSaveProgress != null) btnSaveProgress.interactable = !placedSelectionBusy;
        if (btnLoadProgress != null) btnLoadProgress.interactable = !placedSelectionBusy;
    }

    private void SetStatusBase(string msg)
    {
        if (txtStatus == null) AutoBindUiRefsIfNeeded();
        if (txtStatus != null) txtStatus.text = msg ?? "";
        else if (!string.IsNullOrEmpty(msg)) Debug.Log("[交互归安]" + msg);
    }
}
