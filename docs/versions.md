# TankOps 버전 고정표 (2026-12-20 확인)

> 2026-12-20에 NuGet(api.nuget.org), MCR(mcr.microsoft.com)에서 **최신 안정 버전**을 조회하고, 각 패키지의 대상 프레임워크(TFM)·의존성을 확인해 서로 호환되는 조합으로 정했다. 버전을 올릴 때는 이 표부터 고치고, 바꾼 이유는 아래 "호환성 결정 기록"에 남긴다.
> 패키지 버전은 구현 단계에서 `Directory.Packages.props`(Central Package Management)로 한곳에서 관리한다.

## 런타임·도구

| 구분 | 버전 | 비고 |
|---|---|---|
| .NET SDK | **11.0.101** (`global.json` 고정, `rollForward: latestPatch`) | 로컬 설치 확인. 10.0.402도 설치되어 있음 |
| 대상 프레임워크 | `net11.0` (WPF 단말만 `net11.0-windows`) | C# 15 |
| 컨테이너 기반 이미지 | `mcr.microsoft.com/dotnet/aspnet:11.0.1`, `sdk:11.0.101` | `deploy/Dockerfile` 에서 패치 버전까지 고정 |
| SQL Server | **2025 CU11** `mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04` (Developer 에디션) | 호환성 수준 170 |
| Docker | 29.10.1 (로컬) | Testcontainers·Aspire·Compose 공용 |
| Git | 2.56.1 | |
| Node.js | 불필요 | Playwright는 .NET 바인딩 사용 |

## NuGet 패키지

### 웹·업무

| 패키지 | 버전 | 용도 | TFM 확인 |
|---|---|---|---|
| Microsoft.AspNetCore.Identity.EntityFrameworkCore | 11.0.1 | 로그인·역할 | net11.0 |
| Microsoft.AspNetCore.OpenApi | 11.0.1 | OpenAPI 문서 | net11.0 |
| Scalar.AspNetCore | 3.6.0 | API 문서 UI (Swashbuckle 대체) | net10.0 / net11.0 |
| MudBlazor | 9.16.0 | Blazor UI 컴포넌트(데이터 그리드·폼·다이얼로그) | net8.0~net11.0 |
| FluentValidation | 12.2.0 | 입력 검증(오더·기준정보) | net8.0 (상위 호환) |
| Quartz.Extensions.Hosting | 4.10.0 | 일마감·월정산·Outbox 스케줄 | net10.0 (상위 호환) |
| Microsoft.Extensions.Http.Resilience | 11.1.0 | ERP 송신 재시도·서킷 브레이커 | net11.0 |

### 데이터

| 패키지 | 버전 | 용도 | TFM 확인 |
|---|---|---|---|
| Microsoft.EntityFrameworkCore.SqlServer | 11.0.1 | ORM(일반 CRUD·마이그레이션) | net11.0 |
| Microsoft.EntityFrameworkCore.Design | 11.0.1 | `dotnet ef` 마이그레이션 | net11.0 |
| Microsoft.Data.SqlClient | **7.1.2** (EF Core가 가져오는 버전, 별도 고정 안 함) | Dapper 연결 | 아래 결정 기록 참조 |
| Dapper | 2.1.100 | 집계 조회·저장 프로시저 호출 | net10.0 / netstandard2.0 |

### 현장 연동·리포트

| 패키지 | 버전 | 용도 | TFM·라이선스 |
|---|---|---|---|
| FluentModbus | 5.3.2 | Modbus TCP 클라이언트(어댑터)·서버(시뮬레이터) | netstandard2.0/2.1, MIT |
| System.IO.Ports | 11.0.1 | 실제 계근 인디케이터 RS-232 연결(선택) | net11.0 |
| QuestPDF | 2026.9.2 | 송장·정산서 PDF | Community License(연매출 100만 달러 미만 조직·개인 무료) |
| ClosedXML | 0.105.1 | 일일 재고·월 정산 Excel | netstandard2.0, MIT |

### 운영·관측

