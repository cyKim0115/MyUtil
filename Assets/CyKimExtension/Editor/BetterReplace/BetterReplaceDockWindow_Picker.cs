using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

/// <summary>
/// Better Replace 상시 창의 오른쪽 패널: 넣을 프리팹 고르기.
/// 우클릭 Better Replace 창(BetterReplaceWindow.cs)의 위 영역·목록·고른 줄·드롭 영역·미리보기를 복사해 이식했다.
/// 원본 위치: 검색·목록 BuildTopArea·MakeRow·BindRow(약 227-373줄), 프리팹 목록·검색 규칙(377-513줄),
/// 고른 프리팹·미리보기(517-568줄), 검색 ↑↓(631-645줄), 드롭 영역(298-334줄, 736-815줄).
/// 검색 규칙·드롭 판정을 고치면 두 곳을 함께 고친다.
/// 원본과 다른 점: [교체] 버튼·대상 요약·Enter/Esc 처리·창 크기 코드는 없다. 더블클릭·Enter는 고르기만 한다.
/// 드롭 영역은 고정 320이 아니라 남은 칸 안의 가장 큰 정사각형이다. 위아래 비율은 창이 정한다.
/// </summary>
[Serializable]
internal sealed class BetterReplaceDockWindow_Picker
{
    private const string PREFAB_SEARCH_FILTER = "t:Prefab";
    private const string PREFAB_SEARCH_FOLDER = "Assets";
    private const float ROW_HEIGHT = 20f;
    private const float AREA_PADDING = 6f;
    private const float DROP_INSET = 10f;
    private const float PREVIEW_SIZE = 192f;
    private const float PREVIEW_SIZE_RATIO = 0.6f;
    private const float MIN_PREVIEW_SIZE = 24f;
    private const float MIN_SIZE_FOR_HINT = 180f;
    private const int PREVIEW_POLL_INTERVAL_MS = 100;
    private const int PREVIEW_POLL_MAX_COUNT = 50;

    private static readonly Color ACCENT_COLOR = new Color(0.26f, 0.53f, 0.96f, 1f);
    private static readonly Color DIM_TEXT_COLOR = new Color(0.5f, 0.5f, 0.5f, 1f);

    [SerializeField] private GameObject _selectedPrefab;
    [SerializeField] private string _searchText = string.Empty;

    [NonSerialized] private List<PrefabEntry> _allPrefabs = new List<PrefabEntry>();
    [NonSerialized] private List<PrefabEntry> _filteredPrefabs = new List<PrefabEntry>();
    [NonSerialized] private Action _onChanged;
    [NonSerialized] private bool _isDragHovering;
    [NonSerialized] private int _previewPollCount;
    [NonSerialized] private IVisualElementScheduledItem _previewPollItem;

    [NonSerialized] private ToolbarSearchField _searchField;
    [NonSerialized] private ListView _listView;
    [NonSerialized] private Label _selectedNameLabel;
    [NonSerialized] private Label _selectedPathLabel;
    [NonSerialized] private VisualElement _dropContainer;
    [NonSerialized] private VisualElement _dropArea;
    [NonSerialized] private Image _dropPreview;
    [NonSerialized] private Label _dropNameLabel;
    [NonSerialized] private Label _dropHintLabel;

    public GameObject SelectedPrefab => _selectedPrefab;
    public string SearchText => _searchText;
    public int FilteredPrefabCount => _filteredPrefabs.Count;
    public int SelectedListIndex => _listView != null ? _listView.selectedIndex : -1;
    public VisualElement DropAreaElement => _dropArea;

    public void Bind(Action onChanged)
    {
        _onChanged = onChanged;
        _allPrefabs ??= new List<PrefabEntry>();
        _filteredPrefabs ??= new List<PrefabEntry>();
        _searchText ??= string.Empty;
    }

    public void Unbind()
    {
        _previewPollItem?.Pause();
    }

    #region Public API

    /// <summary>드롭 영역에 놓은 것과 같은 처리. 프리팹을 찾으면 고르고 true.</summary>
    public bool HandleDroppedObjects(IReadOnlyList<Object> objects)
    {
        var prefab = BetterReplaceUtility.ResolvePrefabAsset(objects);
        if (prefab == null)
            return false;

        SelectPrefab(prefab);
        return true;
    }

