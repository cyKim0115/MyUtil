# MyUtil

개인 재사용 Unity 유틸·에디터 도구 라이브러리입니다. 코드는 `Assets/CyKimExtension/`에 있고, 게임 도메인 코드는 넣지 않습니다.

에이전트 룰은 `.claude/rules/`, 스킬은 `.claude/skills/`에 있습니다. Claude Code가 룰을 자동으로 읽고, `paths`가 있는 `unity-csharp-conventions`는 `Assets/CyKimExtension/**/*.cs`를 읽을 때 붙습니다. 커밋 형식은 전역 `korean-git-commit` 룰을 따르고, 이 저장소의 영역 라벨은 `.claude/rules/korean-git-commit-myutil.md`에 있습니다.

## 스킬 (해당 요청이 오면 Read)

| 요청 | 스킬 |
|---|---|
| `최신화`·동기화·sync, 관여 레포 확장 스캔 | `.claude/skills/sync-from-source/SKILL.md` + 같은 폴더 `sync-manifest.md` |
| 커밋 메시지, `+커푸` | 전역 스킬 `korean-git-commit` (영역 라벨은 위 로컬 룰) |
| 녹화·PNG 시퀀스·목표 해상도 정지컷 | `.claude/skills/unity-recorder/SKILL.md` |
| Agent 전용 Editor 도구 추가 | `.claude/skills/agent-editor-tools/SKILL.md` |
| 에디터 도구 문서(`Doc/`) | `.claude/skills/editor-tool-doc-writing/SKILL.md` |
| 멀티 이미터 파티클 루트 | `.claude/skills/particle-effect-controller/SKILL.md` |

웹훅 보고는 전역 스킬 `webhook-report`로 셸에서 직접 보냅니다. Unity MCP를 거치지 않습니다.

## 이 저장소에서 확인할 때

- `.env`(gitignore)에 최신화 소스 경로가 있습니다. 값이나 다른 프로젝트 이름을 커밋·스킬·문서에 적지 않습니다.
- `Assets/CyKimExtension/Editor/Animation`은 서브모듈(AnimationClipPathRemap)입니다. 고칠 일이 있으면 상류 저장소에서 고치고 포인터만 올립니다.
- 이 프로젝트에는 Unity MCP 패키지가 없어, 에디터를 열어도 에이전트가 MCP로 붙지 못합니다. 컴파일은 사용자가 에디터 콘솔에서 확인하거나 따로 마련한 방법으로 확인하고, 확인하지 못했으면 그렇다고 보고합니다.
