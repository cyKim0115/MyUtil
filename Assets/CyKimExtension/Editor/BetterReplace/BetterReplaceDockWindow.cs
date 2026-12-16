using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

/// <summary>
/// Better Replace 상시 창 (Tools/Prefab/Better Replace Window). 도킹해 켜 두고 반복해서 쓰는 창이다.
/// 왼쪽: 바뀔 대상 목록. 가운데: 좌우 비율 핸들. 오른쪽: 넣을 프리팹 고르기. 아래: 상태 줄과 교체 버튼.
/// 우클릭 Better Replace(BetterReplaceWindow, 교체하면 닫히는 창)와는 따로 둔다.
/// 대상 목록은 선택을 따라가지 않는다. 끌어 놓아 담고, 지금 화면(Stage) 것만 바꾼다.
/// 에이전트 진입점: Open, AddTargets, HandleTargetDrop, AddSelection, RemoveTarget, RemoveTargetAt, ClearTargets,
/// HandlePrefabDrop, SelectPrefab, SetSearchText, SetSplitRatio, SetPickerTopRatio, ApplyReplace, ClearSavedLayoutForThisProject.
/// 교체는 BetterReplaceUtility.Replace를 그대로 부른다. 교체해도 창은 닫히지 않고 목록도 남아 다른 프리팹으로 바로 다시 바꿀 수 있다.
/// </summary>
public class BetterReplaceDockWindow : EditorWindow
{
    public const string MENU_PATH = "Tools/Prefab/Better Replace Window";
    public const string WINDOW_TITLE = "Better Replace Window";
    public const string PREFS_PREFIX = "BetterReplaceDock.";
    public const float DEFAULT_SPLIT_RATIO = 0.42f;
    public const float MIN_SPLIT_RATIO = 0.25f;
    public const float MAX_SPLIT_RATIO = 0.70f;
    public const float MIN_LEFT_WIDTH = 180f;
    public const float MIN_RIGHT_WIDTH = 260f;
    public const float DEFAULT_PICKER_TOP_RATIO = 0.52f;
    public const float MIN_PICKER_TOP_RATIO = 0.30f;
    public const float MAX_PICKER_TOP_RATIO = 0.80f;
    public const float MIN_PICKER_SECTION_HEIGHT = 120f;
    public const float HANDLE_SIZE = 6f;

    public static readonly Vector2 MIN_WINDOW_SIZE = new Vector2(460f, 420f);

    private const string SPLIT_RATIO_KEY = "SplitRatio";
    private const string PICKER_TOP_RATIO_KEY = "PickerTopRatio";
    private const float BOTTOM_BAR_HEIGHT = 36f;
    private const float BOTTOM_BAR_PADDING = 6f;
    private const float REPLACE_BUTTON_MIN_WIDTH = 200f;
    private const float REPLACE_BUTTON_HEIGHT = 24f;
    private const int STATE_POLL_INTERVAL_MS = 500;
    private const string LOG_PREFIX = "[BetterReplaceDockWindow]";

    [SerializeField] private BetterReplaceDockWindow_TargetList _targetList = new BetterReplaceDockWindow_TargetList();
    [SerializeField] private BetterReplaceDockWindow_Picker _picker = new BetterReplaceDockWindow_Picker();
    [SerializeField] private float _splitRatio = DEFAULT_SPLIT_RATIO;
    [SerializeField] private float _pickerTopRatio = DEFAULT_PICKER_TOP_RATIO;
    [SerializeField] private bool _isLayoutLoaded;
    [SerializeField] private string _lastReplaceText = string.Empty;

    private readonly BetterReplaceDockWindow_SplitHandle _splitHandle = new BetterReplaceDockWindow_SplitHandle("better-replace-dock-split", true, HANDLE_SIZE);
    private readonly BetterReplaceDockWindow_SplitHandle _pickerHandle = new BetterReplaceDockWindow_SplitHandle("better-replace-dock-picker-handle", false, HANDLE_SIZE);

