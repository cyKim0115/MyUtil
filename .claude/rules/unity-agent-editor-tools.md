# Unity Agent Editor Tools — MyUtil

Agent 전용 Editor 도구 작성 규칙 일반(MenuItem validate `false`, `public static` 진입점, `execute_code`로 `Type.Method()` 호출)은 전역 `unity-agent-editor-tools` 룰을 따른다(Editor `.cs`를 읽을 때 붙는다). 이 파일은 이 저장소의 규약·도구·함정만 둔다.

## 메뉴 경로 규약

- Agent 전용 메뉴는 `Tools/Agent/{기존카테고리}/...` 아래에 모은다 (예: `Tools/Agent/Recorder`, `Tools/Agent/Webhook`).
- validate 옆 주석: `Agent 전용 ... 사용자 Tools 메뉴에서는 비활성.`
- 사용자가 자주 쓰는 창/워크플로 도구는 활성 MenuItem을 `Tools/` 직하에 유지한다.

## 해당 도구 예

| 클래스 | 메서드 |
|---|---|
| `AgentEditorDialogGuard` | `PrepareSave` / `PrepareDiscard` (씬·프리팹 dirty 정리, 모달 팝업 예방) |
| `AgentUnityRecorder` | `StartMovie` / `StartImageSequence` / `CaptureStill` / `Stop` / `GetStatus` |
| `AgentSceneDirtyBeacon` | 호출 없음(`[InitializeOnLoad]`). 열린 씬·Prefab Stage의 dirty 상태를 `Temp/AgentSceneDirty.json`에 적어 둔다. 아래 `unity-modal.py`가 읽는다 |
| `MaterialKeywordRepair` | 자동(셰이더 임포트 뒤·Play 직전). 키워드가 빠져 보이는 머티리얼이 있으면 `Repair()` |
| `RendererFeatureActiveStateGuard` | 자동(Edit 복귀·빌드 직전). URP 렌더러 피처가 꺼진 채 남았으면 `RestoreFromDisk()` |

`WebhookFeedback`(`Tools/Agent/Webhook/...`)은 사람이 Unity 안에서 직접 부르는 API다. 에이전트의 텍스트·스크린샷·녹화 보고는 전역 스킬 `webhook-report`로 셸에서 보낸다. `execute_code`로 `WebhookFeedback.SendText` 등을 부르지 않는다(Unity MCP가 끊기면 보고까지 막힌다).

## MCP 함정

- UnityMCP `execute_code`는 메서드 본문만 받는다. 클래스 선언(예: `EditorWindow` 하위 클래스)이 필요하면 전체 코드를 받는 서버 도구(예: ai-game-developer `script-execute`)를 쓴다.
- 쓰려는 도구가 목록에 없으면 서버의 도구 그룹·커스텀 도구 등록부터 확인한다. MCP는 세션 시작 때만 연결을 맺으니 등록을 고쳤으면 세션을 새로 연다.
- UnityMCP 포트는 에디터 재시작·도메인 리로드마다 바뀐다. 포트를 문서·설정에 적지 말고 `python Assets/CyKimExtension/Editor/Agent/Tools~/unity-mcp-endpoint.py`로 확인한다.
- 에디터 창 캡처에 `HostView.GrabPixels`(리플렉션)를 쓰지 않는다. D3D12 에디터가 바로 크래시하고, 끊긴 `execute_code`를 서버가 다시 보내 열자마자 또 크래시한다. 그때는 MCP 서버 프로세스를 모두 끈 뒤 Unity를 연다.
- 선택 변경·`EditorWindow.SendEvent` 결과는 같은 호출 안에서 읽으면 한 박자 늦다. 다음 호출에서 읽는다.

## MCP가 전부 타임아웃일 때 — 네이티브 모달

Unity 네이티브 모달(씬 리로드 대화상자 등)이 뜨면 에디터 메인 스레드가 막혀 MCP 호출이 전부 타임아웃된다. MCP로는 풀 수 없으니 바깥 Python 도구를 쓴다 (Windows).

- 확인: `python Assets/CyKimExtension/Editor/Agent/Tools~/unity-modal.py` — 모달·진행 창 목록과 씬 dirty 상태를 보여 준다. (`Tools~`는 Unity가 임포트하지 않는다.)
- 씬 리로드 모달(「modified externally」): `--reload`. 비콘 기준으로 열린 씬이 **모두 저장 상태일 때만** Reload를 누른다.
- 종료 코드 2 = 모달이 남아 판단이 필요하다 → 사용자에게 묻는다. `--force`·`--click`은 사용자 확인 뒤에만 쓴다.
- **Ignore는 누르지 않는다.** 메모리에 남은 옛 씬이 나중에 저장되면서 git으로 받은 변경을 덮어쓴다.

## 셋업 잔여·멱등

- 기존 프리팹·UI를 복사해 셋업하면 남은 스프라이트 GUID·`m_MethodName`·비활성 오브젝트를 셋업이 정리한다. 반복 셀은 가능하면 코드로 새로 만든다.
- 셋업은 멱등이다. 두 번 실행해도 오브젝트·이벤트가 늘지 않는다.
- private `UnityEvent`는 리플렉션(`BindingFlags.NonPublic`) 대신 `SerializedObject`로 `m_PersistentCalls`를 쓴다. `GetComponent` 대신 `TryGetComponent`.
- `*_setup_done` 같은 마커 파일을 만들지 않는다.

## 활성 MenuItem을 유지하는 경우

- 에디터 윈도우 (`Favorite Prefab`, `Remove Missing Scripts` 등)
- 일상 단축키/워크플로 (`Prefab Open`, `Custom Create GameObject` 등)

즉, Agent 전용은 `Tools/Agent/...`에 모아 비활성하고, 사용자 도구는 `Tools/` 직하에 활성으로 남긴다.

상세 워크플로는 `agent-editor-tools` 스킬을 따른다.
