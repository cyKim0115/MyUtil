using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

/// <summary>
/// Better Replace 창 (Hierarchy 우클릭 Prefab/Better Replace...).
/// 위: 대상 요약·검색·프리팹 목록·[교체]. 가운데: 위 영역 높이를 바꾸는 핸들. 아래: 창 폭과 같은 정사각형 드롭 영역.
/// 기본 Replace 피커(aux 창)는 Project 창을 누르면 닫혀 드래그를 받을 수 없어서 포커스를 잃어도 남는 utility 창으로 만든다.
/// 드롭하면 그 프리팹을 선택만 하고, 적용은 [교체]·Enter·더블클릭으로 한다. Esc는 아무것도 바꾸지 않고 닫는다.
/// 에이전트 진입점: Open(...), HandleDroppedObjects, SelectPrefab, SetSearchText, SetTopHeight, ApplyReplace.
/// </summary>
public class BetterReplaceWindow : EditorWindow
{
    public const float WINDOW_WIDTH = 320f;
    public const float HANDLE_HEIGHT = 6f;
    public const float DROP_AREA_SIZE = WINDOW_WIDTH;
    public const float DEFAULT_TOP_HEIGHT = 300f;
    public const float MIN_TOP_HEIGHT = 160f;
    public const string TOP_HEIGHT_PREFS_KEY = "BetterReplace.TopHeight";

    private const string WINDOW_TITLE = "Better Replace";
    private const string PREFAB_SEARCH_FILTER = "t:Prefab";
    private const string PREFAB_SEARCH_FOLDER = "Assets";
    private const float ROW_HEIGHT = 20f;
    private const float AREA_PADDING = 6f;
    private const float DROP_INSET = 10f;
    private const float DASH_LENGTH = 8f;
    private const float DASH_GAP = 5f;
    private const float PREVIEW_SIZE = 192f;
    private const int PREVIEW_POLL_INTERVAL_MS = 100;
    private const int PREVIEW_POLL_MAX_COUNT = 50;
    private const int TARGET_NAMES_IN_SUMMARY = 3;
    private const double POSITION_SETTLE_SECONDS = 0.5d;

    private static readonly Color ACCENT_COLOR = new Color(0.26f, 0.53f, 0.96f, 1f);

    [SerializeField] private List<GameObject> _targets = new List<GameObject>();
    [SerializeField] private GameObject _selectedPrefab;
    [SerializeField] private float _topHeight = DEFAULT_TOP_HEIGHT;
    [SerializeField] private string _searchText = string.Empty;

    private readonly List<PrefabEntry> _allPrefabs = new List<PrefabEntry>();
    private readonly List<PrefabEntry> _filteredPrefabs = new List<PrefabEntry>();

    private bool _isApplied;
    private bool _isDragHovering;
    private float _dragStartScreenY;
    private float _dragStartTopHeight;
    private Vector2 _dragWindowOrigin;
    private Vector2 _lastAppliedOrigin;
    private double _lastAppliedTime = -1d;
    private int _previewPollCount;
    private IVisualElementScheduledItem _previewPollItem;

    private VisualElement _topArea;
    private Label _targetLabel;
    private ToolbarSearchField _searchField;
    private ListView _listView;
    private Label _selectedLabel;
    private Button _replaceButton;
    private IMGUIContainer _handle;
    private VisualElement _dropArea;
    private Image _dropPreview;
    private Label _dropNameLabel;
    private Label _dropHintLabel;

    #region Public API

    public IReadOnlyList<GameObject> Targets => _targets;
    public GameObject SelectedPrefab => _selectedPrefab;
    public float TopHeight => _topHeight;
    public string SearchText => _searchText;
    public int FilteredPrefabCount => _filteredPrefabs.Count;
    public int SelectedListIndex => _listView != null ? _listView.selectedIndex : -1;
    /// <summary>고른 프리팹을 넣을 수 없는 이유(프리팹 편집 화면의 순환 중첩). 넣을 수 있으면 null.</summary>
    public string BlockedReason => _selectedPrefab != null ? BetterReplaceUtility.GetCyclicNestingReason(GetAliveTargets(), _selectedPrefab) : null;
    public bool CanReplace => _replaceButton != null && _replaceButton.enabledSelf;
    public Rect DropAreaScreenRect => _dropArea != null ? ToScreenRect(_dropArea.worldBound) : default;
    public Rect HandleScreenRect => _handle != null ? ToScreenRect(_handle.worldBound) : default;