    private float _dragStartSplitRatio;
    private float _dragStartPickerTopRatio;
    private bool _isSyncScheduled;
    private bool _isPrefabReloadScheduled;
    private string _cyclicCheckStagePath;
    private string _cyclicCheckPrefabPath;
    private string _cyclicCheckReason;

    private VisualElement _body;
    private VisualElement _leftPanel;
    private VisualElement _rightPanel;
    private VisualElement _pickerTop;
    private Label _statusLabel;
    private Button _replaceButton;

    #region Public API

    /// <summary>담기 결과. 담음·이미 있음·담지 못함(이유)·부모를 담아 목록에서 빠진 자식 수.</summary>
    public sealed class AddResult
    {
        private readonly List<string> _rejectReasons = new List<string>();

        public int Added { get; internal set; }
        public int Duplicate { get; internal set; }
        public int RemovedChildren { get; internal set; }
        public int Rejected => _rejectReasons.Count;
        public IReadOnlyList<string> RejectReasons => _rejectReasons;

        public string Summary
        {
            get
            {
                var parts = new List<string> { $"{Added}개 담음" };
                if (Duplicate > 0)
                    parts.Add($"이미 있음 {Duplicate}");
                if (Rejected > 0)
                    parts.Add($"담지 못함 {Rejected}");
                if (RemovedChildren > 0)
                    parts.Add($"자식 {RemovedChildren}개 뺌");

                return string.Join(", ", parts);
            }
        }

        internal void AddRejected(string objectName, string reason)
        {
            _rejectReasons.Add($"{objectName}: {reason}");
        }

        public override string ToString() => Summary;
    }

    public IReadOnlyList<GameObject> Targets => _targetList.GetAllTargets();
    public IReadOnlyList<GameObject> ReplaceableTargets => _targetList.GetReplaceableTargets();
    public int OtherStageCount => _targetList.GetOtherStageCount();
    public AddResult LastAddResult => _targetList.LastAddResult;
    public GameObject SelectedPrefab => _picker.SelectedPrefab;
    public string SearchText => _picker.SearchText;
    public int FilteredPrefabCount => _picker.FilteredPrefabCount;
    public int SelectedListIndex => _picker.SelectedListIndex;
    public float SplitRatio => _splitRatio;
    public float PickerTopRatio => _pickerTopRatio;
    public string DisabledReason => GetDisabledReason();
    public bool CanReplace => GetDisabledReason() == null;
    public string ReplaceButtonText => GetReplaceButtonText();
    public string StatusText => GetStatusText();
    public Rect TargetDropScreenRect => ToScreenRect(_targetList.DropZoneElement);
    public Rect PrefabDropScreenRect => ToScreenRect(_picker.DropAreaElement);
    public Rect SplitHandleScreenRect => ToScreenRect(_splitHandle.Element);
    public Rect PickerHandleScreenRect => ToScreenRect(_pickerHandle.Element);
    public Rect ReplaceButtonScreenRect => ToScreenRect(_replaceButton);

    [MenuItem(MENU_PATH)]
    private static void OpenFromMenu()
    {
        Open();
    }

    /// <summary>창을 연다. 이미 열려 있으면 그 창을 앞으로 가져온다.</summary>
    public static BetterReplaceDockWindow Open()
    {
        var window = GetWindow<BetterReplaceDockWindow>(WINDOW_TITLE);
        window.minSize = MIN_WINDOW_SIZE;
        window.Show();
        window.Focus();
        return window;
    }

    /// <summary>담기 규칙으로 대상을 목록에 더한다. 담은 순서를 지킨다.</summary>
    public AddResult AddTargets(IEnumerable<Object> objects)
    {
        return _targetList.AddTargets(objects);
    }

    /// <summary>대상 드롭 칸에 놓은 것과 같은 처리.</summary>
    public AddResult HandleTargetDrop(IReadOnlyList<Object> objects)
    {
        return _targetList.AddTargets(objects);
    }

    /// <summary>[선택 담기]: 지금 선택(최상위, 편집 가능한 씬 오브젝트)을 목록에 더한다.</summary>
    public AddResult AddSelection()
    {
        return _targetList.AddSelection();
    }