| 패키지 | 버전 | 용도 |
|---|---|---|
| Aspire.Hosting.AppHost / Aspire.Hosting.Dotnet / Aspire.Hosting.SqlServer | 17.0.2 | 로컬 개발 오케스트레이션·대시보드 (`Aspire.AppHost.Sdk` 는 17에서 폐지 예정 → 일반 SDK + 패키지) |
| Aspire.Microsoft.EntityFrameworkCore.SqlServer | 17.0.2 | DbContext 등록·헬스체크·텔레메트리 |
| OpenTelemetry.Extensions.Hosting / Exporter.OpenTelemetryProtocol | 1.22.0 | 추적·메트릭 |
| Serilog.AspNetCore | 11.0.1 | 구조화 로그(파일·콘솔) |

### 테스트·품질

| 패키지 | 버전 | 용도 |
|---|---|---|
| xunit.v3 | 4.0.4 | 단위·통합 테스트 |
| (Microsoft Testing Platform v2) | SDK 내장 | 테스트 러너. `global.json` 의 `test.runner` 로 지정, xunit.v3 가 MTP 실행 파일을 만들므로 Microsoft.NET.Test.Sdk 불필요 |
| Shouldly | 4.3.0 | 단언(FluentAssertions 8은 상용 라이선스라 제외) |
| NSubstitute | 6.2.0 | 대역(mock) |
| Testcontainers.MsSql | 4.17.0 | SQL Server 통합 테스트 |
| Respawn | 7.0.0 | 테스트 간 DB 초기화 |
| bunit | 2.15.2 | Blazor 컴포넌트 테스트 |
| Verify.XunitV3 | 33.9.4 | 송장 PDF·ERP 전문 스냅샷 테스트 |
| Microsoft.Playwright | 1.66.1 | E2E(출하 흐름) |
| Microsoft.Testing.Extensions.CodeCoverage | 18.12.0 | 커버리지(MTP 확장, coverlet 대체) |
| Microsoft.CodeAnalysis.NetAnalyzers | 11.0.101 | 정적 분석(SDK 내장, 경고를 오류로) |

## 호환성 결정 기록

