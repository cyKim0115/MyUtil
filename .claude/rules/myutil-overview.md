# MyUtil Overview

## 범위

- 이 저장소는 **게임 도메인이 아닌** 개인 Unity 유틸·에디터 편의 라이브러리다.
- 런타임/에디터 코드의 주 위치: `Assets/CyKimExtension/`

## 작업 원칙

- 게임 전용 아키텍처·도메인 로직을 넣지 않는다.
- 사용자가 자주 쓰는 에디터 도구는 활성 `[MenuItem("Tools/...")]` 진입점을 둔다.
- Agent 전용 일회성 도구는 MenuItem validate `false` + MCP `execute_code` (`.claude/rules/unity-agent-editor-tools.md`).
- `.meta`는 만들지 않는다 (`.claude/rules/unity-assets.md`).
- Editor 자동화는 CLI batchmode 대신 Unity MCP. 에디터가 필요하면 그 환경의 방식(예: 슬롯 런처)으로 잡는다 (`.claude/rules/unity-editor-agent-workflow.md`).
- 다른 Unity 프로젝트에서 범용 자산 가져오기 → 스킬 `sync-from-source` (`최신화`, 경로는 루트 `.env`).
- 룰은 `.claude/rules/`, 스킬은 `.claude/skills/`에 둔다(Claude Code가 자동으로 읽는다). 스킬을 더하거나 빼면 `CLAUDE.md`의 스킬 표도 맞춘다.