    /// <summary>목록에서만 뺀다. 오브젝트는 지우지 않는다.</summary>
    public bool RemoveTarget(GameObject target)
    {
        return _targetList.Remove(target);
    }

    public bool RemoveTargetAt(int index)
    {
        return _targetList.RemoveAt(index);
    }

    /// <summary>[전체 삭제]: 목록을 비운다. 확인창 없음.</summary>
    public void ClearTargets()
    {
        _targetList.Clear();
    }

    /// <summary>목록 index 줄의 [×] 버튼 화면 좌표. 줄이 화면에 없으면 빈 Rect(ScrollTargetListTo로 먼저 보이게 한다).</summary>
    public Rect GetTargetRowDeleteScreenRect(int index)
    {
        return ToScreenRect(_targetList.GetRowDeleteButton(index));
    }

    public void ScrollTargetListTo(int index)
    {
        _targetList.ScrollToIndex(index);
    }

    /// <summary>넣을 프리팹 드롭 영역에 놓은 것과 같은 처리. 프리팹 에셋 루트나 Hierarchy 인스턴스의 원본을 고르면 true.</summary>
    public bool HandlePrefabDrop(IReadOnlyList<Object> objects)
    {
        return _picker.HandleDroppedObjects(objects);
    }

    public void SelectPrefab(GameObject prefab)
    {
        _picker.SelectPrefab(prefab);
    }

    /// <summary>공백으로 나눈 단어 모두(이름), '/'가 든 단어는 경로로 찾는다.</summary>
    public void SetSearchText(string text)
    {
        _picker.SetSearchText(text);
    }

    /// <summary>
    /// 지금 화면의 대상을 고른 프리팹으로 바꾼다. 창은 그대로 두고 바뀐 개수를 돌려준다.
    /// 목록: 제자리로 바뀐 것과 실패한 것은 원래 순서대로 남고, 새로 만들어 바뀐 것은 뒤에 붙는다. 선택은 결과로 바뀐다.
    /// </summary>
    public int ApplyReplace()
    {
        _targetList.SyncNow();

        var reason = GetDisabledReason();
        if (reason != null)
        {
            Debug.LogWarning($"{LOG_PREFIX} 교체하지 않았습니다: {reason}");
            UpdateBottomBar();
            return 0;
        }

        var prefab = _picker.SelectedPrefab;
        var targets = _targetList.GetReplaceableTargets();
        var results = BetterReplaceUtility.Replace(targets, prefab);
        var failedCount = Mathf.Max(0, targets.Count - results.Count);

        _targetList.OnReplaced(results);
        _lastReplaceText = $"방금: {results.Count}개 → {prefab.name} 교체 · 실패 {failedCount} (Ctrl+Z로 되돌리기)";
        UpdateBottomBar();
        return results.Count;
    }

    /// <summary>오른쪽 위 영역(검색·목록) 비율을 바꾸고 저장한다. 0.30~0.80, 위·아래 최소 높이 120에 맞춰 자른다.</summary>
    public void SetPickerTopRatio(float ratio)
    {
        _pickerTopRatio = ClampPickerTopRatio(ratio, GetPickerAvailableHeight());
        ApplyPickerLayout();
        SaveLayout();
    }

    /// <summary>좌우 비율(왼쪽 몫)을 바꾸고 저장한다. 범위와 두 패널 최소 폭에 맞춰 자른다.</summary>
    public void SetSplitRatio(float ratio)
    {
        _splitRatio = ClampSplitRatio(ratio, GetBodyAvailableWidth());
        ApplySplitLayout();
        SaveLayout();
    }

    /// <summary>이 클론(Application.dataPath)의 저장된 비율 키를 지운다. 시험 정리용.</summary>
    public static void ClearSavedLayoutForThisProject()
    {
        EditorPrefs.DeleteKey(GetPrefsKey(SPLIT_RATIO_KEY));
        EditorPrefs.DeleteKey(GetPrefsKey(PICKER_TOP_RATIO_KEY));
    }

    #endregion

    #region Unity events

