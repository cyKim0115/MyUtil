using System;
using System.Collections.Generic;
using Unity.Hierarchy;
using Unity.Hierarchy.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Hierarchy 우클릭 메뉴에 「Prefab/Better Replace...」를 넣는다.
/// 새 UI Toolkit Hierarchy: 기본 「Prefab/Replace...」 바로 아래로 옮긴다(라벨을 못 찾으면 Prefab 서브메뉴 끝에 그대로 둔다).
/// 레거시 Hierarchy: GenericMenu에 끼워 넣을 수 없어 Prefab 서브메뉴 끝.
/// 메인 메뉴·Create 드롭다운에도 뜨는 MenuItem("GameObject/...")은 쓰지 않는다.
/// 새 Hierarchy 이벤트는 코드 리로드 때 구독이 풀리므로 [InitializeOnLoad]에서 매번 다시 건다.
/// </summary>
[InitializeOnLoad]
public static class BetterReplaceMenu
{
    public const string MENU_LABEL = "Prefab/Better Replace...";

    private const string REPLACE_LABEL = "Prefab/Replace...";
    private const string PREFAB_SUBMENU = "Prefab/";
    private const string REPLACE_KEYWORD = "Replace";

    private static GameObject _contextGameObject;

    static BetterReplaceMenu()
    {
        SceneHierarchyHooks.addItemsToGameObjectContextMenu -= OnAddItemsToGameObjectContextMenu;
        SceneHierarchyHooks.addItemsToGameObjectContextMenu += OnAddItemsToGameObjectContextMenu;

        HierarchyWindow.PopulateContextMenu -= OnPopulateContextMenu;
        HierarchyWindow.PopulateContextMenu += OnPopulateContextMenu;
    }

    /// <summary>레거시·새 Hierarchy 모두 부른다. 새 Hierarchy에서는 이어서 OnPopulateContextMenu가 위치를 옮긴다.</summary>
    private static void OnAddItemsToGameObjectContextMenu(GenericMenu menu, GameObject gameObject)
    {
        _contextGameObject = gameObject;
        if (gameObject == null)
            return;

        var content = new GUIContent(MENU_LABEL);
        menu.AddSeparator(PREFAB_SUBMENU);

        if (BetterReplaceUtility.CollectTargets(gameObject).Count == 0)
        {
            menu.AddDisabledItem(content, false);
            return;
        }

        var screenAnchor = GetLegacyScreenAnchor();
        menu.AddItem(content, false, () => BetterReplaceWindow.Open(gameObject, screenAnchor));
    }

    private static void OnPopulateContextMenu(HierarchyWindow window, HierarchyView view, HierarchyViewItem item, DropdownMenu menu)
    {
        var ownIndex = FindActionIndex(menu.MenuItems(), MENU_LABEL);
        if (ownIndex < 0)
            return;

        if (FindReplaceIndex(menu.MenuItems()) < 0)
            return;

        var contextGameObject = _contextGameObject;
        var isEnabled = contextGameObject != null && BetterReplaceUtility.CollectTargets(contextGameObject).Count > 0;

        // 레거시용으로 넣은 항목과 바로 앞 구분선을 빼고 Replace... 바로 다음에 다시 넣는다
        menu.RemoveItemAt(ownIndex);
        var items = menu.MenuItems();
        var separatorIndex = ownIndex - 1;
        if (separatorIndex >= 0 && separatorIndex < items.Count
            && items[separatorIndex] is DropdownMenuSeparator separator && separator.subMenuPath == PREFAB_SUBMENU)
        {
            menu.RemoveItemAt(separatorIndex);
        }

        var replaceIndex = FindReplaceIndex(menu.MenuItems());
        menu.InsertAction(replaceIndex + 1, MENU_LABEL,
            action => BetterReplaceWindow.Open(contextGameObject, GetScreenAnchor(window, action)),
            _ => isEnabled ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
    }

    private static int FindActionIndex(List<DropdownMenuItem> items, string label)
    {
        return items.FindIndex(menuItem => menuItem is DropdownMenuAction action && action.name == label);
    }

    private static int FindReplaceIndex(List<DropdownMenuItem> items)
    {
        var index = FindActionIndex(items, REPLACE_LABEL);
        if (index >= 0)
            return index;

        return items.FindIndex(menuItem => menuItem is DropdownMenuAction action
            && action.name != MENU_LABEL
            && action.name.StartsWith(PREFAB_SUBMENU, StringComparison.Ordinal)
            && action.name.IndexOf(REPLACE_KEYWORD, StringComparison.Ordinal) >= 0);
    }

    private static Vector2? GetScreenAnchor(HierarchyWindow window, DropdownMenuAction action)
    {
        if (window == null || action?.eventInfo == null)
            return null;

        var panelOffset = window.rootVisualElement.worldBound.position;
        return window.position.position + action.eventInfo.mousePosition - panelOffset;
    }

    private static Vector2? GetLegacyScreenAnchor()
    {
        if (Event.current == null)
            return null;

        try
        {
            return GUIUtility.GUIToScreenPoint(Event.current.mousePosition);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
