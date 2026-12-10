# Windows 빌드와 배포

## 간편판 게시

`TaxPlanner.Simple`은 Core와 CommunityToolkit.Mvvm을 참조합니다. 아래 명령은 간편판만 별도 Windows x64 단일 파일로 게시합니다.

```powershell
dotnet restore .\TaxPlanner.Simple\TaxPlanner.Simple.csproj -r win-x64 -p:SelfContained=true -p:TaxPlannerReleaseRuntimeVersion=10.0.16 -p:PublishSingleFile=true
dotnet publish .\TaxPlanner.Simple\TaxPlanner.Simple.csproj -c Release -r win-x64 --self-contained true --no-restore -p:TaxPlannerReleaseRuntimeVersion=10.0.16 -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o publish/TaxPlanner.Simple-win-x64
```

`TaxPlanner.Simple.exe --verify-release <새 JSON 경로>`는 오프스크린 WPF 창에 합성 금액을 입력하고 같은 폴더에 검증 결과와 화면 PNG를 만듭니다. 현재 사용자 DB를 열지 않습니다. 일반 실행은 입력값이나 결과 파일을 만들지 않습니다.

## 상세판 빌드와 배포

Windows x64에서 .NET 10 SDK와 NuGet 원본을 사용합니다. WPF 대상 프레임워크는 `net10.0-windows10.0.19041.0`입니다. 1.0.0의 자체 포함 배포는 .NET 10.0.16 Desktop Runtime을 포함합니다. [Microsoft .NET 10 릴리스](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)

```powershell
dotnet restore .\TaxPlanner.sln
dotnet build .\TaxPlanner.sln -c Release --no-restore
dotnet test .\TaxPlanner.sln -c Release --no-build --no-restore
dotnet restore .\TaxPlanner.App\TaxPlanner.App.csproj -r win-x64 -p:SelfContained=true -p:TaxPlannerReleaseRuntimeVersion=10.0.16 -p:PublishSingleFile=true
dotnet publish .\TaxPlanner.App\TaxPlanner.App.csproj -c Release -r win-x64 --self-contained true --no-restore -p:TaxPlannerReleaseRuntimeVersion=10.0.16 -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o publish/TaxPlanner-win-x64
```

이 작업은 .NET SDK 10.0.200에서 수행했다. 패키지 복원 경로에 문제가 있으면 공식 NuGet v3(`https://api.nuget.org/v3/index.json`)를 `--source`로 지정할 수 있다. 복원과 게시의 RID 및 자체 포함 속성을 맞추고, 같은 구성에 대한 빌드와 게시를 순서대로 실행한다.

깨끗한 출력 디렉터리를 사용한다. `TaxPlanner.exe`가 배포 파일이다. 버전 및 해시는 `Get-Item .\publish\TaxPlanner-win-x64\TaxPlanner.exe`와 `Get-FileHash .\publish\TaxPlanner-win-x64\TaxPlanner.exe -Algorithm SHA256`으로 확인한다. WPF, SQLite와 Skia의 네이티브 구성요소는 실행 시 번들에서 추출된다. [Microsoft 단일 파일 게시](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/)

## 임시 DB에서 배포 검증

```powershell
$root = (New-Item -ItemType Directory -Force -Path .\artifacts\phase12).FullName
$empty = (New-Item -ItemType Directory -Force -Path (Join-Path $root 'empty-runtime')).FullName
$env:DOTNET_ROOT = $empty
$env:DOTNET_ROOT_X64 = $empty
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = (New-Item -ItemType Directory -Force -Path (Join-Path $root 'bundle')).FullName
$report = Join-Path $root ('release-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.json')
$program = (Resolve-Path .\publish\TaxPlanner-win-x64\TaxPlanner.exe).Path
$run = Start-Process -FilePath $program -ArgumentList ('--verify-release "' + $report + '"') -WindowStyle Hidden -Wait -PassThru
Get-Content -LiteralPath $report -Encoding UTF8
$run.ExitCode
```

환경 변수는 해당 PowerShell 세션에 적용된다. 진단 모드는 운영 DB와 분리된 임시 DB를 만들고 종료 코드를 반환한다. 별도의 Windows PC 검증에서도 처음에는 임시 DB 진단으로 실행할 수 있다. [QA 결과](QA_REPORT.md)
