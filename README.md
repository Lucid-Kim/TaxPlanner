# TaxPlanner

대한민국 근로소득자를 위한 **Windows 연말정산 예상 계산기**입니다. 연간 급여와 공제 자료를 입력하면 예상 환급액 또는 추가 납부액을 국세·지방소득세로 나눠 보여 주고, 계산 근거를 확인할 수 있습니다.

## 앱 선택

| | 간편판 | 상세판 |
| --- | --- | --- |
| **주요 용도** | 연간 합계를 입력해 한 화면에서 결과 확인 | 월별 급여·공제 자료 관리와 정산 비교 |
| **계산 범위** | 근로소득만 있는 거주자의 본인 기본공제와 지원 공제 | 본인·가족 공제, 여러 근무지, 절세 시뮬레이션, 부부 공제 배분 |
| **자료 관리** | 사용자 등록 없이 실행. 창을 닫으면 입력값과 결과가 사라짐 | 로컬 SQLite 저장, 자료 가져오기, 연도별 비교와 암호화 백업 |
| **게시 실행 파일** | `TaxPlanner.Simple.exe` | `TaxPlanner.exe` |

두 앱은 `TaxPlanner.Core`의 계산 엔진과 귀속연도별 세법을 공유합니다. **2026년 귀속** 예상 정산을 지원하며, 상세판에서 **2025년 귀속**은 검증된 기본 산식과 카드 공제까지 조회할 수 있습니다. [세법과 공식 출처](docs/TAX_RULES.md) · [지원 범위](docs/KNOWN_LIMITATIONS.md)

## 간편판 사용 순서

1. 귀속연도, 연간 총급여, 이미 낸 소득세와 지방소득세를 입력합니다.
2. 해당 공제 항목만 펼쳐 연간 금액을 입력합니다. 홈택스 간소화 자료에서는 항목별 합계를 옮겨 적습니다.
3. **예상세액 계산**을 누르고 정산 차액과 **계산 근거**를 확인합니다.

상세판은 사용자와 귀속연도를 선택한 뒤 급여·공제 자료를 입력합니다. 엑셀 양식과 자료 가져오기 절차는 별도 안내를 참고하세요. [상세판 사용자 안내](docs/USER_GUIDE.md) · [자료 가져오기](docs/FILE_IMPORT.md)

## 소스에서 실행하기

Windows와 **.NET 10 SDK**가 필요합니다. 아래 명령은 간편판을 실행합니다.

```powershell
git clone https://github.com/Lucid-Kim/TaxPlanner.git
Set-Location TaxPlanner
dotnet restore .\TaxPlanner.sln
dotnet run --project .\TaxPlanner.Simple\TaxPlanner.Simple.csproj
```

상세판 실행과 전체 빌드·테스트 명령입니다.

```powershell
dotnet run --project .\TaxPlanner.App\TaxPlanner.App.csproj
dotnet build .\TaxPlanner.sln -c Release
dotnet test .\TaxPlanner.sln -c Release
```

Windows x64 자체 포함 실행 파일은 각 앱을 게시해서 생성합니다. 게시 명령과 결과 폴더는 [빌드와 배포 안내](docs/BUILD_GUIDE.md)에 있습니다.

## 프로젝트 구성

| 경로 | 역할 |
| --- | --- |
| [`TaxPlanner.Simple`](TaxPlanner.Simple/) | 간편판 WPF 화면과 연간 합계 입력 |
| [`TaxPlanner.App`](TaxPlanner.App/) | 상세판 WPF 화면과 자료 관리 |
| [`TaxPlanner.Core`](TaxPlanner.Core/) | 세액 계산, 공제 자격 판단, 시뮬레이션 |
| [`TaxPlanner.Infrastructure`](TaxPlanner.Infrastructure/) | EF Core·SQLite, 가져오기·내보내기 및 백업 |
| [`TaxPlanner.Tests`](TaxPlanner.Tests/) | xUnit 계산·저장·UI 회귀 테스트 |
| [`data/TaxRules`](data/TaxRules/) | 공개된 귀속연도별 세법 규칙과 검증 상태 |

## 로컬 자료와 문서

상세판은 `%LOCALAPPDATA%\TaxPlanner`에 자료를 보관합니다. 운영 SQLite와 마이그레이션용 사본은 평문이며, 앱에서 생성하는 `.tpbackup`은 암호화됩니다. [개인정보와 보관 방식](docs/PRIVACY.md)

[아키텍처](docs/ARCHITECTURE.md) · [테스트 계획](docs/TEST_PLAN.md) · [QA 결과](docs/QA_REPORT.md) · [변경 이력](CHANGELOG.md)