    /// <summary>우클릭한 오브젝트 기준으로 대상을 모아 창을 연다. 대상이 없으면 열지 않는다.</summary>
    public static BetterReplaceWindow Open(GameObject contextGameObject, Vector2? screenAnchor = null)
    {
        var targets = BetterReplaceUtility.CollectTargets(contextGameObject);
        if (targets.Count == 0)
        {
            Debug.LogWarning("[BetterReplaceWindow] 교체할 대상이 없습니다.");
            return null;
        }

        return Open(targets, screenAnchor);
    }

    /// <summary>대상을 직접 넘겨 창을 연다. screenAnchor는 창 왼쪽 위 화면 좌표(포인트), 없으면 메인 창 가운데.</summary>
    public static BetterReplaceWindow Open(IReadOnlyList<GameObject> targets, Vector2? screenAnchor = null)
    {
        foreach (var existing in Resources.FindObjectsOfTypeAll<BetterReplaceWindow>())
            existing.Close();

        var window = CreateInstance<BetterReplaceWindow>();
        window.titleContent = new GUIContent(WINDOW_TITLE);
        window._targets = new List<GameObject>(targets);
        window._topHeight = EditorPrefs.GetFloat(TOP_HEIGHT_PREFS_KEY, DEFAULT_TOP_HEIGHT);
        window.ShowUtility();
        window.PlaceNear(screenAnchor);
        window.Focus();
        return window;
    }

    /// <summary>드롭 영역에 놓은 것과 같은 처리. 프리팹을 찾으면 선택하고 true.</summary>
    public bool HandleDroppedObjects(IReadOnlyList<Object> objects)
    {
        var prefab = BetterReplaceUtility.ResolvePrefabAsset(objects);
        if (prefab == null)
            return false;

        SelectPrefab(prefab);
        return true;
    }

    /// <summary>프리팹을 선택하고 목록에서 보이게 한다. 검색에 걸려 안 보이면 검색을 비운다.</summary>
    public void SelectPrefab(GameObject prefab)
    {
        if (!BetterReplaceUtility.IsPrefabAssetRoot(prefab))
            return;

        var path = AssetDatabase.GetAssetPath(prefab);
        var index = IndexOfFiltered(path);

        if (index < 0 && !string.IsNullOrEmpty(_searchText))
        {
            SetSearchTextInternal(string.Empty);
            index = IndexOfFiltered(path);
        }

        if (index < 0)
        {
            AddPrefabEntry(path);
            RefreshFilter();
            index = IndexOfFiltered(path);
        }

        SetSelectedPrefab(prefab);

        if (_listView != null && index >= 0)
        {
            _listView.SetSelectionWithoutNotify(new[] { index });
            _listView.schedule.Execute(() => _listView.ScrollToItem(index));
        }
    }

    public void SetSearchText(string text)
    {
        SetSearchTextInternal(text ?? string.Empty);
    }

    /// <summary>위 영역 높이를 바꾸고 창 높이를 맞춘다(드롭 영역은 정사각형 유지). 창 위쪽 모서리는 그대로 둔다.</summary>
    public void SetTopHeight(float height)
    {
        SetTopHeight(height, GetWindowOrigin());
    }

    public void ApplyReplace()
    {
        if (_isApplied || _selectedPrefab == null)
            return;

        var aliveTargets = GetAliveTargets();
        if (aliveTargets.Count == 0)
        {
            ShowNotification(new GUIContent("교체할 대상이 없습니다"));
            return;
        }

        // 목록 더블클릭·Enter도 여기로 온다. 순환 중첩이면 교체하지 않고 창을 그대로 둔다
        var blockedReason = BetterReplaceUtility.GetCyclicNestingReason(aliveTargets, _selectedPrefab);
        if (blockedReason != null)
        {
            ShowNotification(new GUIContent(blockedReason));
            return;
        }

        _isApplied = true;
        BetterReplaceUtility.Replace(aliveTargets, _selectedPrefab);
        CloseLater();
    }