    private void OnEnable()
    {
        minSize = MIN_WINDOW_SIZE;
        titleContent = new GUIContent(WINDOW_TITLE);

        if (!_isLayoutLoaded)
        {
            _splitRatio = EditorPrefs.GetFloat(GetPrefsKey(SPLIT_RATIO_KEY), DEFAULT_SPLIT_RATIO);
            _pickerTopRatio = EditorPrefs.GetFloat(GetPrefsKey(PICKER_TOP_RATIO_KEY), DEFAULT_PICKER_TOP_RATIO);
            _isLayoutLoaded = true;
        }

        _targetList ??= new BetterReplaceDockWindow_TargetList();
        _targetList.Bind(UpdateBottomBar);
        _picker ??= new BetterReplaceDockWindow_Picker();
        _picker.Bind(UpdateBottomBar);

        EditorApplication.hierarchyChanged += OnHierarchyChanged;
        Undo.undoRedoEvent += OnUndoRedo;
        PrefabStage.prefabStageOpened += OnPrefabStageOpened;
        PrefabStage.prefabStageClosing += OnPrefabStageClosing;
        EditorApplication.projectChanged += OnProjectChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
    }

    private void OnDisable()
    {
        EditorApplication.hierarchyChanged -= OnHierarchyChanged;
        Undo.undoRedoEvent -= OnUndoRedo;
        PrefabStage.prefabStageOpened -= OnPrefabStageOpened;
        PrefabStage.prefabStageClosing -= OnPrefabStageClosing;
        EditorApplication.projectChanged -= OnProjectChanged;
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        _picker?.Unbind();
    }

    private void CreateGUI()
    {
        var root = rootVisualElement;
        root.style.flexDirection = FlexDirection.Column;

        _body = new VisualElement { name = "better-replace-dock-body" };
        _body.style.flexDirection = FlexDirection.Row;
        _body.style.flexGrow = 1;
        _body.style.flexBasis = 0;
        _body.style.minHeight = 0;
        _body.RegisterCallback<GeometryChangedEvent>(_ => ApplySplitLayout());

        _leftPanel = BuildLeftPanel();
        _leftPanel.style.flexShrink = 0;
        _body.Add(_leftPanel);

        _body.Add(_splitHandle.Build(OnSplitDragStart, OnSplitDrag, OnSplitDragEnd));

        _rightPanel = BuildRightPanel();
        _rightPanel.style.flexGrow = 1;
        _rightPanel.style.flexShrink = 1;
        _rightPanel.style.flexBasis = 0;
        _rightPanel.style.minWidth = MIN_RIGHT_WIDTH;
        _rightPanel.RegisterCallback<GeometryChangedEvent>(_ => ApplyPickerLayout());
        _body.Add(_rightPanel);

        root.Add(_body);
        root.Add(BuildBottomBar());

        // 컴파일 시작·끝처럼 이벤트가 없는 상태 변화도 버튼에 반영한다
        root.schedule.Execute(UpdateBottomBar).Every(STATE_POLL_INTERVAL_MS);
        _picker.AfterBuild();
        UpdateBottomBar();
    }

    private void OnPlayModeStateChanged(PlayModeStateChange change)
    {
        UpdateBottomBar();
    }

    /// <summary>에셋이 바뀌면 프리팹 목록을 한 번 미뤄 다시 읽는다(고른 프리팹·검색어 유지).</summary>
    private void OnProjectChanged()
    {
        if (_isPrefabReloadScheduled)
            return;

        _isPrefabReloadScheduled = true;
        EditorApplication.delayCall += RunScheduledPrefabReload;
    }

    private void RunScheduledPrefabReload()
    {
        if (this == null)
            return;

        _isPrefabReloadScheduled = false;
        ClearCyclicCheckCache();
        _picker.ReloadPrefabEntries();
        UpdateBottomBar();
    }

    private void OnHierarchyChanged()
    {
        ScheduleSync();
    }

    private void OnUndoRedo(in UndoRedoInfo info)
    {
        ScheduleSync();
    }

    private void OnPrefabStageOpened(PrefabStage stage)
    {
        ScheduleSync();
    }

