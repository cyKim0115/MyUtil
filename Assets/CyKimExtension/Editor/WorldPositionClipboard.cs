using System.Collections.Generic;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

/// <summary>
/// 월드 위치 복사·붙여넣기 (아트 배치용).
/// Alt+Shift+C: 활성 오브젝트의 월드 위치 복사 / Alt+Shift+V: 선택한 하이어라키 오브젝트들을 그 월드 위치로 이동.
/// 회전·스케일은 건드리지 않는다. 키는 Edit > Shortcuts의 CyKimExtension 항목에서 바꿀 수 있다.
/// </summary>
public static class WorldPositionClipboard
{
    private const string SESSION_HAS_KEY = "WorldPositionClipboard.Has";
    private const string SESSION_VALUE_KEY = "WorldPositionClipboard.Value";
    private const string UNDO_NAME = "월드 위치 붙여넣기";

    #region Shortcuts

    [Shortcut("CyKimExtension/월드 위치 복사", KeyCode.C, ShortcutModifiers.Alt | ShortcutModifiers.Shift)]
    private static void OnCopyShortcut()
    {
        Copy(Selection.activeTransform);
    }

    [Shortcut("CyKimExtension/월드 위치 붙여넣기", KeyCode.V, ShortcutModifiers.Alt | ShortcutModifiers.Shift)]
    private static void OnPasteShortcut()
    {
        PasteToSelection();
    }

    #endregion

    #region Menus

    [MenuItem("GameObject/월드 위치/복사 (Alt+Shift+C)", false, 49)]
    private static void OnCopyMenu()
    {
        Copy(Selection.activeTransform);
    }

    [MenuItem("GameObject/월드 위치/복사 (Alt+Shift+C)", true)]
    private static bool ValidateCopyMenu()
    {
        return Selection.activeTransform != null;
    }

    [MenuItem("GameObject/월드 위치/붙여넣기 (Alt+Shift+V)", false, 49)]
    private static void OnPasteMenu()
    {
        PasteToSelection();
    }

    [MenuItem("GameObject/월드 위치/붙여넣기 (Alt+Shift+V)", true)]
    private static bool ValidatePasteMenu()
    {
        return HasCopiedPosition() && Selection.gameObjects.Length > 0;
    }

    [MenuItem("CONTEXT/Transform/월드 위치 복사")]
    private static void OnCopyContext(MenuCommand command)
    {
        Copy(command.context as Transform);
    }

    // 인스펙터에서 여러 개를 선택하면 오브젝트마다 한 번씩 불린다.
    [MenuItem("CONTEXT/Transform/월드 위치 붙여넣기")]
    private static void OnPasteContext(MenuCommand command)
    {
        if (command.context is Transform target && HasCopiedPosition())
            Paste(new List<Transform> { target });
    }

    [MenuItem("CONTEXT/Transform/월드 위치 붙여넣기", true)]
    private static bool ValidatePasteContext()
    {
        return HasCopiedPosition();
    }

    #endregion

    private static void Copy(Transform source)
    {
        if (source == null)
        {
            Notify("월드 위치 복사: 선택한 오브젝트가 없습니다");
            return;
        }

        Vector3 position = source.position;
        SessionState.SetVector3(SESSION_VALUE_KEY, position);
        SessionState.SetBool(SESSION_HAS_KEY, true);
        Notify($"월드 위치 복사: {source.name} {FormatPosition(position)}");
    }

    private static void PasteToSelection()
    {
        if (!HasCopiedPosition())
        {
            Notify("월드 위치 붙여넣기: 먼저 Alt+Shift+C로 복사하세요");
            return;
        }

        // Selection.transforms는 부모가 함께 선택된 자식을 빼므로 gameObjects로 모두 모은다.
        List<Transform> targets = new List<Transform>();
        foreach (GameObject go in Selection.gameObjects)
        {
            // 프로젝트 창의 프리팹 에셋은 제외하고 하이어라키 오브젝트만.
            if (go != null && !EditorUtility.IsPersistent(go))
                targets.Add(go.transform);
        }

        if (targets.Count == 0)
        {
            Notify("월드 위치 붙여넣기: 하이어라키에서 오브젝트를 선택하세요");
            return;
        }

        Paste(targets);
    }

    private static void Paste(List<Transform> targets)
    {
        Vector3 position = SessionState.GetVector3(SESSION_VALUE_KEY, Vector3.zero);

        // 부모를 먼저 옮겨야 자식이 마지막에 정확히 그 위치에 놓인다.
        targets.Sort((a, b) => GetDepth(a).CompareTo(GetDepth(b)));

        Undo.RecordObjects(targets.ToArray(), UNDO_NAME);
        foreach (Transform t in targets)
        {
            t.position = position;
            PrefabUtility.RecordPrefabInstancePropertyModifications(t);
        }

        Notify(targets.Count == 1
            ? $"월드 위치 붙여넣기: {targets[0].name} {FormatPosition(position)}"
            : $"월드 위치 붙여넣기: {targets.Count}개 {FormatPosition(position)}");
    }

    private static bool HasCopiedPosition()
    {
        return SessionState.GetBool(SESSION_HAS_KEY, false);
    }

    private static int GetDepth(Transform t)
    {
        int depth = 0;
        for (Transform p = t.parent; p != null; p = p.parent)
            depth++;
        return depth;
    }

    private static string FormatPosition(Vector3 position)
    {
        return $"({position.x:0.###}, {position.y:0.###}, {position.z:0.###})";
    }

    private static void Notify(string message)
    {
        EditorWindow window = EditorWindow.focusedWindow;
        if (window != null)
            window.ShowNotification(new GUIContent(message), 1.5f);
    }
}
