using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

/// <summary>
/// Better Replace 상시 창의 왼쪽 패널: 바뀔 대상 목록.
/// 선택을 따라가지 않는다. Hierarchy에서 끌어 놓거나 [선택 담기]로 담고, 줄 [×]·[전체 삭제]로 뺀다.
/// 담기 규칙은 BetterReplaceUtility.IsReplaceableTarget(private, 「여러 개일 때」 규칙)을 복사했다. 규칙을 고치면 두 곳을 함께 고친다.
/// 지금 화면(Stage) 밖의 대상은 흐리게 두고 교체에서 뺀다.
/// 지워진 대상은 목록에서 빼되 원래 자리를 기억해 두고, Undo·Redo로 되살아나면 그 자리로 돌려 넣는다.
/// 오브젝트는 EntityId로 다시 찾는다(Undo로 되살아난 오브젝트를 옛 참조가 가리키지 못하는 경우를 피한다).
/// </summary>
[Serializable]
internal sealed class BetterReplaceDockWindow_TargetList
{
    private const float AREA_PADDING = 6f;
    private const float ROW_HEIGHT = 20f;
    private const float DROP_ZONE_HEIGHT = 96f;
    private const float DROP_INSET = 6f;
    private const float DASH_LENGTH = 8f;
    private const float DASH_GAP = 5f;
    private const float OTHER_STAGE_OPACITY = 0.45f;
    private const string OTHER_STAGE_TAG = "다른 화면";

    private static readonly Color ACCENT_COLOR = new Color(0.26f, 0.53f, 0.96f, 1f);
    private static readonly Color DIM_TEXT_COLOR = new Color(0.55f, 0.55f, 0.55f, 1f);

    [SerializeField] private List<TargetEntry> _entries = new List<TargetEntry>();
    [SerializeField] private List<PrunedEntry> _pruned = new List<PrunedEntry>();

    [NonSerialized] private Action _onChanged;
    [NonSerialized] private BetterReplaceDockWindow.AddResult _lastAddResult;
    [NonSerialized] private bool _isDragHovering;

    [NonSerialized] private Label _headerLabel;
    [NonSerialized] private ListView _listView;
    [NonSerialized] private Label _hintLabel;
    [NonSerialized] private VisualElement _dropZone;

    #region Entries

    [Serializable]
    private sealed class TargetEntry
    {
        [SerializeField] private GameObject _gameObject;
        [SerializeField] private ulong _entityId;

        public TargetEntry(GameObject gameObject)
        {
            _gameObject = gameObject;
            _entityId = EntityId.ToULong(gameObject.GetEntityId());
        }

        /// <summary>살아 있는 오브젝트. 지워졌으면 null.</summary>
        public GameObject Resolve()
        {
            if (_entityId == 0UL && _gameObject != null)
                _entityId = EntityId.ToULong(_gameObject.GetEntityId());

            if (_entityId == 0UL)
                return null;

            var resolved = EditorUtility.EntityIdToObject(EntityId.FromULong(_entityId)) as GameObject;
            _gameObject = resolved;
            return resolved;
        }

        public bool Is(GameObject go)
        {
            return go != null && _entityId == EntityId.ToULong(go.GetEntityId());
        }
    }

    [Serializable]
    private sealed class PrunedEntry
    {
        [SerializeField] private TargetEntry _entry;
        [SerializeField] private int _index;

        public PrunedEntry(TargetEntry entry, int index)
        {
            _entry = entry;
            _index = index;
        }

        public TargetEntry Entry => _entry;
        public int Index => _index;
    }

    public int Count => _entries.Count;
    public BetterReplaceDockWindow.AddResult LastAddResult => _lastAddResult;

    public List<GameObject> GetAllTargets()
    {
        var targets = new List<GameObject>(_entries.Count);
        foreach (var entry in _entries)
        {
            var go = entry.Resolve();
            if (go != null)
                targets.Add(go);
        }

        return targets;
    }