    #endregion

    #region Unity events

    private void CreateGUI()
    {
        LoadPrefabEntries();

        var root = rootVisualElement;
        root.style.flexDirection = FlexDirection.Column;
        root.RegisterCallback<KeyDownEvent>(OnRootKeyDown, TrickleDown.TrickleDown);

        root.Add(BuildTopArea());
        root.Add(BuildHandle());
        root.Add(BuildDropArea());

        RefreshFilter();
        UpdateSelectionViews();
        SyncListSelection(true);

        root.schedule.Execute(FocusSearchField);
    }

    private void OnFocus()
    {
        // 창을 눌러 포커스만 받았을 때도 Enter·Esc가 먹도록 키보드 포커스를 검색창에 둔다
        rootVisualElement.schedule.Execute(EnsureKeyboardFocus);
    }

    private void OnDisable()
    {
        _previewPollItem?.Pause();
    }

    private void EnsureKeyboardFocus()
    {
        if (rootVisualElement.focusController?.focusedElement != null)
            return;

        FocusSearchField();
    }

    #endregion

    #region Build UI

    private VisualElement BuildTopArea()
    {
        _topArea = new VisualElement { name = "better-replace-top" };
        _topArea.style.height = _topHeight;
        _topArea.style.flexShrink = 0;
        _topArea.style.paddingLeft = AREA_PADDING;
        _topArea.style.paddingRight = AREA_PADDING;
        _topArea.style.paddingTop = AREA_PADDING;
        _topArea.style.paddingBottom = AREA_PADDING;

        _targetLabel = new Label(BuildTargetSummary()) { tooltip = BuildTargetTooltip() };
        _targetLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        _targetLabel.style.marginBottom = 4;
        SetSingleLine(_targetLabel);
        _topArea.Add(_targetLabel);

        _searchField = new ToolbarSearchField();
        _searchField.style.width = StyleKeyword.Auto;
        _searchField.style.alignSelf = Align.Stretch;
        _searchField.style.marginLeft = 0;
        _searchField.style.marginRight = 0;
        _searchField.style.flexShrink = 0;
        _searchField.SetValueWithoutNotify(_searchText);
        _searchField.RegisterValueChangedCallback(evt =>
        {
            _searchText = evt.newValue ?? string.Empty;
            RefreshFilter();
        });
        _searchField.RegisterCallback<KeyDownEvent>(OnSearchKeyDown, TrickleDown.TrickleDown);
        _topArea.Add(_searchField);

        _listView = new ListView(_filteredPrefabs, ROW_HEIGHT, MakeRow, BindRow)
        {
            selectionType = SelectionType.Single,
            virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
        };
        _listView.style.flexGrow = 1;
        _listView.style.marginTop = 4;
        _listView.selectionChanged += OnListSelectionChanged;
        _listView.itemsChosen += _ => ApplyReplace();
        _topArea.Add(_listView);

        var bottomRow = new VisualElement();
        bottomRow.style.flexDirection = FlexDirection.Row;
        bottomRow.style.alignItems = Align.Center;
        bottomRow.style.marginTop = 4;
        bottomRow.style.flexShrink = 0;

        _selectedLabel = new Label();
        _selectedLabel.style.flexGrow = 1;
        _selectedLabel.style.flexShrink = 1;
        SetSingleLine(_selectedLabel);
        bottomRow.Add(_selectedLabel);

        _replaceButton = new Button(ApplyReplace) { text = "교체" };
        _replaceButton.style.width = 64;
        _replaceButton.style.flexShrink = 0;
        bottomRow.Add(_replaceButton);

        _topArea.Add(bottomRow);
        return _topArea;
    }

    private VisualElement BuildHandle()
    {
        _handle = new IMGUIContainer(OnHandleGUI) { name = "better-replace-handle" };
        _handle.style.height = HANDLE_HEIGHT;
        _handle.style.flexShrink = 0;
        return _handle;
    }

