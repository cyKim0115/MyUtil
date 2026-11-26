---
paths:
  - Assets/CyKimExtension/**/*.cs
---

# Unity C# Conventions

## 네이밍

- private field: `_camelCase`
- private const: `UPPER_SNAKE_CASE`
- public property/method: `PascalCase`
- local variable/parameter: `camelCase`

## UI 필드 접두사

- `go`, `img`, `txt`, `tr`, `rt`

## 직렬화·파일 구조

- `[SerializeField] private` 사용 (public 필드는 필요한 경우만)
- MonoBehaviour는 파일당 하나. 한 파일에 두 MonoBehaviour 금지

## 비동기

- `Task` 대신 `UniTask` 사용
- fire-and-forget은 `.Forget()` 또는 `UniTaskVoid`
- plain class의 비동기 루프는 `CancellationToken`을 **MonoBehaviour에서 인자로 전달**받는다.
- plain class에서 `GetCancellationTokenOnDestroy()` / `destroyCancellationToken` 직접 사용 금지

## 입력

- Input System 프로젝트에서는 `UnityEngine.Input` 사용 금지
- 터치/포인터는 `Touchscreen.current`, `Mouse.current`, `InputSystemUIInputModule` 기준으로 작성

## 로그

- 경고/오류는 `[ClassName]` 접두어와 함께 `Debug.LogWarning` / `Debug.LogError`
- 선택적 디버그는 `Util.Debug.Log`

## GetComponent

- `GetComponent`보다 `TryGetComponent` 우선

## 연출 / 트위닝

- 신규 연출은 `LitMotion` 우선, 기존 `PrimeTween`은 점진적으로 이전
- 연출 순서 제어는 `UniTask`와 취소 토큰 기준으로 작성

## Animator

- `Animator.StringToHash` 대신 문자열 오버로드를 사용한다.
- Animator 파라미터명은 호출부 문자열 리터럴로 명시하고 별도 해시 상수로 빼지 않는다.

## 성능

- `FindObjectOfType` 사용 금지 → 직렬화 참조나 사용하는 프로젝트의 싱글톤·서비스 접근을 쓴다
- 리플렉션 사용 금지
- Update에서 무거운 연산 금지
