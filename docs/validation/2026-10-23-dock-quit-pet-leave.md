# Dock 표시·즉시 종료·펫 편집 이탈 검증

2026-10-23 · `codex/app-behavior-fixes`. 시작은 v1.3.0 이후 `c68e3cf`(`codex/pet-throw-media`, 공개 Latest v1.3.0 = `7b263bb` + 문서)이다.

## 변경

- **macOS Dock**
  - 설정 창이 보이는 동안만 Dock에 나타나고(`NSApplicationActivationPolicyRegular`), 창을 닫아 백그라운드로 가면 Dock에서 빠진다(`Accessory`). 메뉴 막대 항목은 그대로다.
  - 번들의 `LSUIElement`와 시작 옵션 `ShowInDock = false`는 유지해 숨긴 시작·백그라운드 실행은 지금처럼 Dock 없이 시작한다.
- **종료**
  - 사이드바·트레이·Cmd+Q의 종료가 "Unfold를 종료할까요?" 확인 없이 바로 끝난다. 저장하지 않은 펫이 있을 때만 저장 여부를 묻는다.
  - 마지막 사용처가 사라진 `ConfirmAction`·`ConfirmActionOverride`와 그 문구 2개를 지웠다.
- **펫 편집 이탈**
  - 사이드바로 펫 관리를 떠날 때 변경이 있으면 저장 확인 창을 띄운다. 이미지·영상 편집의 버튼은 저장 가능하면 저장·버리기·취소, 아니면 계속 작성·버리기·취소다. GLB는 기존 버리기 확인을 쓴다.
  - 취소하면 그 자리에 남는다. 저장하거나 버리면 이동한다.
  - 변경 없이 떠나면 편집 화면을 닫아, 다음 방문은 펫 목록에서 시작한다.

## 검증

.NET SDK 10.0.401, Release 빌드 경고·오류 0.

- **집중 검사:**
  - 종료·OS 종료·구매 제한·계정·UI 감사·대시보드·라이브러리·편집·현지화 클래스가 통과했다.
  - 새로 넣은 검사:
    - 즉시 종료
    - 종료 시 미저장 펫 저장 확인
    - 저장 확인 중 OS 종료가 기다리지 않음
    - macOS 종료 요청의 즉시 종료
    - 이탈 시 취소 유지·버리기 후 목록
    - 변경 없는 이탈의 목록 복귀
    - 이탈 문구와 저장
- **전체 `dotnet test Unfold.slnx`:** 1,270개 중 **1,269개 통과**, 1개 실패.
  - 실패는 `SystemResourceMonitorTests.MacNativeTwoSampleProbeReturnsPhysicalMemoryAndSystemCpuCounters`다. 100ms 간격 CPU 두 표본이 병렬 부하에서 비었을 때 생긴다.
  - 단독 3회는 모두 통과했고, 이번 변경과 관련 없는 코드다.
- **실제 macOS `--smoke-test`**(새 `UNFOLD_DATA_DIR`, apphost): 종료 0, 60초, PNG 115장.
  - `dockFollowsSettingsWindowVerified` 참: 실제 AppKit 활성화 정책이 창이 열린 동안 Regular, 닫은 뒤 Accessory, 다시 연 뒤 Regular였다.
  - `petLeavePromptVerified` 참: 이름만 쓴 초안에서 홈으로 가면 저장 확인 창이 뜨고, 취소하면 초안과 펫 관리 선택이 남았다(`pet-leave-prompt.png`).

## CPU 첫 값 (같은 날 추가)

- 원인: 타이머 바가 보일 때마다 측정 세션을 새로 시작한다. CPU 사용률은 두 표본의 차이라 첫 표본으로는 계산할 수 없고, 두 번째 표본이 5초 뒤에 와서 CPU만 약 5초 늦게 표시됐다. 메모리는 표본 하나로 바로 표시된다.
- 수정: CPU 기준 표본 직후에는 다음 표본을 1초 뒤에 받고, 이후에는 5초 주기를 유지한다(`SystemResourceMonitor`).
- 자동 검사:
  - 새 검사(5초 기본 주기에서 첫 CPU 값이 0.9~2초 안에 나오고, 다음 1.5초 동안 추가 표본이 없음)는 수정 전 2초 뒤에도 값이 없어 실패했고, 수정 후 통과했다.
  - `SystemResourceMonitorTests`·`PetSystemResourcesUiTests` 29개가 통과했다.
- 실제 macOS 측정(빌드된 `SystemResourceMonitor` + 네이티브 원본): 메모리 0.04초, 첫 CPU 1.02초, 이후 6.02·11.03초.
- 타이머 바 화면에서 직접 시간을 잰 것은 아니다.

## 로그인 복귀 페이지 스타일 (2026-10-25)

- 증상: 소셜 로그인 뒤 `127.0.0.1` 복귀 페이지가 카드 없이 로고·고양이·문구만 왼쪽 위에 표시됐다.
- 원인:
  - `.gitattributes`가 `* text=auto`라 Windows CI(`windows-latest`) checkout은 CRLF가 되고, 인라인 CSS 상수에 CR이 들어간다.
  - 앱은 CR이 든 CSS로 CSP `style-src` 해시를 만들지만, 브라우저는 HTML 파싱 중 CR LF를 LF로 바꾼 뒤 해시한다. 해시가 달라 스타일 전체가 차단되고, `data:` 이미지는 허용돼 그대로 보였다.
  - v1.2.1부터 들어간 페이지다.
- 수정: 인라인 CSS를 LF로 바꾼 뒤 페이지에 넣고 해시도 그 값으로 만든다(`AccountBrowserReturnPage`).
- 검증:
  - 정책 검사는 브라우저처럼 줄바꿈을 정규화한 해시와 CR 부재를 확인하도록 바꿨다. 원본을 CRLF로 바꿔 빌드하면 수정 전에는 `'\r'`가 발견돼 실패하고, 수정 후에는 6개가 통과한다. LF 빌드의 계정 관련 검사 28개도 통과했다.
  - CRLF로 빌드한 실제 페이지를 Chromium에 CSP 헤더와 함께 띄웠다. 수정 전에는 "inline style violates … style-src" 오류와 함께 스타일 없이 표시됐고, 수정 후에는 오류 0건으로 카드가 정상 표시됐다.
- 미검증: 배포된 Windows 빌드 자체와 Windows 브라우저에서의 실제 로그인은 확인하지 않았다.

## 검증 경계

- Dock 아이콘과 앱 메뉴 막대가 실제로 나타나고 사라지는 모습은 화면으로 보지 않았다. 활성화 정책 값만 확인했다.
- 설정 창을 닫아 Accessory로 돌아간 뒤 펫이 다른 앱의 전체 화면 Space에 다시 따라가는지는 확인하지 않았다. Regular인 동안에는 따라가지 않을 수 있다.
- 새 펫의 저장(파일로 내보내기)을 설정 창에서 실제로 고르는 흐름은 헤드리스 뷰 검사로만 확인했다.
- Windows는 관찰하지 않았다. Dock 변경은 macOS 전용이고, 종료·이탈 동작은 공용 코드라 헤드리스 검사로만 확인했다.