    private VisualElement BuildDropArea()
    {
        _dropArea = new VisualElement { name = "better-replace-drop" };
        _dropArea.style.width = DROP_AREA_SIZE;
        _dropArea.style.height = DROP_AREA_SIZE;
        _dropArea.style.flexShrink = 0;
        _dropArea.style.alignItems = Align.Center;
        _dropArea.style.justifyContent = Justify.Center;
        _dropArea.generateVisualContent += DrawDropAreaBorder;

        _dropPreview = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
        _dropPreview.style.width = PREVIEW_SIZE;
        _dropPreview.style.height = PREVIEW_SIZE;
        _dropArea.Add(_dropPreview);

        _dropNameLabel = new Label { pickingMode = PickingMode.Ignore };
        _dropNameLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        _dropNameLabel.style.fontSize = 13;
        _dropNameLabel.style.marginTop = 8;
        _dropNameLabel.style.maxWidth = DROP_AREA_SIZE - DROP_INSET * 4;
        _dropNameLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
        SetSingleLine(_dropNameLabel);
        _dropArea.Add(_dropNameLabel);

        _dropHintLabel = new Label { pickingMode = PickingMode.Ignore };
        _dropHintLabel.style.marginTop = 4;
        _dropHintLabel.style.color = new Color(0.5f, 0.5f, 0.5f, 1f);
        _dropHintLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
        _dropArea.Add(_dropHintLabel);

        _dropArea.RegisterCallback<DragEnterEvent>(OnDragEnter);
        _dropArea.RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
        _dropArea.RegisterCallback<DragPerformEvent>(OnDragPerform);
        _dropArea.RegisterCallback<DragLeaveEvent>(_ => SetDragHover(false));
        _dropArea.RegisterCallback<DragExitedEvent>(_ => SetDragHover(false));
        return _dropArea;
    }

    private static VisualElement MakeRow()
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.paddingLeft = 2;

        var icon = new Image { name = "icon", scaleMode = ScaleMode.ScaleToFit };
        icon.style.width = 16;
        icon.style.height = 16;
        icon.style.marginRight = 4;
        icon.style.flexShrink = 0;
        row.Add(icon);