    /// <summary>지금 화면에 있고 살아 있는 대상(교체될 것). 담은 순서.</summary>
    public List<GameObject> GetReplaceableTargets()
    {
        var targets = new List<GameObject>(_entries.Count);
        foreach (var entry in _entries)
        {
            var go = entry.Resolve();
            if (go != null && IsInCurrentStage(go))
                targets.Add(go);
        }

        return targets;
    }

    public int GetReplaceableCount()
    {
        var count = 0;
        foreach (var entry in _entries)
        {
            var go = entry.Resolve();
            if (go != null && IsInCurrentStage(go))
                count++;
        }

        return count;
    }

    public int GetOtherStageCount()
    {
        var count = 0;
        foreach (var entry in _entries)
        {
            var go = entry.Resolve();
            if (go != null && !IsInCurrentStage(go))
                count++;
        }

        return count;
    }

    private static bool IsInCurrentStage(GameObject go)
    {
        return StageUtility.GetStage(go) == StageUtility.GetCurrentStage();
    }

    private int IndexOf(GameObject go)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Is(go))
                return i;
        }

        return -1;
    }

    #endregion

    #region Bind

    public void Bind(Action onChanged)
    {
        _onChanged = onChanged;
        _entries ??= new List<TargetEntry>();
        _pruned ??= new List<PrunedEntry>();
    }

    #endregion

    #region Add · remove

    /// <summary>
    /// 담기 규칙으로 목록에 더한다. 에셋·프리팹 편집 화면 루트·프리팹 인스턴스 안쪽은 담지 못한다.
    /// 이미 있는 것은 「이미 있음」, 부모가 목록에 있으면 자식은 담지 못하고, 부모를 담으면 목록의 자식은 빠진다.
    /// </summary>
    public BetterReplaceDockWindow.AddResult AddTargets(IEnumerable<Object> objects)
    {
        var result = new BetterReplaceDockWindow.AddResult();
        var candidates = new List<GameObject>();

        if (objects != null)
        {
            foreach (var obj in objects)
            {
                if (obj == null)
                    continue;

                if (obj is not GameObject go)
                {
                    result.AddRejected(obj.name, "게임 오브젝트가 아님");
                    continue;
                }

                var reason = GetRejectReason(go);
                if (reason != null)
                {
                    result.AddRejected(go.name, reason);
                    continue;
                }

                if (candidates.Contains(go))
                    result.Duplicate++;
                else
                    candidates.Add(go);
            }
        }

        foreach (var go in candidates)
        {
            if (HasAncestorIn(go, candidates))
            {
                result.AddRejected(go.name, "부모와 함께 담음(부모만 담김)");
                continue;
            }

            if (IndexOf(go) >= 0)
            {
                result.Duplicate++;
                continue;
            }

            if (HasAncestorInEntries(go))
            {
                result.AddRejected(go.name, "부모가 목록에 있음");
                continue;
            }

            result.RemovedChildren += RemoveDescendantsOf(go);
            _entries.Add(new TargetEntry(go));
            result.Added++;
        }

        _lastAddResult = result;
        RefreshView();
        _onChanged?.Invoke();
        return result;
    }

    /// <summary>담을 수 있는 것이 하나라도 있으면 true(드래그 중 표시용, 목록은 바꾸지 않는다).</summary>
    public bool HasAddable(IEnumerable<Object> objects)
    {
        if (objects == null)
            return false;

        foreach (var obj in objects)
        {
            if (obj is GameObject go && go != null && GetRejectReason(go) == null && IndexOf(go) < 0 && !HasAncestorInEntries(go))
                return true;
        }

        return false;
    }

    public BetterReplaceDockWindow.AddResult AddSelection()
    {
        var selected = Selection.GetFiltered<GameObject>(SelectionMode.TopLevel | SelectionMode.ExcludePrefab | SelectionMode.Editable);
        return AddTargets(selected);
    }

    public bool Remove(GameObject go)
    {
        var index = IndexOf(go);
        return index >= 0 && RemoveAt(index);
    }

    public bool RemoveAt(int index)
    {
        if (index < 0 || index >= _entries.Count)
            return false;

        _entries.RemoveAt(index);
        RefreshView();
        _onChanged?.Invoke();
        return true;
    }

    public void Clear()
    {
        _entries.Clear();
        _pruned.Clear();
        _lastAddResult = null;
        RefreshView();
        _onChanged?.Invoke();
    }

    /// <summary>닫히는 프리팹 편집 화면의 대상은 다시 돌아오지 않으므로 기억하지 않고 뺀다.</summary>
    public void RemoveTargetsInScene(Scene scene)
    {
        var removed = _entries.RemoveAll(entry =>
        {
            var go = entry.Resolve();
            return go != null && go.scene == scene;
        });

        if (removed > 0)
        {
            RefreshView();
            _onChanged?.Invoke();
        }
    }

    private static string GetRejectReason(GameObject go)
    {
        if (EditorUtility.IsPersistent(go))
            return "프리팹 에셋(Hierarchy에서 끌어 오기)";

        var prefabStage = PrefabStageUtility.GetPrefabStage(go);
        if (prefabStage != null && prefabStage.prefabContentsRoot == go)
            return "프리팹 편집 화면의 루트";

        if (PrefabUtility.IsOutermostPrefabInstanceRoot(go))
            return null;

        return PrefabUtility.IsPartOfNonAssetPrefabInstance(go) ? "프리팹 인스턴스 안쪽 오브젝트" : null;
    }

    private static bool HasAncestorIn(GameObject go, List<GameObject> others)
    {
        for (var parent = go.transform.parent; parent != null; parent = parent.parent)
        {
            if (others.Contains(parent.gameObject))
                return true;
        }

        return false;
    }

    private bool HasAncestorInEntries(GameObject go)
    {
        for (var parent = go.transform.parent; parent != null; parent = parent.parent)
        {
            if (IndexOf(parent.gameObject) >= 0)
                return true;
        }

        return false;
    }

    private int RemoveDescendantsOf(GameObject ancestor)
    {
        return _entries.RemoveAll(entry =>
        {
            var go = entry.Resolve();
            return go != null && go != ancestor && go.transform.IsChildOf(ancestor.transform);
        });
    }

    #endregion

    #region Sync (지워짐 · Undo)

    /// <summary>
    /// 지워진 대상을 빼서 원래 자리와 함께 기억하고, 기억해 둔 것 중 되살아난 것을 그 자리로 돌려 넣는다.
    /// 자리는 빼기 직전 목록 기준이다. 낮은 자리부터 넣으면 교체 Undo·Redo 뒤 순서가 원래대로 맞는다.
    /// </summary>
    public bool SyncNow()
    {
        var changed = PruneDeadEntries();
        changed |= RestoreRevivedEntries();

        RefreshView();
        if (changed)
            _onChanged?.Invoke();

        return changed;
    }

    /// <summary>교체 뒤: 새로 만들어 바뀐 대상(옛것이 지워짐)은 기억해 두고, 새 오브젝트는 뒤에 더한다.</summary>
    public void OnReplaced(IReadOnlyList<GameObject> results)
    {
        PruneDeadEntries();

        if (results != null)
        {
            foreach (var go in results)
            {
                if (go != null && IndexOf(go) < 0)
                    _entries.Add(new TargetEntry(go));
            }
        }

        RefreshView();
        _onChanged?.Invoke();
    }

    private bool PruneDeadEntries()
    {
        var hasDead = false;
        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Resolve() != null)
                continue;

            _pruned.Add(new PrunedEntry(_entries[i], i));
            hasDead = true;
        }

        if (!hasDead)
            return false;

        _entries.RemoveAll(entry => entry.Resolve() == null);
        return true;
    }

    private bool RestoreRevivedEntries()
    {
        if (_pruned.Count == 0)
            return false;

        var revived = new List<PrunedEntry>();
        foreach (var pruned in _pruned)
        {
            if (pruned.Entry != null && pruned.Entry.Resolve() != null)
                revived.Add(pruned);
        }

        if (revived.Count == 0)
            return false;

        // 같은 자리끼리는 기억한 순서를 지킨다
        var order = new List<PrunedEntry>(revived);
        revived.Sort((a, b) =>
        {
            var byIndex = a.Index.CompareTo(b.Index);
            return byIndex != 0 ? byIndex : order.IndexOf(a).CompareTo(order.IndexOf(b));
        });

        var changed = false;
        foreach (var pruned in revived)
        {
            _pruned.Remove(pruned);

            var go = pruned.Entry.Resolve();
            if (IndexOf(go) >= 0)
                continue;

            _entries.Insert(Mathf.Clamp(pruned.Index, 0, _entries.Count), pruned.Entry);
            changed = true;
        }

        return changed;
    }

    #endregion

    #region Build UI

    public VisualElement Build()
    {
        var panel = new VisualElement { name = "better-replace-dock-targets" };
        panel.style.flexDirection = FlexDirection.Column;
        panel.style.paddingLeft = AREA_PADDING;
        panel.style.paddingRight = AREA_PADDING;
        panel.style.paddingTop = AREA_PADDING;
        panel.style.paddingBottom = AREA_PADDING;

        panel.Add(BuildHeader());

        _listView = new ListView(_entries, ROW_HEIGHT, MakeRow, BindRow)
        {
            name = "better-replace-dock-target-list",
            selectionType = SelectionType.None,
            virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
        };
        _listView.style.flexGrow = 1;
        _listView.style.flexBasis = 0;
        _listView.style.minHeight = ROW_HEIGHT * 2f;
        _listView.style.marginTop = 4;
        _listView.style.borderTopWidth = 1;
        _listView.style.borderBottomWidth = 1;
        _listView.style.borderLeftWidth = 1;
        _listView.style.borderRightWidth = 1;
        var borderColor = EditorGUIUtility.isProSkin ? new Color(0.14f, 0.14f, 0.14f, 1f) : new Color(0.6f, 0.6f, 0.6f, 1f);
        _listView.style.borderTopColor = borderColor;
        _listView.style.borderBottomColor = borderColor;
        _listView.style.borderLeftColor = borderColor;
        _listView.style.borderRightColor = borderColor;
        _listView.makeNoneElement = () => MakeEmptyLabel("비어 있음. 아래 칸에 끌어다 놓기");
        RegisterDropCallbacks(_listView);
        panel.Add(_listView);

        _hintLabel = new Label { name = "better-replace-dock-target-hint" };
        _hintLabel.style.marginTop = 4;
        _hintLabel.style.color = DIM_TEXT_COLOR;
        _hintLabel.style.flexShrink = 0;
        BetterReplaceDockWindow.SetSingleLine(_hintLabel);
        panel.Add(_hintLabel);

        panel.Add(BuildDropZone());

        RefreshView();
        return panel;
    }

    private VisualElement BuildHeader()
    {
        var header = new VisualElement();
        header.style.flexDirection = FlexDirection.Row;
        header.style.alignItems = Align.Center;
        header.style.flexShrink = 0;

        _headerLabel = new Label { name = "better-replace-dock-target-count" };
        _headerLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        _headerLabel.style.flexGrow = 1;
        _headerLabel.style.flexShrink = 1;
        BetterReplaceDockWindow.SetSingleLine(_headerLabel);
        header.Add(_headerLabel);

        var addSelectionButton = new Button(() => AddSelection())
        {
            name = "better-replace-dock-add-selection",
            text = "선택 담기",
            tooltip = "지금 선택한 오브젝트를 목록에 더합니다(씬 뷰에서 고른 것도 담을 수 있습니다)",
        };
        addSelectionButton.style.flexShrink = 0;
        header.Add(addSelectionButton);

        var clearButton = new Button(Clear)
        {
            name = "better-replace-dock-clear",
            text = "전체 삭제",
            tooltip = "목록을 비웁니다. 오브젝트는 지우지 않습니다",
        };
        clearButton.style.flexShrink = 0;
        clearButton.style.marginRight = 0;
        header.Add(clearButton);

        return header;
    }

    private VisualElement BuildDropZone()
    {
        _dropZone = new VisualElement { name = "better-replace-dock-target-drop" };
        _dropZone.style.height = DROP_ZONE_HEIGHT;
        _dropZone.style.flexShrink = 0;
        _dropZone.style.marginTop = 4;
        _dropZone.style.alignItems = Align.Center;
        _dropZone.style.justifyContent = Justify.Center;
        _dropZone.generateVisualContent += DrawDropZoneBorder;

        var label = new Label("Hierarchy에서 바꿀 오브젝트를 끌어다 놓기") { pickingMode = PickingMode.Ignore };
        label.style.unityTextAlign = TextAnchor.MiddleCenter;
        label.style.whiteSpace = WhiteSpace.Normal;
        label.style.marginLeft = DROP_INSET * 2f;
        label.style.marginRight = DROP_INSET * 2f;
        label.style.color = DIM_TEXT_COLOR;
        _dropZone.Add(label);

        RegisterDropCallbacks(_dropZone);
        return _dropZone;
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

    private VisualElement MakeRow()
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.paddingLeft = 2;
        row.style.height = ROW_HEIGHT;

        var icon = new Image { name = "icon", scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
        icon.style.width = 16;
        icon.style.height = 16;
        icon.style.marginRight = 4;
        icon.style.flexShrink = 0;
        row.Add(icon);

        var nameLabel = new Label { name = "name", pickingMode = PickingMode.Ignore };
        nameLabel.style.flexGrow = 1;
        nameLabel.style.flexShrink = 1;
        BetterReplaceDockWindow.SetSingleLine(nameLabel);
        row.Add(nameLabel);

        var sceneLabel = new Label { name = "scene", pickingMode = PickingMode.Ignore };
        sceneLabel.style.flexShrink = 0;
        sceneLabel.style.maxWidth = 110;
        sceneLabel.style.marginLeft = 4;
        sceneLabel.style.fontSize = 10;
        sceneLabel.style.color = DIM_TEXT_COLOR;
        BetterReplaceDockWindow.SetSingleLine(sceneLabel);
        row.Add(sceneLabel);

        var deleteButton = new Button { name = "delete", text = "×", tooltip = "목록에서 빼기(오브젝트는 그대로)" };
        deleteButton.style.flexShrink = 0;
        deleteButton.style.width = 20;
        deleteButton.style.height = 16;
        deleteButton.style.marginLeft = 4;
        deleteButton.style.marginRight = 2;
        deleteButton.style.paddingLeft = 0;
        deleteButton.style.paddingRight = 0;
        deleteButton.clicked += () =>
        {
            if (row.userData is int index)
                RemoveAt(index);
        };
        row.Add(deleteButton);

        row.RegisterCallback<ClickEvent>(evt =>
        {
            if (evt.target is VisualElement target && (target is Button || target.GetFirstAncestorOfType<Button>() != null))
                return;

            if (row.userData is int index)
                SelectTargetAt(index);
        });

        return row;
    }

    private void BindRow(VisualElement row, int index)
    {
        row.userData = index;
        if (index < 0 || index >= _entries.Count)
            return;

        var go = _entries[index].Resolve();
        var nameLabel = row.Q<Label>("name");
        var sceneLabel = row.Q<Label>("scene");
        var icon = row.Q<Image>("icon");

        if (go == null)
        {
            icon.image = null;
            nameLabel.text = "(지워짐)";
            sceneLabel.text = string.Empty;
            row.style.opacity = OTHER_STAGE_OPACITY;
            row.tooltip = string.Empty;
            return;
        }

        var isCurrent = IsInCurrentStage(go);
        icon.image = EditorGUIUtility.ObjectContent(go, typeof(GameObject)).image;
        nameLabel.text = go.name;
        sceneLabel.text = isCurrent ? go.scene.name : OTHER_STAGE_TAG;
        row.style.opacity = isCurrent ? 1f : OTHER_STAGE_OPACITY;
        row.tooltip = isCurrent ? GetHierarchyPath(go) : $"{GetHierarchyPath(go)}\n지금 화면 밖이라 교체하지 않습니다";
    }

    private void SelectTargetAt(int index)
    {
        if (index < 0 || index >= _entries.Count)
            return;

        var go = _entries[index].Resolve();
        if (go == null)
            return;

        Selection.activeGameObject = go;
        EditorGUIUtility.PingObject(go);
    }

    private static string GetHierarchyPath(GameObject go)
    {
        var path = go.name;
        for (var parent = go.transform.parent; parent != null; parent = parent.parent)
            path = $"{parent.name}/{path}";

        return $"{go.scene.name}: {path}";
    }

    #endregion

    #region View

    public void RefreshView()
    {
        if (_headerLabel == null)
            return;

        var replaceable = GetReplaceableCount();
        _headerLabel.text = $"바뀔 대상 {replaceable}개";
        _headerLabel.tooltip = "지금 화면에서 교체될 수 있는 대상 수";

        _listView.RefreshItems();
        UpdateHintLabel();
    }

    private void UpdateHintLabel()
    {
        var parts = new List<string>();
        var otherStage = GetOtherStageCount();
        if (otherStage > 0)
            parts.Add($"다른 화면 {otherStage}개 제외");

        if (_lastAddResult != null)
            parts.Add($"방금: {_lastAddResult.Summary}");

        var text = string.Join(" · ", parts);
        _hintLabel.text = text;
        _hintLabel.tooltip = _lastAddResult != null && _lastAddResult.Rejected > 0
            ? "담지 못함:\n" + string.Join("\n", _lastAddResult.RejectReasons)
            : string.Empty;
        _hintLabel.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
    }

    public VisualElement DropZoneElement => _dropZone;

    /// <summary>목록 index 줄의 [×] 버튼. 줄이 화면에 없으면 null.</summary>
    public VisualElement GetRowDeleteButton(int index)
    {
        var row = _listView?.GetRootElementForIndex(index);
        return row?.Q<Button>("delete");
    }

    public void ScrollToIndex(int index)
    {
        if (_listView != null && index >= 0 && index < _entries.Count)
            _listView.ScrollToItem(index);
    }

    #endregion

    #region Drop

    private void RegisterDropCallbacks(VisualElement element)
    {
        element.RegisterCallback<DragEnterEvent>(_ => SetDragHover(HasAddable(DragAndDrop.objectReferences)));
        element.RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
        element.RegisterCallback<DragPerformEvent>(OnDragPerform);
        element.RegisterCallback<DragLeaveEvent>(_ => SetDragHover(false));
        element.RegisterCallback<DragExitedEvent>(_ => SetDragHover(false));
    }

    private void OnDragUpdated(DragUpdatedEvent evt)
    {
        var canAdd = HasAddable(DragAndDrop.objectReferences);
        DragAndDrop.visualMode = canAdd ? DragAndDropVisualMode.Link : DragAndDropVisualMode.Rejected;
        SetDragHover(canAdd);
        evt.StopPropagation();
    }

    private void OnDragPerform(DragPerformEvent evt)
    {
        SetDragHover(false);

        var objects = DragAndDrop.objectReferences;
        if (!HasAddable(objects))
            return;

        DragAndDrop.AcceptDrag();
        AddTargets(objects);
        evt.StopPropagation();
    }

    private void SetDragHover(bool isHovering)
    {
        if (_isDragHovering == isHovering || _dropZone == null)
            return;

        _isDragHovering = isHovering;
        var hoverColor = isHovering ? new Color(ACCENT_COLOR.r, ACCENT_COLOR.g, ACCENT_COLOR.b, 0.15f) : Color.clear;
        _dropZone.style.backgroundColor = hoverColor;
        _listView.style.backgroundColor = isHovering ? hoverColor : StyleKeyword.Null;
        _dropZone.MarkDirtyRepaint();
    }

    private void DrawDropZoneBorder(MeshGenerationContext context)
    {
        var rect = _dropZone.contentRect;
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

    internal static void AddDashedLine(Painter2D painter, Vector2 from, Vector2 to)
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
}