| 날짜 | 대상 | 결정 | 근거 |
|---|---|---|---|
| 2026-12-20 | .NET 11 vs 10 LTS | **.NET 11 (STS)** 채택 | "가능한 최신 도구" 요구. 모든 주요 패키지가 net11.0 또는 하위 TFM(상위 호환)으로 제공됨을 확인. STS 지원 종료 전 .NET 12 LTS(2027-11 예정)로 올리는 계획을 ADR-0002에 기록 |
| 2026-12-20 | Microsoft.Data.SqlClient | **8.0.0을 직접 참조하지 않고** EF Core 11.0.1이 의존하는 **7.1.2** 사용 | EF Core SqlServer 11.0.1 nuspec이 SqlClient 7.1.2에 의존. Dapper용으로 8.0을 따로 올리면 메이저 버전이 섞여 EF 프로바이더 동작을 보장할 수 없음. EF Core가 8.x를 채택하면 같이 올림 |
| 2026-12-20 | Testcontainers.MsSql 기본 이미지 | 기본값(`2022-CU14-ubuntu-22.04`) 대신 **`2025-CU11-ubuntu-24.04` 명시** | 패키지 기본 이미지가 2022. 운영(2025)과 테스트 엔진 버전을 맞춤 |
| 2026-12-20 | Aspire SQL Server 리소스 이미지 | 기본값(`2022-latest`) 대신 `WithImageTag("2025-CU11-ubuntu-24.04")` | 위와 같은 이유 |
| 2026-12-20 | Aspire 17 (net10.0 자산) + net11.0 AppHost | net11.0 AppHost에서 net10.0 패키지 자산 사용 | NuGet 상위 호환 규칙. **확인 완료(2026-12-20)**: AppHost 빌드·실행, SQL 2025 컨테이너 기동, Web/Worker 기동 확인 |
| 2026-12-20 | Quartz 4.10 (net10.0 자산만) | net11.0에서 그대로 사용 | 상위 호환. **확인 완료(2026-12-20)**: Worker 빌드·실행. 단, Quartz 4 는 `IJob.Execute(IJobExecutionContext, CancellationToken)` 이 `ValueTask` 를 반환하고 `AddJob(JobKey)` 대신 `ScheduleJob<T>(trigger, job)` 을 쓴다 |
| 2026-12-20 | Modbus 라이브러리 | NModbus 3.0.83(4.0은 알파) 대신 **FluentModbus 5.3.2** | 클라이언트·서버를 하나의 라이브러리로 제공, 안정 버전, MIT |
| 2026-12-20 | 단언 라이브러리 | Shouldly 4.3.0 (5.0은 프리뷰) | FluentAssertions 8.x는 상용 라이선스 |
| 2026-12-20 | EF Core 호환성 수준 | `UseSqlServer(..., o => o.UseCompatibilityLevel(170))` | SQL Server 2025의 `json` 타입 등을 EF가 사용하도록 명시 |
| 2026-12-20 | Microsoft.Bcl.Cryptography | **11.0.1 로 전이 의존성 고정** (`CentralPackageTransitivePinningEnabled`) | SqlClient 7.1.2·Aspire 가 가져오는 11.0.0 / 10.0.15 에 고위험 취약점(GHSA-jhxf-6qff-p2jg). NU1903 이 경고-오류로 빌드를 막음. 상위 패키지가 패치 버전을 참조하면 고정 해제 |
| 2026-12-20 | Aspire AppHost 프로젝트 형식 | `Aspire.AppHost.Sdk` 대신 `Microsoft.NET.Sdk` + `Aspire.Hosting.AppHost`/`Aspire.Hosting.Dotnet` + `AddDotnetProject(경로)` | Aspire 17 에서 SDK 방식이 폐지 예정(ASPIRE012 경고 → 경고-오류 정책상 빌드 실패) |
| 2026-12-20 | 테스트 러너 | Microsoft.NET.Test.Sdk·coverlet 제거, **MTP v2** 사용 | .NET 11 SDK 의 `dotnet test` 가 MTP 를 기본 지원. xunit.v3 4.x 는 MTP 네이티브 |
| 2026-12-20 | Microsoft.Data.SqlClient 직접 참조(FieldSim) | **7.1.2** 를 중앙 버전에 명시 | FieldSim 은 EF 없이 Dapper 로 장부만 읽는다. EF 와 같은 7.1.2 로 맞춰 메이저 혼용을 피함 |
| 2026-12-20 | QuestPDF 2026.9 글꼴 | OS 글꼴 자동 사용 안 함 → `FontManager.RegisterFontFromStream` 으로 글꼴 파일 등록, **파일에 기록된 패밀리 이름 하나만** 지정 | 2026.9 부터 `RegisterFontWithCustomName` 폐기(CS0618), 없는 패밀리를 폴백 목록에 넣어도 예외. Windows 는 맑은 고딕, 컨테이너·CI 는 `fonts-nanum` 설치, 그 밖은 `TANKOPS_PDF_FONT_DIR` |
| 2026-12-20 | WPF 단말(net11.0-windows) | `EnableWindowsTargeting=true` | Linux CI 에서도 컴파일·분석기 검사. 실행은 Windows 전용 |
| 2026-12-20 | SQL Server 필터 인덱스 | `NOT IN` 대신 `IN (열린 상태 목록)` | 필터 인덱스 술어는 `NOT IN` 을 지원하지 않아 마이그레이션 실패(통합 테스트에서 검출) |
| 2026-12-20 | EF 소유 컬렉션 복합 키 | 키의 정수 열에 `ValueGeneratedNever()` | 관례상 IDENTITY 로 만들어져 검정표 행·정산 라인 삽입이 실패(통합 테스트에서 검출) |
| 2026-12-20 | MudBlazor 9 API | `MudTabs.PanelClass` → `TabPanelsClass`, `MudTextField.Dense` 없음(→ `Margin.Dense`) | MudBlazor 분석기(MUD0002)가 빌드에서 검출 |