        var label = new Label { name = "name" };
        label.style.flexGrow = 1;
        SetSingleLine(label);
        row.Add(label);
        return row;
    }

    private void BindRow(VisualElement row, int index)
    {
        if (index < 0 || index >= _filteredPrefabs.Count)
            return;

        var entry = _filteredPrefabs[index];
        row.tooltip = entry.Path;
        row.Q<Image>("icon").image = AssetDatabase.GetCachedIcon(entry.Path);
        row.Q<Label>("name").text = entry.Name;
    }

    private static void SetSingleLine(Label label)
    {
        label.style.whiteSpace = WhiteSpace.NoWrap;
        label.style.overflow = Overflow.Hidden;
        label.style.textOverflow = TextOverflow.Ellipsis;
    }

    #endregion

    #region Prefab list

    private sealed class PrefabEntry
    {
        public readonly string Path;
        public readonly string Name;
        public readonly string NameLower;
        public readonly string PathLower;

        public PrefabEntry(string path)
        {
            Path = path;
            Name = System.IO.Path.GetFileNameWithoutExtension(path);
            NameLower = Name.ToLowerInvariant();
            PathLower = path.ToLowerInvariant();
        }
    }

    private void LoadPrefabEntries()
    {
        _allPrefabs.Clear();

        var guids = AssetDatabase.FindAssets(PREFAB_SEARCH_FILTER, new[] { PREFAB_SEARCH_FOLDER });
        var seenPaths = new HashSet<string>();
        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path) || !seenPaths.Add(path))
                continue;

            _allPrefabs.Add(new PrefabEntry(path));
        }

        _allPrefabs.Sort(ComparePrefabEntries);
    }

    private void AddPrefabEntry(string path)
    {
        if (string.IsNullOrEmpty(path) || _allPrefabs.Exists(entry => entry.Path == path))
            return;

        _allPrefabs.Add(new PrefabEntry(path));
        _allPrefabs.Sort(ComparePrefabEntries);
    }

    private static int ComparePrefabEntries(PrefabEntry a, PrefabEntry b)
    {
        var byName = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        return byName != 0 ? byName : string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshFilter()
    {
        _filteredPrefabs.Clear();

        var terms = (_searchText ?? string.Empty).ToLowerInvariant()
            .Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

        foreach (var entry in _allPrefabs)
        {
            if (MatchesAll(entry, terms))
                _filteredPrefabs.Add(entry);
        }

        _listView?.RefreshItems();
        SyncListSelection(false);
    }

    private static bool MatchesAll(PrefabEntry entry, string[] terms)
    {
        foreach (var term in terms)
        {
            // '/'가 든 단어는 경로로, 나머지는 이름으로 찾는다
            var source = term.IndexOf('/') >= 0 ? entry.PathLower : entry.NameLower;
            if (source.IndexOf(term, StringComparison.Ordinal) < 0)
                return false;
        }

        return true;
    }

    private int IndexOfFiltered(string path)
    {
        return _filteredPrefabs.FindIndex(entry => entry.Path == path);
    }

    private void SetSearchTextInternal(string text)
    {
        _searchText = text;
        _searchField?.SetValueWithoutNotify(text);
        RefreshFilter();
    }

    private void SyncListSelection(bool scroll)
    {
        if (_listView == null)
            return;

        var index = _selectedPrefab != null ? IndexOfFiltered(AssetDatabase.GetAssetPath(_selectedPrefab)) : -1;
        if (index < 0)
        {
            _listView.SetSelectionWithoutNotify(Array.Empty<int>());
            return;
        }

        _listView.SetSelectionWithoutNotify(new[] { index });
        if (scroll)
            _listView.schedule.Execute(() => _listView.ScrollToItem(index));
    }

    private void OnListSelectionChanged(IEnumerable<object> items)
    {
        foreach (var item in items)
        {
            if (item is not PrefabEntry entry)
                continue;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.Path);
            if (prefab != null)
                SetSelectedPrefab(prefab);

            return;
        }
    }

    private void MoveListSelection(int delta)
    {
        if (_filteredPrefabs.Count == 0)
            return;

        var current = _listView.selectedIndex;
        var next = current < 0 ? (delta > 0 ? 0 : _filteredPrefabs.Count - 1) : Mathf.Clamp(current + delta, 0, _filteredPrefabs.Count - 1);
        _listView.selectedIndex = next;
        _listView.ScrollToItem(next);
    }

    #endregion

    #region Selection views

    private void SetSelectedPrefab(GameObject prefab)
    {
        _selectedPrefab = prefab;
        UpdateSelectionViews();
    }

    private void UpdateSelectionViews()
    {
        if (_selectedLabel == null)
            return;

        var hasPrefab = _selectedPrefab != null;
        var aliveTargets = GetAliveTargets();
        var blockedReason = hasPrefab ? BetterReplaceUtility.GetCyclicNestingReason(aliveTargets, _selectedPrefab) : null;
        _selectedLabel.text = blockedReason ?? (hasPrefab ? _selectedPrefab.name : "선택한 프리팹 없음");
        _selectedLabel.tooltip = hasPrefab ? AssetDatabase.GetAssetPath(_selectedPrefab) : string.Empty;
        _replaceButton.SetEnabled(hasPrefab && aliveTargets.Count > 0 && blockedReason == null);

        _dropPreview.style.display = hasPrefab ? DisplayStyle.Flex : DisplayStyle.None;
        _dropNameLabel.text = hasPrefab ? _selectedPrefab.name : "프리팹을 여기로 끌어다 놓기";
        _dropHintLabel.text = hasPrefab ? "다른 프리팹을 놓으면 그것으로 바뀝니다" : "Project 창이나 Hierarchy에서 끌어 옵니다";

        StartPreviewPoll();
    }

    private void StartPreviewPoll()
    {
        _previewPollCount = 0;
        _previewPollItem?.Pause();

        if (!UpdatePreviewImage())
            _previewPollItem = _dropArea.schedule.Execute(PollPreview).Every(PREVIEW_POLL_INTERVAL_MS);
    }

    private void PollPreview()
    {
        _previewPollCount++;
        if (UpdatePreviewImage() || _previewPollCount >= PREVIEW_POLL_MAX_COUNT)
            _previewPollItem?.Pause();
    }

    /// <summary>미리보기가 준비됐거나 더 기다릴 필요가 없으면 true.</summary>
    private bool UpdatePreviewImage()
    {
        if (_selectedPrefab == null)
        {
            _dropPreview.image = null;
            return true;
        }

        var preview = AssetPreview.GetAssetPreview(_selectedPrefab);
        _dropPreview.image = preview != null ? preview : AssetPreview.GetMiniThumbnail(_selectedPrefab);
        return preview != null;
    }

    private string BuildTargetSummary()
    {
        var alive = GetAliveTargets();
        if (alive.Count == 0)
            return "대상 없음";

        var shownCount = Mathf.Min(alive.Count, TARGET_NAMES_IN_SUMMARY);
        var names = new string[shownCount];
        for (var i = 0; i < shownCount; i++)
            names[i] = alive[i].name;

        var joined = string.Join(", ", names);
        return alive.Count > shownCount ? $"대상 {alive.Count}개: {joined}…" : $"대상 {alive.Count}개: {joined}";
    }

    private string BuildTargetTooltip()
    {
        var alive = GetAliveTargets();
        var names = new string[alive.Count];
        for (var i = 0; i < alive.Count; i++)
            names[i] = alive[i].name;

        return string.Join("\n", names);
    }

    private List<GameObject> GetAliveTargets()
    {
        var alive = new List<GameObject>();
        foreach (var target in _targets)
        {
            if (target != null)
                alive.Add(target);
        }

        return alive;
    }

    #endregion

    #region Keys

    private void OnRootKeyDown(KeyDownEvent evt)
    {
        switch (evt.keyCode)
        {
            case KeyCode.Escape:
                evt.StopImmediatePropagation();
                CloseLater();
                break;

            case KeyCode.Return:
            case KeyCode.KeypadEnter:
                if (_selectedPrefab == null)
                    return;

                evt.StopImmediatePropagation();
                ApplyReplace();
                break;
        }
    }

    private void OnSearchKeyDown(KeyDownEvent evt)
    {
        switch (evt.keyCode)
        {
            case KeyCode.DownArrow:
                MoveListSelection(1);
                evt.StopPropagation();
                break;

            case KeyCode.UpArrow:
                MoveListSelection(-1);
                evt.StopPropagation();
                break;
        }
    }

    private void FocusSearchField()
    {
        if (_searchField == null)
            return;

        var textField = _searchField.Q<TextField>();
        if (textField != null)
            textField.Focus();
        else
            _searchField.Focus();
    }

    private void CloseLater()
    {
        EditorApplication.delayCall += CloseIfAlive;
    }

    private void CloseIfAlive()
    {
        if (this != null)
            Close();
    }

    #endregion

    #region Handle

    private void OnHandleGUI()
    {
        var rect = new Rect(0f, 0f, WINDOW_WIDTH, HANDLE_HEIGHT);
        var controlId = GUIUtility.GetControlID(FocusType.Passive);
        var evt = Event.current;

        EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeVertical, controlId);

        switch (evt.GetTypeForControl(controlId))
        {
            case EventType.MouseDown:
                if (evt.button != 0 || !rect.Contains(evt.mousePosition))
                    break;

                GUIUtility.hotControl = controlId;
                _dragStartScreenY = GUIUtility.GUIToScreenPoint(evt.mousePosition).y;
                _dragStartTopHeight = _topHeight;
                _dragWindowOrigin = GetWindowOrigin();
                evt.Use();
                break;

            case EventType.MouseDrag:
                if (GUIUtility.hotControl != controlId)
                    break;

                // 핸들을 끄는 동안 창 위치는 바뀌지 않으므로 누를 때의 위치를 쓴다
                var screenY = GUIUtility.GUIToScreenPoint(evt.mousePosition).y;
                SetTopHeight(_dragStartTopHeight + screenY - _dragStartScreenY, _dragWindowOrigin);
                evt.Use();
                break;

            case EventType.MouseUp:
                if (GUIUtility.hotControl != controlId)
                    break;

                GUIUtility.hotControl = 0;
                EditorPrefs.SetFloat(TOP_HEIGHT_PREFS_KEY, _topHeight);
                evt.Use();
                break;

            case EventType.Repaint:
                DrawHandle(rect, GUIUtility.hotControl == controlId);
                break;
        }
    }

    private static void DrawHandle(Rect rect, bool isActive)
    {
        var background = EditorGUIUtility.isProSkin ? new Color(0.13f, 0.13f, 0.13f, 1f) : new Color(0.62f, 0.62f, 0.62f, 1f);
        EditorGUI.DrawRect(rect, isActive ? ACCENT_COLOR : background);

        var gripColor = EditorGUIUtility.isProSkin ? new Color(0.55f, 0.55f, 0.55f, 1f) : new Color(0.35f, 0.35f, 0.35f, 1f);
        var gripWidth = 36f;
        var gripRect = new Rect(rect.center.x - gripWidth * 0.5f, rect.center.y - 0.5f, gripWidth, 1f);
        EditorGUI.DrawRect(new Rect(gripRect.x, gripRect.y - 1f, gripRect.width, 1f), gripColor);
        EditorGUI.DrawRect(new Rect(gripRect.x, gripRect.y + 1f, gripRect.width, 1f), gripColor);
    }

    #endregion

    #region Drop area

    private void OnDragEnter(DragEnterEvent evt)
    {
        SetDragHover(BetterReplaceUtility.ResolvePrefabAsset(DragAndDrop.objectReferences) != null);
    }

    private void OnDragUpdated(DragUpdatedEvent evt)
    {
        var prefab = BetterReplaceUtility.ResolvePrefabAsset(DragAndDrop.objectReferences);
        DragAndDrop.visualMode = prefab != null ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
        SetDragHover(prefab != null);
        evt.StopPropagation();
    }

    private void OnDragPerform(DragPerformEvent evt)
    {
        SetDragHover(false);

        if (!HandleDroppedObjects(DragAndDrop.objectReferences))
            return;

        DragAndDrop.AcceptDrag();
        evt.StopPropagation();

        // 드래그가 끝난 뒤 이 창과 목록에 포커스를 줘서 바로 Enter로 적용할 수 있게 한다
        rootVisualElement.schedule.Execute(FocusListAfterDrop);
    }

    private void FocusListAfterDrop()
    {
        Focus();
        _listView?.Focus();
    }

    private void SetDragHover(bool isHovering)
    {
        if (_isDragHovering == isHovering)
            return;

        _isDragHovering = isHovering;
        _dropArea.style.backgroundColor = isHovering ? new Color(ACCENT_COLOR.r, ACCENT_COLOR.g, ACCENT_COLOR.b, 0.15f) : Color.clear;
        _dropArea.MarkDirtyRepaint();
    }

    private void DrawDropAreaBorder(MeshGenerationContext context)
    {
        var rect = _dropArea.contentRect;
        if (rect.width <= DROP_INSET * 2f || rect.height <= DROP_INSET * 2f)
            return;

        var min = new Vector2(rect.xMin + DROP_INSET, rect.yMin + DROP_INSET);
        var max = new Vector2(rect.xMax - DROP_INSET, rect.yMax - DROP_INSET);

        var painter = context.painter2D;
        painter.lineWidth = _isDragHovering ? 3f : 2f;
        painter.lineCap = LineCap.Butt;
        painter.strokeColor = _isDragHovering
            ? ACCENT_COLOR
            : (EditorGUIUtility.isProSkin ? new Color(0.45f, 0.45f, 0.45f, 1f) : new Color(0.5f, 0.5f, 0.5f, 1f));

        painter.BeginPath();
        AddDashedLine(painter, new Vector2(min.x, min.y), new Vector2(max.x, min.y));
        AddDashedLine(painter, new Vector2(max.x, min.y), new Vector2(max.x, max.y));
        AddDashedLine(painter, new Vector2(max.x, max.y), new Vector2(min.x, max.y));
        AddDashedLine(painter, new Vector2(min.x, max.y), new Vector2(min.x, min.y));
        painter.Stroke();
    }

    private static void AddDashedLine(Painter2D painter, Vector2 from, Vector2 to)
    {
        var length = Vector2.Distance(from, to);
        if (length <= 0f)
            return;

        var direction = (to - from) / length;
        for (var distance = 0f; distance < length; distance += DASH_LENGTH + DASH_GAP)
        {
            painter.MoveTo(from + direction * distance);
            painter.LineTo(from + direction * Mathf.Min(distance + DASH_LENGTH, length));
        }
    }

    #endregion

    #region Window rect

    private void PlaceNear(Vector2? screenAnchor)
    {
        var bounds = EditorGUIUtility.GetMainWindowPosition();
        var maxTopInBounds = bounds.height - HANDLE_HEIGHT - DROP_AREA_SIZE;
        _topHeight = Mathf.Clamp(_topHeight, MIN_TOP_HEIGHT, Mathf.Max(MIN_TOP_HEIGHT, maxTopInBounds));

        var height = GetWindowHeight();
        var anchor = screenAnchor ?? new Vector2(bounds.center.x - WINDOW_WIDTH * 0.5f, bounds.center.y - height * 0.5f);
        var x = Mathf.Clamp(anchor.x, bounds.xMin, Mathf.Max(bounds.xMin, bounds.xMax - WINDOW_WIDTH));
        var y = Mathf.Clamp(anchor.y, bounds.yMin, Mathf.Max(bounds.yMin, bounds.yMax - height));

        ApplyWindowRect(x, y);
    }

    private void SetTopHeight(float height, Vector2 windowOrigin)
    {
        _topHeight = Mathf.Clamp(height, MIN_TOP_HEIGHT, GetMaxTopHeight(windowOrigin.y));

        if (_topArea != null)
            _topArea.style.height = _topHeight;

        ApplyWindowRect(windowOrigin.x, windowOrigin.y);
    }

    /// <summary>
    /// 창 왼쪽 위 화면 좌표. position을 바꾼 직후 같은 프레임에는 getter가 잠시 (0,0)을 돌려주므로
    /// 그때는 마지막으로 정한 위치를 쓴다.
    /// </summary>
    private Vector2 GetWindowOrigin()
    {
        var current = position;
        var isJustApplied = _lastAppliedTime >= 0d && EditorApplication.timeSinceStartup - _lastAppliedTime < POSITION_SETTLE_SECONDS;
        if (isJustApplied && current.x == 0f && current.y == 0f)
            return _lastAppliedOrigin;

        return current.position;
    }

    private float GetMaxTopHeight(float windowY)
    {
        var bounds = EditorGUIUtility.GetMainWindowPosition();
        var bottom = windowY >= bounds.yMin && windowY < bounds.yMax
            ? bounds.yMax
            : windowY + Screen.currentResolution.height / EditorGUIUtility.pixelsPerPoint;

        return Mathf.Max(MIN_TOP_HEIGHT, bottom - windowY - HANDLE_HEIGHT - DROP_AREA_SIZE);
    }

    private float GetWindowHeight()
    {
        return _topHeight + HANDLE_HEIGHT + DROP_AREA_SIZE;
    }

    private void ApplyWindowRect(float x, float y)
    {
        var size = new Vector2(WINDOW_WIDTH, GetWindowHeight());

        // 폭과 높이를 고정한다. OS 테두리로는 바뀌지 않고, 높이는 핸들로만 바꾼다.
        maxSize = new Vector2(WINDOW_WIDTH, 100000f);
        minSize = size;
        maxSize = size;
        position = new Rect(x, y, size.x, size.y);

        _lastAppliedOrigin = new Vector2(x, y);
        _lastAppliedTime = EditorApplication.timeSinceStartup;
    }

    private Rect ToScreenRect(Rect panelRect)
    {
        var origin = GetWindowOrigin();
        return new Rect(origin.x + panelRect.x, origin.y + panelRect.y, panelRect.width, panelRect.height);
    }

    #endregion
}
