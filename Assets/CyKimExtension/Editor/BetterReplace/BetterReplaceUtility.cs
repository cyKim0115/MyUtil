using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Better Replace 교체 로직.
/// 기본 Hierarchy 「Prefab/Replace...」와 같은 규칙으로 대상을 모으고 바꾸되,
/// 교체 뒤 localPosition·localRotation·localScale(RectTransform이면 앵커·pivot·sizeDelta·anchoredPosition3D까지)을 원래 값으로 되돌린다.
/// 기본 Replace는 localScale이 default override가 아니라서 새 프리팹 루트의 scale로 돌아간다.
/// 에이전트는 MCP execute_code로 CollectTargets·Replace·ResolvePrefabAsset를 직접 부른다.
/// </summary>
public static class BetterReplaceUtility
{
    public const string UNDO_NAME = "Better Replace";

    private const string LOG_PREFIX = "[BetterReplaceUtility]";

    #region Targets

    /// <summary>
    /// 기본 Replace(FindGameObjectsToReplace)와 같은 규칙으로 교체 대상을 모은다.
    /// 우클릭한 것이 선택 밖이면 그것 하나, 선택 안이면 선택의 최상위 오브젝트들.
    /// 가장 바깥 프리팹 인스턴스 루트와 일반 GameObject만 남긴다.
    /// </summary>
    public static List<GameObject> CollectTargets(GameObject contextGameObject)
    {
        var targets = new List<GameObject>();

        if (contextGameObject != null && !Selection.Contains(contextGameObject))
        {
            if (IsReplaceableTarget(contextGameObject, true))
                targets.Add(contextGameObject);

            return targets;
        }

        var selected = Selection.GetFiltered<GameObject>(SelectionMode.TopLevel | SelectionMode.ExcludePrefab | SelectionMode.Editable);
        foreach (var go in selected)
        {
            if (IsReplaceableTarget(go, false))
                targets.Add(go);
        }

        return targets;
    }

    private static bool IsReplaceableTarget(GameObject go, bool isSingle)
    {
        if (go == null || EditorUtility.IsPersistent(go))
            return false;

        // Prefab Mode 루트는 교체할 수 없다
        var prefabStage = PrefabStageUtility.GetPrefabStage(go);
        if (prefabStage != null && prefabStage.prefabContentsRoot == go)
            return false;

        if (PrefabUtility.IsOutermostPrefabInstanceRoot(go))
            return true;

        // 기본 Replace와 같다: 하나일 때는 프리팹과 무관한 것만, 여러 개일 때는 인스턴스 안쪽이 아닌 것만
        return isSingle ? !PrefabUtility.IsPartOfAnyPrefab(go) : !PrefabUtility.IsPartOfNonAssetPrefabInstance(go);
    }

    #endregion

    #region Prefab asset

    /// <summary>
    /// 끌어 온 오브젝트에서 교체에 쓸 프리팹 에셋 루트를 찾는다.
    /// 프리팹 에셋 루트는 그대로, Hierarchy의 프리팹 인스턴스는 가장 가까운 인스턴스 루트의 원본 에셋. 그 밖은 null.
    /// </summary>
    public static GameObject ResolvePrefabAsset(IReadOnlyList<Object> objects)
    {
        if (objects == null)
            return null;

        foreach (var obj in objects)
        {
            var prefab = ResolvePrefabAsset(obj);
            if (prefab != null)
                return prefab;
        }

        return null;
    }

    public static GameObject ResolvePrefabAsset(Object obj)
    {
        if (obj is not GameObject go)
            return null;

        if (EditorUtility.IsPersistent(go))
            return IsPrefabAssetRoot(go) ? go : null;

        var instanceRoot = PrefabUtility.GetNearestPrefabInstanceRoot(go);
        if (instanceRoot == null)
            return null;

        var source = PrefabUtility.GetCorrespondingObjectFromSource(instanceRoot);
        return IsPrefabAssetRoot(source) ? source : null;
    }

    public static bool IsPrefabAssetRoot(GameObject go)
    {
        return go != null
            && EditorUtility.IsPersistent(go)
            && PrefabUtility.IsPartOfPrefabAsset(go)
            && go.transform.parent == null;
    }

    #endregion

    #region Cyclic nesting

