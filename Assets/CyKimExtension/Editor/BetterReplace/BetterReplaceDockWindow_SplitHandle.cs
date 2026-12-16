using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Better Replace 상시 창의 비율 핸들. 좌우 분할용 세로 막대와 위아래 분할용 가로 막대를 함께 쓴다.
/// C#에서 UI Toolkit 요소에 크기 조절 커서를 지정할 public API가 없어서 IMGUIContainer + hotControl 드래그로 만든다
/// (우클릭 Better Replace 창 BetterReplaceWindow의 핸들과 같은 방식).
/// 드래그 값은 누른 지점부터 움직인 화면 거리(포인트)로 넘긴다. 비율 계산과 저장은 창이 한다.
/// </summary>
internal sealed class BetterReplaceDockWindow_SplitHandle
{
    private const float GRIP_LENGTH = 36f;

    private static readonly Color ACCENT_COLOR = new Color(0.26f, 0.53f, 0.96f, 1f);

    private readonly string _name;
    private readonly bool _isVertical;
    private readonly float _thickness;

    private Action _onDragStart;
    private Action<float> _onDrag;
    private Action _onDragEnd;
    private IMGUIContainer _container;
    private float _dragStartScreen;

    /// <param name="isVertical">true면 세로 막대(좌우 분할, 가로로 끈다), false면 가로 막대(위아래 분할, 세로로 끈다).</param>
    public BetterReplaceDockWindow_SplitHandle(string name, bool isVertical, float thickness)
    {
        _name = name;
        _isVertical = isVertical;
        _thickness = thickness;
    }

    public VisualElement Element => _container;
    public bool IsDragging { get; private set; }

    public VisualElement Build(Action onDragStart, Action<float> onDrag, Action onDragEnd)
    {
        _onDragStart = onDragStart;
        _onDrag = onDrag;
        _onDragEnd = onDragEnd;
        IsDragging = false;

        _container = new IMGUIContainer(OnHandleGUI) { name = _name };
        _container.style.flexShrink = 0;
        _container.style.flexGrow = 0;

        if (_isVertical)
            _container.style.width = _thickness;
        else
            _container.style.height = _thickness;

        return _container;
    }

    private void OnHandleGUI()
    {
        var size = _container.layout.size;
        if (float.IsNaN(size.x) || float.IsNaN(size.y) || size.x <= 0f || size.y <= 0f)
            return;

        var rect = new Rect(0f, 0f, size.x, size.y);
        var controlId = GUIUtility.GetControlID(FocusType.Passive);
        var evt = Event.current;

        EditorGUIUtility.AddCursorRect(rect, _isVertical ? MouseCursor.ResizeHorizontal : MouseCursor.ResizeVertical, controlId);

        switch (evt.GetTypeForControl(controlId))
        {
            case EventType.MouseDown:
                if (evt.button != 0 || !rect.Contains(evt.mousePosition))
                    break;

                GUIUtility.hotControl = controlId;
                _dragStartScreen = GetScreenAxis(evt.mousePosition);
                IsDragging = true;
                _onDragStart?.Invoke();
                evt.Use();
                break;

            case EventType.MouseDrag:
                if (GUIUtility.hotControl != controlId)
                    break;

                // 끄는 동안 핸들 자체가 움직이므로 화면 좌표로 거리를 잰다
                _onDrag?.Invoke(GetScreenAxis(evt.mousePosition) - _dragStartScreen);
                evt.Use();
                break;

            case EventType.MouseUp:
                if (GUIUtility.hotControl != controlId)
                    break;

                GUIUtility.hotControl = 0;
                IsDragging = false;
                _onDragEnd?.Invoke();
                evt.Use();
                break;

            case EventType.Repaint:
                DrawHandle(rect, GUIUtility.hotControl == controlId);
                break;
        }
    }

    private float GetScreenAxis(Vector2 guiPoint)
    {
        var screen = GUIUtility.GUIToScreenPoint(guiPoint);
        return _isVertical ? screen.x : screen.y;
    }

    private void DrawHandle(Rect rect, bool isActive)
    {
        var background = EditorGUIUtility.isProSkin ? new Color(0.13f, 0.13f, 0.13f, 1f) : new Color(0.62f, 0.62f, 0.62f, 1f);
        EditorGUI.DrawRect(rect, isActive ? ACCENT_COLOR : background);

        var gripColor = EditorGUIUtility.isProSkin ? new Color(0.55f, 0.55f, 0.55f, 1f) : new Color(0.35f, 0.35f, 0.35f, 1f);
        if (_isVertical)
        {
            var top = rect.center.y - GRIP_LENGTH * 0.5f;
            EditorGUI.DrawRect(new Rect(rect.center.x - 1.5f, top, 1f, GRIP_LENGTH), gripColor);
            EditorGUI.DrawRect(new Rect(rect.center.x + 0.5f, top, 1f, GRIP_LENGTH), gripColor);
        }
        else
        {
            var left = rect.center.x - GRIP_LENGTH * 0.5f;
            EditorGUI.DrawRect(new Rect(left, rect.center.y - 1.5f, GRIP_LENGTH, 1f), gripColor);
            EditorGUI.DrawRect(new Rect(left, rect.center.y + 0.5f, GRIP_LENGTH, 1f), gripColor);
        }
    }
}