    /// <summary>프리팹을 고르고 목록에서 보이게 한다. 검색에 걸려 안 보이면 검색을 비운다.</summary>
    public void SelectPrefab(GameObject prefab)
    {
        if (!BetterReplaceUtility.IsPrefabAssetRoot(prefab))
            return;

        var path = AssetDatabase.GetAssetPath(prefab);
        var index = IndexOfFiltered(path);

        if (index < 0 && !string.IsNullOrEmpty(_searchText))
        {
            SetSearchText(string.Empty);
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
        _searchText = text ?? string.Empty;
        _searchField?.SetValueWithoutNotify(_searchText);
        RefreshFilter();
    }

    /// <summary>프리팹 목록을 다시 읽는다(에셋이 바뀐 뒤). 고른 프리팹과 검색어는 그대로 둔다.</summary>
    public void ReloadPrefabEntries()
    {
        LoadPrefabEntries();

        // 고른 프리팹이 지워졌으면 고르기를 푼다
        if (_selectedPrefab == null)
            SetSelectedPrefab(null);

        RefreshFilter();
    }

    #endregion

    #region Build UI

    public VisualElement BuildTopArea()
    {
        LoadPrefabEntries();

        var topArea = new VisualElement { name = "better-replace-dock-picker-top" };
        topArea.style.flexShrink = 0;
        topArea.style.paddingLeft = AREA_PADDING;
        topArea.style.paddingRight = AREA_PADDING;
        topArea.style.paddingTop = AREA_PADDING;
        topArea.style.paddingBottom = AREA_PADDING;

        var title = new Label("넣을 프리팹");
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        title.style.marginBottom = 4;
        title.style.flexShrink = 0;
        topArea.Add(title);

        _searchField = new ToolbarSearchField { name = "better-replace-dock-search" };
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
        topArea.Add(_searchField);

        _listView = new ListView(_filteredPrefabs, ROW_HEIGHT, MakeRow, BindRow)
        {
            name = "better-replace-dock-prefab-list",
            selectionType = SelectionType.Single,
            virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
        };
        _listView.style.flexGrow = 1;
        _listView.style.flexBasis = 0;
        _listView.style.minHeight = ROW_HEIGHT;
        _listView.style.marginTop = 4;
        _listView.makeNoneElement = () => MakeEmptyLabel("검색 결과 없음");
        _listView.selectionChanged += OnListSelectionChanged;
        topArea.Add(_listView);

        var selectedRow = new VisualElement();
        selectedRow.style.flexDirection = FlexDirection.Row;
        selectedRow.style.alignItems = Align.Center;
        selectedRow.style.marginTop = 4;
        selectedRow.style.flexShrink = 0;

        _selectedNameLabel = new Label { name = "better-replace-dock-selected-name" };
        _selectedNameLabel.style.flexShrink = 0;
        _selectedNameLabel.style.maxWidth = Length.Percent(60);
        _selectedNameLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        BetterReplaceDockWindow.SetSingleLine(_selectedNameLabel);
        selectedRow.Add(_selectedNameLabel);

        _selectedPathLabel = new Label { name = "better-replace-dock-selected-path" };
        _selectedPathLabel.style.flexGrow = 1;
        _selectedPathLabel.style.flexShrink = 1;
        _selectedPathLabel.style.marginLeft = 6;
        _selectedPathLabel.style.color = DIM_TEXT_COLOR;
        BetterReplaceDockWindow.SetSingleLine(_selectedPathLabel);
        selectedRow.Add(_selectedPathLabel);

        topArea.Add(selectedRow);
        return topArea;
    }

    /// <summary>남은 칸 전체를 받는 칸. 안에 가장 큰 정사각형 드롭 영역을 가운데 둔다.</summary>
    public VisualElement BuildDropContainer()
    {
        _dropContainer = new VisualElement { name = "better-replace-dock-picker-drop-container" };
        _dropContainer.style.flexGrow = 1;
        _dropContainer.style.flexShrink = 1;
        _dropContainer.style.flexBasis = 0;
        _dropContainer.style.minHeight = 0;
        _dropContainer.style.overflow = Overflow.Hidden;
        _dropContainer.style.alignItems = Align.Center;
        _dropContainer.style.justifyContent = Justify.Center;
        _dropContainer.RegisterCallback<GeometryChangedEvent>(_ => ApplyDropAreaSize());

        _dropArea = new VisualElement { name = "better-replace-dock-prefab-drop" };
        _dropArea.style.flexShrink = 0;
        _dropArea.style.flexGrow = 0;
        _dropArea.style.alignItems = Align.Center;
        _dropArea.style.justifyContent = Justify.Center;
        _dropArea.generateVisualContent += DrawDropAreaBorder;

        _dropPreview = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
        _dropPreview.style.width = PREVIEW_SIZE;
        _dropPreview.style.height = PREVIEW_SIZE;
        _dropPreview.style.flexShrink = 0;
        _dropArea.Add(_dropPreview);

        _dropNameLabel = new Label { pickingMode = PickingMode.Ignore };
        _dropNameLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        _dropNameLabel.style.fontSize = 13;
        _dropNameLabel.style.marginTop = 8;
        _dropNameLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
        BetterReplaceDockWindow.SetSingleLine(_dropNameLabel);
        _dropArea.Add(_dropNameLabel);

        _dropHintLabel = new Label { pickingMode = PickingMode.Ignore };
        _dropHintLabel.style.marginTop = 4;
        _dropHintLabel.style.color = DIM_TEXT_COLOR;
        _dropHintLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
        _dropHintLabel.style.whiteSpace = WhiteSpace.Normal;
        _dropArea.Add(_dropHintLabel);

        _dropArea.RegisterCallback<DragEnterEvent>(OnDragEnter);
        _dropArea.RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
        _dropArea.RegisterCallback<DragPerformEvent>(OnDragPerform);
        _dropArea.RegisterCallback<DragLeaveEvent>(_ => SetDragHover(false));
        _dropArea.RegisterCallback<DragExitedEvent>(_ => SetDragHover(false));

        _dropContainer.Add(_dropArea);
        return _dropContainer;
    }

    /// <summary>UI를 만든 뒤: 목록 거르기, 고른 프리팹 표시, 목록 위치 맞추기.</summary>
    public void AfterBuild()
    {
        RefreshFilter();
        UpdateSelectionViews();
        SyncListSelection(true);
    }

    private void ApplyDropAreaSize()
    {
        var size = _dropContainer.layout.size;
        if (float.IsNaN(size.x) || float.IsNaN(size.y))
            return;

        var side = Mathf.Floor(Mathf.Max(0f, Mathf.Min(size.x, size.y)));
        if (!Mathf.Approximately(_dropArea.resolvedStyle.width, side) || !Mathf.Approximately(_dropArea.resolvedStyle.height, side))
        {
            _dropArea.style.width = side;
            _dropArea.style.height = side;
        }

        var previewSize = Mathf.Clamp(Mathf.Floor(side * PREVIEW_SIZE_RATIO), MIN_PREVIEW_SIZE, PREVIEW_SIZE);
        _dropPreview.style.width = previewSize;
        _dropPreview.style.height = previewSize;
        _dropNameLabel.style.maxWidth = Mathf.Max(0f, side - DROP_INSET * 4f);
        _dropHintLabel.style.maxWidth = Mathf.Max(0f, side - DROP_INSET * 4f);
        _dropHintLabel.style.display = side >= MIN_SIZE_FOR_HINT ? DisplayStyle.Flex : DisplayStyle.None;
        _dropArea.MarkDirtyRepaint();
    }

    private static Label MakeEmptyLabel(string text)
    {
        var label = new Label(text);
        label.style.color = new Color(0.5f, 0.5f, 0.5f, 1f);
        label.style.unityTextAlign = TextAnchor.MiddleCenter;
        label.style.whiteSpace = WhiteSpace.Normal;
        label.style.paddingTop = 6;
        return label;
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
        BetterReplaceDockWindow.SetSingleLine(label);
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

    #endregion

    #region Selection views

    private void SetSelectedPrefab(GameObject prefab)
    {
        _selectedPrefab = prefab;
        UpdateSelectionViews();
        _onChanged?.Invoke();
    }

    private void UpdateSelectionViews()
    {
        if (_selectedNameLabel == null || _dropArea == null)
            return;

        var hasPrefab = _selectedPrefab != null;
        var path = hasPrefab ? AssetDatabase.GetAssetPath(_selectedPrefab) : string.Empty;
        _selectedNameLabel.text = hasPrefab ? _selectedPrefab.name : "고른 프리팹 없음";
        _selectedPathLabel.text = hasPrefab ? System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/') : string.Empty;
        _selectedPathLabel.tooltip = path;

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
        BetterReplaceDockWindow_TargetList.AddDashedLine(painter, new Vector2(min.x, min.y), new Vector2(max.x, min.y));
        BetterReplaceDockWindow_TargetList.AddDashedLine(painter, new Vector2(max.x, min.y), new Vector2(max.x, max.y));
        BetterReplaceDockWindow_TargetList.AddDashedLine(painter, new Vector2(max.x, max.y), new Vector2(min.x, max.y));
        BetterReplaceDockWindow_TargetList.AddDashedLine(painter, new Vector2(min.x, max.y), new Vector2(min.x, min.y));
        painter.Stroke();
    }

    #endregion
}