    /// <summary>
    /// 프리팹 편집 화면(stageAssetPath)에 prefabAsset을 넣으면 순환 중첩이 되는지 보고, 그렇다면 이유 문구를 돌려준다(아니면 null).
    /// 편집 중인 프리팹 자신이거나, 그것을 품은 프리팹(중첩 인스턴스 몇 단계든, Variant 베이스 포함)이면 막는다.
    /// 저장된 에셋의 의존성(AssetDatabase.GetDependencies 재귀)으로 판정한다. stageAssetPath가 비면(메인 화면) 검사하지 않는다.
    /// </summary>
    public static string GetCyclicNestingReason(string stageAssetPath, GameObject prefabAsset)
    {
        if (string.IsNullOrEmpty(stageAssetPath) || prefabAsset == null)
            return null;

        var prefabPath = AssetDatabase.GetAssetPath(prefabAsset);
        if (string.IsNullOrEmpty(prefabPath))
            return null;

        if (stageAssetPath == prefabPath)
            return "편집 중인 프리팹은 그 화면 안에 넣을 수 없습니다";

        if (Array.IndexOf(AssetDatabase.GetDependencies(prefabPath, true), stageAssetPath) >= 0)
            return $"{prefabAsset.name}이(가) 편집 중인 {System.IO.Path.GetFileNameWithoutExtension(stageAssetPath)}을(를) 품고 있어 넣을 수 없습니다(순환 중첩)";

        return null;
    }

    /// <summary>대상들이 있는 프리팹 편집 화면 기준으로 판정한다. 대상이 메인 화면에 있으면 null.</summary>
    public static string GetCyclicNestingReason(IReadOnlyList<GameObject> targets, GameObject prefabAsset)
    {
        if (targets == null)
            return null;

        foreach (var target in targets)
        {
            if (target == null)
                continue;

            var prefabStage = PrefabStageUtility.GetPrefabStage(target);
            var reason = prefabStage != null ? GetCyclicNestingReason(prefabStage.assetPath, prefabAsset) : null;
            if (reason != null)
                return reason;
        }

        return null;
    }

    #endregion

    #region Replace

    /// <summary>
    /// 대상을 프리팹으로 바꾸고 local 위치·회전·scale을 원래 값으로 둔다. Undo 한 번에 모두 되돌아간다.
    /// 실패한 대상은 경고만 남기고 넘어간다. 프리팹 편집 화면에서 순환 중첩이 되면 아무것도 바꾸지 않는다. 바뀐 오브젝트 목록을 돌려주고 그것을 선택한다.
    /// </summary>
    public static List<GameObject> Replace(IReadOnlyList<GameObject> targets, GameObject prefabAsset)
    {
        var replaced = new List<GameObject>();

        if (targets == null || targets.Count == 0)
            return replaced;

        if (!IsPrefabAssetRoot(prefabAsset))
        {
            Debug.LogWarning($"{LOG_PREFIX} 프리팹 에셋 루트가 아닙니다: {(prefabAsset != null ? prefabAsset.name : "null")}");
            return replaced;
        }

        // 두 창이 버튼을 막지만, 직접 부른 경우도 순환 중첩은 만들지 않는다
        var cyclicReason = GetCyclicNestingReason(targets, prefabAsset);
        if (cyclicReason != null)
        {
            Debug.LogWarning($"{LOG_PREFIX} 교체하지 않았습니다: {cyclicReason}");
            return replaced;
        }

        Undo.IncrementCurrentGroup();
        var undoGroup = Undo.GetCurrentGroup();

        foreach (var target in targets)
        {
            if (target == null)
                continue;

            var targetName = target.name;
            try
            {
                var result = ReplaceOne(target, prefabAsset);
                if (result != null)
                    replaced.Add(result);
                else
                    Debug.LogWarning($"{LOG_PREFIX} 교체 뒤 오브젝트를 찾지 못했습니다: {targetName}");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{LOG_PREFIX} {targetName} 교체 실패: {e.Message}");
            }
        }

        if (replaced.Count > 0)
            Selection.objects = replaced.ToArray();

        // 내부 API가 그룹 이름을 「Replace Prefab Instance」로 덮어쓰므로 이름은 마지막에 정한다
        Undo.SetCurrentGroupName(UNDO_NAME);
        Undo.CollapseUndoOperations(undoGroup);

        return replaced;
    }

