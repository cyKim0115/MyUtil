# Unity Editor Agent Workflow

## 전제

- Unity Editor가 필요하면 그 환경의 방식(예: 슬롯 런처, 사용자가 연 에디터)으로 잡는다. 에디터가 이미 열려 있다고 가정하지 않는다.
- 에디터 자동화의 기본 경로는 **Unity MCP**(또는 그 환경에 설치된 에디터 자동화 도구)다.

## 금지: Unity CLI batchmode

다음을 **실행하지 않는다**:

- `Unity.exe -batchmode`
- `-executeMethod`, `-quit`, `-nographics` 조합
- 열린 Editor와 같은 프로젝트를 임시 복사본으로 돌려 batchmode 우회 시도

이유: `Library/`, `Temp/`, `.meta` 잠금·경합, import 꼬임, 생성물 유실. batchmode 자체가 나쁜 것이 아니라 같은 프로젝트를 Editor가 열고 있을 수 있어서 생긴 금지다. 그 환경에 Editor와 겹치지 않게 막아 주는 빌드 스크립트가 따로 있으면 그쪽 규칙을 따른다.

batchmode가 유일한 수단처럼 보이면 **사용자에게 Editor에서 메뉴 실행을 요청**한다.

## 대신 사용할 방법

| 목적 | 방법 |
|---|---|
| 사용자용 활성 Editor 메뉴 실행 | MCP `execute_menu_item` (`menuPath="Tools/..."`) |
| Agent 전용·일회성 셋업/최적화 | `public static` 메서드를 MCP `execute_code`로 직접 호출 |
| 컴파일·콘솔 확인 | MCP console·debug 도구 |
| 리플렉션 호출·스크린샷·프로파일러 | 해당 기능을 가진 Unity MCP 서버 (예: ai-game-developer) |
| 짧은 명령·식 평가 | Unity CLI `unity command`, `unity eval` (localhost로 실행 중 Editor에 붙는다. batchmode가 아니다) |

MCP 호출이 전부 타임아웃이면 Unity 네이티브 모달부터 의심한다. 절차는 `unity-agent-editor-tools` 룰의 「MCP가 전부 타임아웃일 때」.

## 에디터 자동화 함정

- **pull 뒤 낡은 씬**: 다른 곳에서 pull·병합해 열린 씬 파일이 바뀌어도 열린 에디터의 메모리 씬은 그대로일 수 있다. 씬을 고치거나 저장하기 전에, dirty가 아니면 `EditorSceneManager.OpenScene`으로 디스크에서 다시 연다. 낡은 씬을 저장하면 남의 변경을 되돌린다.
- **MCP 저장과 레이아웃 값**: 씬을 MCP로 저장하면 레이아웃 그룹이 구동하는 RectTransform 값(앵커·위치·크기)이 0으로 바뀌어 diff에 섞인다. Unity 직렬화 동작이라 `LayoutRebuilder.ForceRebuildLayoutImmediate` 뒤에 저장해도 같고, 런타임에 다시 계산되니 그대로 커밋한다.
- **동적 TMP 폰트**: 편집 모드에서 TMP 글자를 새로 만들거나 `AssetDatabase.SaveAssets`를 부르면 동적 폰트 에셋이 바뀐다. 의도한 변경이 아니면 되돌린다. 되돌린 뒤 Play 캡처에서 새 글자가 사각형으로 보이면 캡처 전에 `font.atlasTextures[0].Apply()`를 부른다.
- **가상 입력 시험**: 탭·드래그는 Input System 가상 장치(`InputSystem.AddDevice<Mouse>()`·`<Touchscreen>()` + `InputSystem.QueueStateEvent`)로 실제 이벤트 경로를 태운다. 백그라운드에서도 받게 `InputSystem.settings`에 새 `InputSettings`(`backgroundBehavior = IgnoreFocus`, `editorInputBehaviorInPlayMode = AllDeviceInputAlwaysGoesToGameView`)를 넣고, 끝나면 새 기본 인스턴스로 되돌린다(교체할 때 원래 객체가 파괴돼 다시 넣을 수 없다). 시험 동안 실제 포인터 장치는 `InputSystem.DisableDevice`로 끈다. 사용자 마우스가 섞이면 가상 드래그가 끊긴다.
- **에디터 창 클릭 좌표**: `EditorWindow.SendEvent`로 도킹된 창을 누를 때는 y에 탭 줄 높이(26px)를 더한다.
- **runInBackground**: 에디터에서 `Application.runInBackground`는 Player Settings의 Run In Background와 같은 칸이다. 직접 켰다면 끝나고 되돌려 `ProjectSettings.asset` diff를 남기지 않는다(`EditorPlayModeRunInBackground`가 있으면 자동).
- **백그라운드 캡처 지연**: 백그라운드 에디터에서는 `ScreenCapture.CaptureScreenshot`이 몇 프레임 늦게 찍힐 수 있다. 찍은 직후 장면을 바꾸지 않는다. 해상도까지 증거로 남길 때는 `AgentUnityRecorder.CaptureStill`을 쓴다.
- **확인용 빌드 뒤 URP 에셋**: 에디터에서 플레이어 빌드를 돌리면 URP가 파이프라인 에셋·Global Settings·Volume Profile을 다시 쓸 수 있다. 확인용 빌드였으면 그 변경을 되돌리고 `AssetDatabase.Refresh`로 다시 불러온다.

## 다른 Unity 프로젝트

Editor가 열려 있는 그 프로젝트가 아닌 별도 Unity 프로젝트는 `Library/`를 공유하지 않으므로 위 금지 대상이 아니다. 실행 전에 확인한다.

1. 대상 프로젝트의 Editor가 꺼져 있다 (`~/.unity-mcp/unity-mcp-status-*.json`의 `project_path` 등으로 확인)
2. 그 저장소가 batchmode를 정식 경로로 문서화했다 (스크립트 + README)
3. 실행 후 exit code, 로그, 산출물을 확인한다

## Editor 도구 작성 규칙

- `-executeMethod` / CLI batchmode 전용 진입점만 두지 않는다. Editor 안에서 호출 가능한 `public static`을 둔다.
- **사용자가 자주 쓰는 도구**: 활성 `[MenuItem("Tools/...")]` 유지.
- **Agent가 가끔 쓰는 일회성/재생성 도구**: MenuItem validate가 `false`를 반환해 **메뉴 비활성**. 호출은 `execute_code` + `Type.Method()`.
- 상세: `.claude/rules/unity-agent-editor-tools.md`, 스킬 `agent-editor-tools`.

## 에디터 자동화 도구의 `*_batch` 와의 구분

- `component_add_batch`, REST `/skills/batch` 등은 **API 배치 호출**이며 CLI batchmode와 무관하다.
- 이 규칙이 금지하는 것은 **Unity 프로세스 `-batchmode` CLI 실행**뿐이다.