    private void OnPrefabStageClosing(PrefabStage stage)
    {
        _targetList.RemoveTargetsInScene(stage.scene);
        ScheduleSync();
    }

    /// <summary>이벤트가 몰려도 한 번만: 지워진 줄 정리·되살아난 줄 복원·이름과 흐림 갱신.</summary>
    private void ScheduleSync()
    {
        if (_isSyncScheduled)
            return;

        _isSyncScheduled = true;
        EditorApplication.delayCall += RunScheduledSync;
    }

    private void RunScheduledSync()
    {
        if (this == null)
            return;

        _isSyncScheduled = false;
        _targetList.SyncNow();
        UpdateBottomBar();
    }

    #endregion

    #region Build UI

    private VisualElement BuildLeftPanel()
    {
        var panel = new VisualElement { name = "better-replace-dock-left" };
        panel.style.flexDirection = FlexDirection.Column;
        panel.style.minWidth = MIN_LEFT_WIDTH;

        var targets = _targetList.Build();
        targets.style.flexGrow = 1;
        panel.Add(targets);
        return panel;
    }

    private VisualElement BuildRightPanel()
    {
        var panel = new VisualElement { name = "better-replace-dock-right" };
        panel.style.flexDirection = FlexDirection.Column;

        _pickerTop = _picker.BuildTopArea();
        _pickerTop.style.flexShrink = 0;
        panel.Add(_pickerTop);
        panel.Add(_pickerHandle.Build(OnPickerDragStart, OnPickerDrag, OnPickerDragEnd));
        panel.Add(_picker.BuildDropContainer());
        return panel;
    }

    private VisualElement BuildBottomBar()
    {
        var bar = new VisualElement { name = "better-replace-dock-bottom" };
        bar.style.flexDirection = FlexDirection.Row;
        bar.style.alignItems = Align.Center;
        bar.style.flexShrink = 0;
        bar.style.height = BOTTOM_BAR_HEIGHT;
        bar.style.paddingLeft = BOTTOM_BAR_PADDING;
        bar.style.paddingRight = BOTTOM_BAR_PADDING;
        bar.style.borderTopWidth = 1;
        bar.style.borderTopColor = EditorGUIUtility.isProSkin ? new Color(0.1f, 0.1f, 0.1f, 1f) : new Color(0.6f, 0.6f, 0.6f, 1f);

        _statusLabel = new Label { name = "better-replace-dock-status" };
        _statusLabel.style.flexGrow = 1;
        _statusLabel.style.flexShrink = 1;
        _statusLabel.style.marginRight = 8;
        SetSingleLine(_statusLabel);
        bar.Add(_statusLabel);

        _replaceButton = new Button(OnReplaceClicked) { name = "better-replace-dock-replace" };
        _replaceButton.style.minWidth = REPLACE_BUTTON_MIN_WIDTH;
        _replaceButton.style.height = REPLACE_BUTTON_HEIGHT;
        _replaceButton.style.flexShrink = 0;
        _replaceButton.style.unityFontStyleAndWeight = FontStyle.Bold;
        bar.Add(_replaceButton);

        return bar;
    }

    internal static void SetSingleLine(Label label)
    {
        label.style.whiteSpace = WhiteSpace.NoWrap;
        label.style.overflow = Overflow.Hidden;
        label.style.textOverflow = TextOverflow.Ellipsis;
    }

    #endregion

    #region Bottom bar

    private void OnReplaceClicked()
    {
        ApplyReplace();
    }

    private string GetDisabledReason()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return "Play 모드에서는 교체할 수 없습니다";

        if (EditorApplication.isCompiling)
            return "컴파일 중입니다";

        if (_targetList.GetReplaceableCount() == 0)
        {
            var otherStage = _targetList.GetOtherStageCount();
            return otherStage > 0
                ? $"지금 화면에 바뀔 대상이 없습니다(다른 화면 {otherStage}개 제외)"
                : "바뀔 대상이 없습니다. 왼쪽 아래 칸에 끌어다 놓으세요";
        }

        var prefab = _picker.SelectedPrefab;
        if (prefab == null)
            return "넣을 프리팹을 고르세요";