    private static GameObject ReplaceOne(GameObject target, GameObject prefabAsset)
    {
        var snapshot = TransformSnapshot.Capture(target.transform);

        GameObject result;
        if (target.transform.GetType() != prefabAsset.transform.GetType())
        {
            // Transform 종류가 다르면 기본 API가 예외를 던진다. 새로 만들고 옛것을 지운다.
            result = ReplaceByInstantiate(target, prefabAsset);
        }
        else if (PrefabUtility.IsOutermostPrefabInstanceRoot(target))
        {
            PrefabUtility.ReplacePrefabAssetOfPrefabInstance(target, prefabAsset, CreateReplacingSettings(), InteractionMode.UserAction);
            result = target;
        }
        else
        {
            PrefabUtility.ConvertToPrefabInstance(target, prefabAsset, CreateConvertSettings(), InteractionMode.UserAction);
            result = target;
        }

        if (result == null)
            return null;

        snapshot.Apply(result.transform);
        return result;
    }

    private static GameObject ReplaceByInstantiate(GameObject target, GameObject prefabAsset)
    {
        var oldTransform = target.transform;
        var parent = oldTransform.parent;
        var siblingIndex = oldTransform.GetSiblingIndex();

        var instance = parent != null
            ? PrefabUtility.InstantiatePrefab(prefabAsset, parent) as GameObject
            : PrefabUtility.InstantiatePrefab(prefabAsset, target.scene) as GameObject;

        if (instance == null)
            return null;

        Undo.RegisterCreatedObjectUndo(instance, UNDO_NAME);
        Undo.SetSiblingIndex(instance.transform, siblingIndex, UNDO_NAME);

        Debug.LogWarning($"{LOG_PREFIX} {target.name}: Transform 종류가 달라({oldTransform.GetType().Name} → {prefabAsset.transform.GetType().Name}) 새로 만들어 바꿨습니다. 이 오브젝트를 가리키던 다른 참조는 끊깁니다.", instance);

        Undo.DestroyObjectImmediate(target);
        return instance;
    }

    private static PrefabReplacingSettings CreateReplacingSettings()
    {
        // 기본 「Replace」와 같은 설정
        return new PrefabReplacingSettings
        {
            objectMatchMode = ObjectMatchMode.ByHierarchy,
            prefabOverridesOptions = PrefabOverridesOptions.ClearAllNonDefaultOverrides,
            changeRootNameToAssetName = true,
            logInfo = false,
        };
    }

    private static ConvertToPrefabInstanceSettings CreateConvertSettings()
    {
        // 기본 「Replace」(일반 GameObject)와 같은 설정
        return new ConvertToPrefabInstanceSettings
        {
            objectMatchMode = ObjectMatchMode.ByHierarchy,
            componentsNotMatchedBecomesOverride = false,
            gameObjectsNotMatchedBecomesOverride = false,
            recordPropertyOverridesOfMatches = false,
            changeRootNameToAssetName = true,
            logInfo = false,
        };
    }

    #endregion

    #region Transform snapshot

    private readonly struct TransformSnapshot
    {
        private readonly Vector3 _localPosition;
        private readonly Quaternion _localRotation;
        private readonly Vector3 _localScale;
        private readonly bool _isRect;
        private readonly Vector2 _anchorMin;
        private readonly Vector2 _anchorMax;
        private readonly Vector2 _pivot;
        private readonly Vector2 _sizeDelta;
        private readonly Vector3 _anchoredPosition3D;

        private TransformSnapshot(Transform transform)
        {
            _localPosition = transform.localPosition;
            _localRotation = transform.localRotation;
            _localScale = transform.localScale;
            _isRect = transform is RectTransform;

            if (transform is RectTransform rectTransform)
            {
                _anchorMin = rectTransform.anchorMin;
                _anchorMax = rectTransform.anchorMax;
                _pivot = rectTransform.pivot;
                _sizeDelta = rectTransform.sizeDelta;
                _anchoredPosition3D = rectTransform.anchoredPosition3D;
            }
            else
            {
                _anchorMin = default;
                _anchorMax = default;
                _pivot = default;
                _sizeDelta = default;
                _anchoredPosition3D = default;
            }
        }

        public static TransformSnapshot Capture(Transform transform) => new TransformSnapshot(transform);

        public void Apply(Transform transform)
        {
            Undo.RecordObject(transform, UNDO_NAME);

            if (_isRect && transform is RectTransform rectTransform)
            {
                rectTransform.anchorMin = _anchorMin;
                rectTransform.anchorMax = _anchorMax;
                rectTransform.pivot = _pivot;
                rectTransform.sizeDelta = _sizeDelta;
                rectTransform.anchoredPosition3D = _anchoredPosition3D;
            }
            else
            {
                transform.localPosition = _localPosition;
            }

            transform.localRotation = _localRotation;
            transform.localScale = _localScale;

            PrefabUtility.RecordPrefabInstancePropertyModifications(transform);
        }
    }

    #endregion
}
