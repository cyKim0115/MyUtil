---
description: MyUtil에 포함된 에이전트(Claude Code·Codex) 스킬·규칙 카탈로그
icon: wand-magic-sparkles
---

# 에이전트 스킬 · 규칙

이 저장소의 `.claude/`에는 에이전트가 따르는 **프로젝트 워크플로 스킬**과 **항상 적용 규칙**이 있습니다. Claude Code는 이 폴더를 자동으로 읽고, Codex는 해당 작업 때 필요한 파일을 직접 엽니다. 공개 문서에서는 무엇을 언제 쓰는지 설명하고, 에이전트 지시문 원문은 옮기지 않습니다.

{% hint style="info" %}
스킬 원문 경로: `.claude/skills/` · 규칙: `.claude/rules/`

이 페이지 주소(`cursor-skills`)는 예전 이름 그대로 둡니다. 링크가 깨지지 않게 하려는 것이고, 내용은 지금 구조를 따릅니다.
{% endhint %}

## 스킬 한눈에

| 스킬 | 언제 쓰나 | 트리거 예 |
|------|-----------|-----------|
| `korean-git-commit` (전역 스킬) | 커밋 메시지 작성 | 「커밋해줘」 |
| `editor-tool-doc-writing` | 에디터 도구 사용 가이드 MD 작성 | 새 Tools 창 문서화 |
| `agent-editor-tools` | Agent 전용 Editor 도구 추가·호출 | 일회성 셋업/재생성 |
| `unity-recorder` | Game View 영상·PNG 시퀀스·목표 해상도 정지컷 | 「녹화해줘」, 「1080×1920으로 한 장」 |
| `sync-from-source` | 다른 Unity 프로젝트에서 범용 자산 동기화 | `최신화` |
| `particle-effect-controller` | 멀티 이미터 FX 루트 컨트롤러 | 부모 Stop이 자식을 끄는지 |

요청별 스킬 안내는 루트 `CLAUDE.md`의 스킬 표에 있습니다.

## 스킬 상세

### korean-git-commit

커밋 제목을 **`{영역} - {구체적 변경 내용}`** 형식으로 맞춥니다.

- 예: `유틸 - PlatformUtil 빌드 타입 판별 추가`
- 영역: `유틸`, `에디터`, `UI`, `문서`, `패키지`, `룰`, `스킬` 등
- 문장형 종결(`~한다`, `~합니다`) 금지 — 명사/동사구로 끝냄

형식은 전역 `korean-git-commit` 룰·스킬이 정본이고, 이 저장소의 영역 라벨은 `.claude/rules/korean-git-commit-myutil.md`에 있습니다.

### editor-tool-doc-writing

Unity 에디터 도구용 **한국어 Markdown 가이드**를 `Doc/{도구이름}/` 아래에 쓸 때 따릅니다.

- 파일명: `{도구이름}Window.md` 또는 `{도구이름}.md`
- 구성: 개요 → 접근 방법 → UI → 기능 → 시나리오

{% hint style="warning" %}
공개 GitBook(`docs/site/`)과 `Doc/` 로컬 가이드는 역할이 다릅니다. GitBook은 라이브러리 학습서, `Doc/`는 개별 Tools 창 상세 매뉴얼입니다.
{% endhint %}

### agent-editor-tools

Agent가 **가끔** 돌리는 Editor 일회성 도구의 작성·호출 패턴입니다.

- `public static` 진입점
- MenuItem validate `false` → 사용자 `Tools` 메뉴 비활성
- 호출: Unity MCP `execute_code` + `TypeName.MethodName()`
- 셋업은 두 번 돌려도 늘지 않게(멱등) 만들고, 복사해 온 잔여물을 셋업이 정리합니다.

사람용 플레이북: [Agent 전용 Editor 도구](../playbooks/agent-editor-tools.md)

### 웹훅 보고는 어디로 갔나

2026-09-08에 웹훅 보고 스킬 3종(`webhook-screenshot-feedback`, `webhook-report-media`,
`screenshot-folder-cleanup`)을 **전역 스킬 `webhook-report`**로 옮겼습니다.
매체 판단(text / screenshot / recording)과 전송이 모두 그쪽에 있습니다.

옛 방식은 Unity Editor가 떠 있어야만 동작해서 헤드리스 워커나 Editor가 닫힌
세션에서는 보고가 통째로 죽었습니다. 지금은 파이썬 스크립트 하나로 Unity와
무관하게 전송됩니다. C# 허브 `WebhookFeedback`은 라이브러리 자산으로 남아
있습니다 — 개념·API 요약은 [에디터 도구](editor-tools.md)를 보세요.

### unity-recorder

Play Mode Game View를 MP4 / PNG 시퀀스로 녹화하고, 스크린샷 1장은 `CaptureStill`로 목표 해상도 그대로 찍습니다 (`AgentUnityRecorder`, `Recordings/`).

- 짧은 클립(대략 15초 이하)은 60fps로 찍습니다. 헬퍼 기본값은 30입니다.
- 끊김(히치)을 그대로 보여 줘야 하면 `variableFrameRate: true`로 찍습니다.
- `ScreenCapture`는 Game View 창 크기 그대로라 작은 창에서는 잘립니다. 해상도 증거는 `CaptureStill`로 남깁니다.

### particle-effect-controller

멀티 이미터 VFX 루트에 **렌더러 없는 `ParticleSystem`**을 두면 `Play` / `Stop` / `Pause` 기본값 `withChildren: true`로 자식 전체를 묶는다. Duration 종료는 자식 Stop이 아니다. C# 래퍼는 두지 않는다.

### sync-from-source

설정된 **소스 Unity 프로젝트**에서 범용 유틸·룰·스킬만 이 라이브러리로 가져옵니다.

- 설정: 루트 `.env` (`SYNC_SOURCE_*`)
- 정책·파일 목록: `sync-manifest.md`
- 게임/Blender 전용은 제외, `.meta` 수동 생성 금지

사람용 플레이북: [소스 프로젝트에서 최신화](../playbooks/sync-from-source.md)

## 규칙 (항상 적용)

스킬과 별도로, 채팅마다 붙는 규칙입니다.

| 규칙 파일 | 요지 |
|-----------|------|
| `myutil-overview.md` | 라이브러리 범위·작업 원칙 |
| `unity-assets.md` | `.meta` 생성·수정·삭제 금지 |
| `unity-editor-agent-workflow.md` | CLI `-batchmode` 금지, 에디터는 그 환경의 방식으로 잡고 MCP로 다룸, 에디터 자동화 함정 |
| `unity-agent-editor-tools.md` | Agent 전용 MenuItem 비활성 패턴, MCP 함정 |
| `korean-git-commit-myutil.md` | 한국어 커밋 영역 라벨·예시 (형식은 전역 룰) |
| `unity-csharp-conventions.md` | C# 코딩·성능 컨벤션 (`Assets/CyKimExtension/**/*.cs`를 다룰 때만) |

```mermaid
flowchart TB
  subgraph always [항상 적용 rules]
    R1[overview / assets / batchmode]
    R2[agent tools / commit / csharp]
  end
  subgraph ondemand [필요할 때 skills]
    S1[korean-git-commit]
    S2[sync-from-source]
    S3[recorder / agent-editor / editor-doc]
  end
  always --> Agent[Claude Code · Codex]
  ondemand --> Agent
```

## 이 저장소에 없는 것

- 전체 Unity Skills REST 모듈 트리 (별도 설치·글로벌 스킬)
- 게임 도메인·Blender 전용 스킬 (최신화 시에도 가져오지 않음)