        // 프리팹 편집 화면에서 편집 중인 프리팹을 자기 안에 넣으면(직접이든 중첩·Variant 베이스로 품은 것이든) 순환 중첩이 된다
        var prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
        return prefabStage != null ? GetCyclicNestingReasonCached(prefabStage.assetPath, prefab) : null;
    }

    /// <summary>
    /// 순환 중첩 판정(BetterReplaceUtility.GetCyclicNestingReason)을 캐시해 부른다.
    /// 상태 줄이 0.5초마다 묻기 때문에 (편집 화면, 고른 프리팹) 쌍이 바뀔 때만 계산하고, 에셋이 바뀌면 캐시를 비운다.
    /// </summary>
    private string GetCyclicNestingReasonCached(string stagePath, GameObject prefab)
    {
        var prefabPath = AssetDatabase.GetAssetPath(prefab);
        if (_cyclicCheckStagePath == stagePath && _cyclicCheckPrefabPath == prefabPath)
            return _cyclicCheckReason;

        _cyclicCheckStagePath = stagePath;
        _cyclicCheckPrefabPath = prefabPath;
        _cyclicCheckReason = BetterReplaceUtility.GetCyclicNestingReason(stagePath, prefab);
        return _cyclicCheckReason;
    }

    private void ClearCyclicCheckCache()
    {
        _cyclicCheckStagePath = null;
        _cyclicCheckPrefabPath = null;
        _cyclicCheckReason = null;
    }

    private string GetReplaceButtonText()
    {
        var count = _targetList.GetReplaceableCount();
        var prefab = _picker.SelectedPrefab;
        return count > 0 && prefab != null ? $"{count}개 → {prefab.name} 로 교체" : "교체";
    }

    /// <summary>교체가 막힌 이유, 없으면 마지막 교체 결과.</summary>
    private string GetStatusText()
    {
        return GetDisabledReason() ?? _lastReplaceText ?? string.Empty;
    }

    private void UpdateBottomBar()
    {
        if (_replaceButton == null)
            return;

        var reason = GetDisabledReason();
        _replaceButton.text = GetReplaceButtonText();
        _replaceButton.SetEnabled(reason == null);

        var status = GetStatusText();
        _statusLabel.text = status;
        _statusLabel.tooltip = status;
    }

    #endregion

    #region Split

    private void OnSplitDragStart()
    {
        _dragStartSplitRatio = _splitRatio;
    }

    private void OnSplitDrag(float delta)
    {
        var available = GetBodyAvailableWidth();
        if (available <= 0f)
            return;

        _splitRatio = ClampSplitRatio(_dragStartSplitRatio + delta / available, available);
        ApplySplitLayout();
    }

    private void OnSplitDragEnd()
    {
        SaveLayout();
    }

    private float GetBodyAvailableWidth()
    {
        if (_body == null)
            return 0f;

        var width = _body.layout.width;
        return float.IsNaN(width) ? 0f : width - HANDLE_SIZE;
    }

    /// <summary>비율 범위(0.25~0.70)와 두 패널 최소 폭(왼쪽 180·오른쪽 260)을 함께 지킨다. 폭을 모르면 범위만.</summary>
    private static float ClampSplitRatio(float ratio, float available)
    {
        var clamped = Mathf.Clamp(ratio, MIN_SPLIT_RATIO, MAX_SPLIT_RATIO);
        if (available <= 0f)
            return clamped;

        var minByWidth = MIN_LEFT_WIDTH / available;
        var maxByWidth = Mathf.Max(minByWidth, (available - MIN_RIGHT_WIDTH) / available);
        return Mathf.Clamp(clamped, minByWidth, maxByWidth);
    }

    private void ApplySplitLayout()
    {
        var available = GetBodyAvailableWidth();
        if (available <= 0f || _leftPanel == null)
            return;

        // 저장된 비율은 그대로 두고, 지금 폭에서 두 최소 폭을 지키는 왼쪽 폭만 정한다
        var leftWidth = Mathf.Clamp(_splitRatio * available, MIN_LEFT_WIDTH, Mathf.Max(MIN_LEFT_WIDTH, available - MIN_RIGHT_WIDTH));
        leftWidth = Mathf.Round(leftWidth);
        if (!Mathf.Approximately(_leftPanel.resolvedStyle.width, leftWidth))
            _leftPanel.style.width = leftWidth;
    }

    #endregion

    #region Picker split

    private void OnPickerDragStart()
    {
        _dragStartPickerTopRatio = _pickerTopRatio;
    }

    private void OnPickerDrag(float delta)
    {
        var available = GetPickerAvailableHeight();
        if (available <= 0f)
            return;

        _pickerTopRatio = ClampPickerTopRatio(_dragStartPickerTopRatio + delta / available, available);
        ApplyPickerLayout();
    }

    private void OnPickerDragEnd()
    {
        SaveLayout();
    }

    private float GetPickerAvailableHeight()
    {
        if (_rightPanel == null)
            return 0f;

        var height = _rightPanel.layout.height;
        return float.IsNaN(height) ? 0f : height - HANDLE_SIZE;
    }

    /// <summary>비율 범위(0.30~0.80)와 위·아래 최소 높이(120)를 함께 지킨다. 창 높이는 바꾸지 않는다.</summary>
    private static float ClampPickerTopRatio(float ratio, float available)
    {
        var clamped = Mathf.Clamp(ratio, MIN_PICKER_TOP_RATIO, MAX_PICKER_TOP_RATIO);
        if (available <= 0f)
            return clamped;

        var minByHeight = MIN_PICKER_SECTION_HEIGHT / available;
        var maxByHeight = Mathf.Max(minByHeight, (available - MIN_PICKER_SECTION_HEIGHT) / available);
        return Mathf.Clamp(clamped, minByHeight, maxByHeight);
    }

    private void ApplyPickerLayout()
    {
        var available = GetPickerAvailableHeight();
        if (available <= 0f || _pickerTop == null)
            return;

        var topHeight = Mathf.Clamp(_pickerTopRatio * available, MIN_PICKER_SECTION_HEIGHT, Mathf.Max(MIN_PICKER_SECTION_HEIGHT, available - MIN_PICKER_SECTION_HEIGHT));
        topHeight = Mathf.Round(topHeight);
        if (!Mathf.Approximately(_pickerTop.resolvedStyle.height, topHeight))
            _pickerTop.style.height = topHeight;
    }

    #endregion

    #region Layout prefs

    private void SaveLayout()
    {
        EditorPrefs.SetFloat(GetPrefsKey(SPLIT_RATIO_KEY), _splitRatio);
        EditorPrefs.SetFloat(GetPrefsKey(PICKER_TOP_RATIO_KEY), _pickerTopRatio);
    }

    /// <summary>EditorPrefs는 PC 전체 공유라 클론마다 다른 키를 쓴다(Application.dataPath 해시).</summary>
    private static string GetPrefsKey(string name)
    {
        return $"{PREFS_PREFIX}{name}.{GetProjectHash()}";
    }

    private static string GetProjectHash()
    {
        // FNV-1a 32bit. string.GetHashCode는 실행마다 같다는 보장이 없다.
        unchecked
        {
            var hash = 2166136261u;
            foreach (var c in Application.dataPath)
            {
                hash ^= c;
                hash *= 16777619u;
            }

            return hash.ToString("x8");
        }
    }

    #endregion

    #region Screen rects

    /// <summary>요소의 화면 좌표(포인트). 창을 열거나 레이아웃을 바꾼 같은 프레임에는 아직 계산되지 않는다.</summary>
    internal Rect ToScreenRect(VisualElement element)
    {
        if (element == null || element.panel == null)
            return default;

        // 패널 원점이 position 왼쪽 위다(탭 줄 높이는 rootVisualElement의 worldBound.y에 이미 들어 있다)
        var bound = element.worldBound;
        if (float.IsNaN(bound.x) || float.IsNaN(bound.y))
            return default;

        var origin = position.position;
        return new Rect(origin.x + bound.x, origin.y + bound.y, bound.width, bound.height);
    }

    #endregion
}
