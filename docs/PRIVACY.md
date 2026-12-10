# 개인정보와 로컬 저장소

TaxPlanner는 표시 이름, 생년월일, 가족 및 근무지, 급여와 공제 자료를 Windows 사용자 계정의 로컬 디렉터리에 저장합니다. 주민등록번호 전체와 홈택스 인증정보를 수집하지 않습니다. 자료 가져오기와 계산은 로컬에서 이루어집니다. 공식 법령 링크를 열면 브라우저가 해당 사이트에 접속하며 앱이 입력값을 전송하지 않습니다.

| `%LOCALAPPDATA%\TaxPlanner` 하위 | 저장 내용 |
| --- | --- |
| `Data/` | `TaxPlanner.db`와 SQLite 저널·WAL |
| `Backups/` | 수동·자동 암호화 백업, `Migrations/`의 마이그레이션 사본 |
| `Logs/` | 시각, 수준, 고정 이벤트 이름 |
| `Settings/` | 자동 백업 설정과 DPAPI로 보호한 자격 정보 |
| `TaxRules/` | 공개 세법 파일을 위한 로컬 경로. 기본 세법은 실행 파일에 포함 |

운영 DB, 마이그레이션용 사본, 사용자가 저장한 XLSX와 원본 PDF는 파일 권한으로 보호합니다. SQLite에는 DB 자체 암호화가 적용되어 있지 않습니다. 마이그레이션 전 백업과 복원 검증에 평문 SQLite가 한시적으로 사용될 수 있습니다. 임시 파일은 정상 종료 경로에서 정리됩니다.

`.tpbackup`은 AES-256-GCM으로 SQLite와 백업 메타데이터를 인증 암호화합니다. PBKDF2-SHA256에서 백업마다 임의의 salt와 600,000회 반복을 사용해 비밀번호로 키를 만듭니다. 같은 비밀번호로 다른 PC에서 복원할 수 있습니다. 백업 비밀번호를 분실하면 복원할 수 없습니다. Windows DPAPI `CurrentUser`는 자동 백업 자격 정보에 사용합니다. [Microsoft DPAPI](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata)

환경 설정의 삭제는 대상 DB 기록을 제거합니다. 다른 곳에 보관한 백업·마이그레이션 사본·내보낸 파일·원본은 각 파일의 보존과 삭제 권한을 따릅니다. 운영 파일, 가져오기 원본, 로그와 백업은 Git 제외 대상입니다. [저장 암호화 설계](DATA_SECURITY.md)
