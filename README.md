<p align="left">
  <img src="./src/DropWipe.App/Assets/DropWipe_256.png" alt="DropWipe Icon" width="72" />
</p>

# DropWipe

> 작은 창 하나에서 **파일·폴더 완전삭제**와 **드라이브 여유 공간 덮어쓰기**를 바로 처리하는 Windows 11용 경량 완전삭제 도구

[![.NET](https://img.shields.io/badge/.NET-11.0--windows-512BD4)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2011%20x64-0078D4)](https://www.microsoft.com/windows)

---

## 주요 특징

- **단일 미니 창 (`340 × 260 px`)**: 실행 즉시 대기 상태로 진입하며, 상단 세그먼트 컨트롤(`파일` | `드라이브`)로 모드를 전환합니다.
- **확인 없는 즉시 처리 & 동적 대기열**: 탐색기에서 파일·폴더를 끌어다 놓으면 확인 창 없이 바로 삭제를 시작하며, 처리 중에도 추가 드롭으로 대기열 뒤에 붙일 수 있습니다.
- **드라이브 여유 공간 정리**: 기존 파일은 건드리지 않고 1 GB 단위 채움 파일과 NTFS MFT 빈 레코드 정리로 지워진 파일의 흔적을 덮어씁니다. 중지하거나 비정상 종료 후 재실행 시 임시 폴더(`~DropWipe.tmp`)를 자동 정리합니다.
- **AES-256-CTR 기본 1회 덮어쓰기**: NIST SP 800-88 Rev.2 기준에 맞춰 암호학적 난수 1회를 기본값으로 사용하며, 필요 시 검증 포함·DoD 3회·레거시(Schneier 7회, Gutmann 35회)를 선택할 수 있습니다.
- **투명한 한계 및 안전장치**:
  - 드라이브 루트, `Windows`, `Program Files`, `ProgramData`, 사용자 프로필 루트, 실행 파일 폴더는 드롭 즉시 차단합니다.
  - 심볼릭 링크·정션·`.lnk`는 링크 자체만 지우고 원본을 보호하며, 하드 링크(2개 이상)는 건너뜁니다.
  - 건너뛴 파일이 들어 있는 폴더는 이름과 속성을 그대로 두고, 안을 읽지 못한 폴더는 실패로 표시합니다.
  - SSD, 압축/희소/EFS 파일, 온라인 전용 클라우드 파일, 네트워크 공유 등 덮어쓰기 보장이 제한되는 경우를 숨기지 않고 표시합니다.
- **Windows 11 네이티브 테마 및 접근성**: 밝은 테마 / 어두운 테마 / 고대비 모드, Per-Monitor DPI v2, 키보드 단축키를 지원합니다.

---

## 지원 알고리즘

| ID | 이름 | 횟수 | 패턴 | 검증 | 비고 |
| --- | --- | :---: | --- | :---: | --- |
| `zero1` | 빠른 삭제 (0 채우기) | 1 | `0x00` | - | 기본 |
| `rand1` | **난수 1회 (권장)** | 1 | AES-256-CTR 난수 | - | **기본값** |
| `rand1v` | 난수 1회 + 빠른 샘플 검증 | 1 | AES-256-CTR 난수 | 샘플 되읽기 | 기본 |
| `dod3` | DoD 5220.22-M | 3 | `0x00` → `0xFF` → 난수 | 마지막 회 | 기본 |
| `sch7` | 7회 (Schneier) | 7 | `0xFF` → `0x00` → 난수 5회 | - | 레거시 옵션 |
| `gut35` | Gutmann 35회 | 35 | 난수 4 + 고정 패턴 27 + 난수 4 | - | 레거시 옵션 |

> SSD로 판별된 드라이브에서는 `SSD에서는 1회로 제한` 설정(기본 켬)에 따라 다회 알고리즘을 `난수 1회`로 자동 전환해 수명 소모를 줄입니다.

---

## 프로젝트 구조

```text
DropWipe.sln
├─ src/
│  ├─ DropWipe.Core/            # UI 비의존 완전삭제 엔진
│  │  ├─ Algorithms/            # 알고리즘 카탈로그 및 패스 명세
│  │  ├─ Patterns/              # IPatternSource, ConstantPattern, AesCtrPattern
│  │  ├─ Files/                 # FileWiper, PathGuard, StreamEnumerator (ADS)
│  │  ├─ Drives/                # DriveCatalog, FreeSpaceWiper, MediaTypeProbe
│  │  ├─ Jobs/                  # WipeProgress, WipeResult, SpeedTracker, FailureReason
│  │  ├─ Settings/              # AppSettings, SettingsStore (System.Text.Json 소스 생성)
│  │  └─ Interop/               # kernel32 LibraryImport Win32 P/Invoke
│  └─ DropWipe.App/             # .NET 11 WinForms UI
│     ├─ Controls/              # DropZone, SegmentedControl, DriveListControl 등
│     ├─ Views/                 # FileModeView, DriveModeView, SettingsView 등
│     ├─ Theme/                 # Light / Dark / HighContrast 테마 토큰
│     └─ Interop/               # DWM / SingleInstance / Sleep 억제 P/Invoke
└─ tests/
   └─ DropWipe.Core.Tests/      # xUnit 단위·통합 테스트
```

---

## 단축키

| 단축키 | 동작 |
| --- | --- |
| `Ctrl + 1` | 파일 모드 전환 |
| `Ctrl + 2` | 드라이브 모드 전환 |
| `Ctrl + Tab` | 파일 / 드라이브 모드 번갈아 전환 |
| `Ctrl + T` | 항상 위에 표시 (핀 고정) 전환 |
| `Ctrl + ,` | 환경설정 열기 / 닫기 |
| `Ctrl + V` | 클립보드에 복사한 파일·폴더 즉시 삭제 (파일 모드) |
| `Esc` | 환경설정 닫기 또는 진행 중인 작업 중지 |

---

## 빌드 및 테스트 방법

### 요구 사항
- Windows 10 / Windows 11 (x64)
- 실행: [.NET 11 데스크톱 런타임](https://dotnet.microsoft.com/) (배포 파일은 프레임워크 의존 단일 파일이라 런타임이 따로 필요합니다)
- 빌드: [.NET 11 SDK](https://dotnet.microsoft.com/) (`net11.0-windows`, 최신 C# 문법)

### 빌드 및 테스트

```powershell
# 솔루션 빌드
dotnet build DropWipe.sln -c Release

# 단위·통합 테스트 실행
dotnet test tests/DropWipe.Core.Tests/DropWipe.Core.Tests.csproj -c Release

# 단일 실행 파일 배포 (프레임워크 의존)
dotnet publish src/DropWipe.App/DropWipe.App.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o publish/win-x64
```

---

## 주의사항 및 한계

- **SSD·USB 메모리·SD 카드**: 웨어 레벨링(Wear Leveling) 구조상 파일 단위 덮어쓰기로 물리적 잔존 데이터를 완전히 제거한다고 보장할 수 없습니다. 민감한 데이터는 BitLocker 전체 디스크 암호화를 병행하고, 폐기 시 제조사 Secure Erase를 권장합니다.
- **관리자 권한 실행**: 일반 사용자 권한(`asInvoker`)으로 실행해야 Windows 탐색기에서 파일을 끌어다 놓을 수 있습니다. 관리자 권한으로 실행된 경우 UIPI 제한으로 드롭이 막히므로 드롭 영역을 클릭해 파일 선택 대화상자를 이용하세요.
- **복구 불가**: 완전삭제된 파일은 휴지통을 거치지 않으며 복구할 수 없습니다.

---

## 관련 문서

프로그램 명세서(`DropWipe_프로그램_명세서.md`)와 개발일지(`DEVLOG.md`)는 로컬 문서라 이 저장소에 올리지 않습니다.
