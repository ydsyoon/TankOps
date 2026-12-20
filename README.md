# TankOps — 액체화물 탱크터미널 오더·재고·출하·정산 관리

![.NET 11](https://img.shields.io/badge/.NET-11-512BD4)
![C# 15](https://img.shields.io/badge/C%23-15-239120)
![SQL Server 2025](https://img.shields.io/badge/SQL%20Server-2025-CC2927)
![status](https://img.shields.io/badge/status-P0~P4%20implemented-2ea44f)

> **현재 단계: P0~P4 구현 완료(시연 가능).** 가상의 울산 액체화물 터미널을 대상으로 하며, 고객사·데이터는 모두 가상이다.

여러 화주의 석유제품을 탱크에 보관하고 선박·탱크로리로 입출하하는 터미널의 **오더 → 재고 예약 → 계측·체적 환산 → 출하(계근·프리셋·송장) → 일마감 실물 대사 → 월 정산 → ERP 연계**를 C#/.NET 하나로 처리하는 관리 시스템이다.

## 주요 특징

| 영역 | 구현 내용 |
|---|---|
| C#/.NET 업무 시스템(Web App) | ASP.NET Core 11 Blazor + Minimal API, EF Core 11, Worker Service |
| 재고·주문 업무 규칙을 코드로 | [업무 규칙 카탈로그](docs/business-rules.md) 25개, 규칙마다 테스트로 추적 |
| 숫자·데이터 정확성 | 15°C 체적 환산(ASTM D1250 Table 54 계열), 반올림 정책 단일화, 추가 전용 원장, 일마감 검산 |
| ERP·생산관리 연계 | Transactional Outbox + 멱등 키 + HMAC 서명, 가상 ERP 의 장애 주입(503·422)으로 재시도·DeadLetter·재송신 검증 |
| 현장 설비 연동 | ATG·출하 제어기(Modbus TCP), 계근 인디케이터(TCP 전문) 시뮬레이터와 Worker 어댑터, WPF 계근 단말 |
| 요구사항·문서화·인수인계 | 요구사항 정의서, ADR 7건, ERD, 인터페이스 정의서 |

## 업무 흐름 개요

### 전체 흐름

```mermaid
flowchart TB
    ERP[("ERP<br/>(가상)")]
    O1["오더 수신·등록<br/>IF-01 · HMAC 서명"]
    O2["탱크 배정·승인<br/>가용재고 예약<br/>BR-01~03 · BR-08"]
    TR["탱크로리 출하<br/>계근·프리셋·송장"]
    VS["선박 입출하<br/>작업 전·후 계측<br/>BR-19"]
    PL["파이프라인 입고<br/>배치 실적 · IF-13"]
    LG["재고 원장<br/>15°C 환산 · 추가 전용<br/>BR-15 · BR-17"]
    CL["일마감<br/>장부–실물 대사<br/>손실·이득 배분 · BR-14"]
    ST["월 정산<br/>보관료·작업료<br/>정산서 PDF · BR-20~22"]
    OB[["Outbox<br/>재시도 · DeadLetter"]]
    FD["현장 설비<br/>ATG · Bay 제어기 · 계근대"]

    ERP --> O1 --> O2
    O2 --> TR & VS
    TR & VS & PL --> LG
    LG --> CL --> ST
    FD -. Modbus TCP · TCP 전문 .-> TR
    FD -. ATG 마감 계측 .-> CL
    TR & VS & CL & ST --> OB
    OB -->|"IF-02 실적 · IF-03 재고 · IF-04 정산"| ERP
```

### 탱크로리 출하 상세

```mermaid
flowchart TB
    A["입문<br/>차량·기사·허용 화주<br/>BR-10 · BR-11"] --> B["공차 계근<br/>안정값만 채택<br/>BR-13"]
    B --> C["Bay·프리셋<br/>오더 잔량·최대 적재<br/>BR-04"]
    C --> D["적재<br/>Bay 제어기 · 배치 ID<br/>BR-17"]
    D --> E["만차 계근"]
    E --> F{"계근–미터 대조<br/>BR-05"}
    F -- 허용치 이내 --> G["원장 전기<br/>+ Outbox 적재"]
    F -- 초과 --> H["보류"]
    H --> I["다른 사람 승인<br/>BR-16"]
    I --> G
    G --> J["송장 PDF"] --> K["출문"]
    W[("Worker")] <-. Modbus TCP .-> D
    S["계근 인디케이터"] -. TCP 스트림 .-> B & E
```

실선은 업무 순서, 점선은 현장 설비 연동이다. BR 번호는 [업무 규칙 카탈로그](docs/business-rules.md)의 규칙이며, 위반 시 처리와 검증 테스트가 함께 정리되어 있다.

## 화면

| 터미널 현황 | 탱크로리 출하 현황판 |
|---|---|
| ![터미널 현황](docs/images/01-dashboard.jpg) | ![탱크로리 출하 현황판](docs/images/02-truck-board.jpg) |
| 총 보관량, 탱크 점유율(안전 상한 대비), 화주·제품별 장부·예약·가용 재고 | 입문 → 공차 계근 → Bay·프리셋 → 적재 → 만차 계근 → 대조 → 송장 → 출문. 허용치를 넘은 출하는 `보류` |

| 탱크 계측·ATG | 승인함 |
|---|---|
| ![탱크 계측·ATG](docs/images/03-gauging-atg.jpg) | ![승인함](docs/images/04-approvals.jpg) |
| ATG 액위·온도로 계산한 GSV 와 장부 차이, 갱신 상태(Stale 감지) | 출하 보류·수기 계근·재고 조정·원장 정정·마감 초과 승인(요청자 본인은 승인 불가) |

| 입출고 오더 | 화주 수불부 |
|---|---|
| ![입출고 오더](docs/images/05-orders.jpg) | ![화주 수불부](docs/images/06-statement.jpg) |
| ERP 수신·직접 등록 오더의 상태, 실적, 예약 잔량. Excel 내려받기 | 기초 + 입고 + 출고 + 이송 + 손실/이득 + 조정 = 기말(원장에서 직접 집계) |

| ERP 연계 모니터 | 감사 로그 |
|---|---|
| ![ERP 연계 모니터](docs/images/07-erp-outbox.jpg) | ![감사 로그](docs/images/08-audit-log.jpg) |
| Outbox 메시지 상태·재시도·DeadLetter·재송신 | 누가·언제·무엇을·전/후 값(Worker 자동 처리 포함) |

| 현장 시뮬레이터 | 가상 ERP |
|---|---|
| ![현장 시뮬레이터](docs/images/09-fieldsim.jpg) | ![가상 ERP](docs/images/10-mock-erp.jpg) |
| 계근대·Bay 제어기·ATG 상태와 장애 주입(카운터 동결, 센서 오류, 누유, 비상정지) | 서명된 오더 발신, 수신 실적 확인, 일시 장애·영구 오류 주입 |

## 설계 문서

| 문서 | 내용 |
|---|---|
| [설계서](docs/DESIGN.md) | 목적·범위, 아키텍처, 모듈, 도메인 모델, 수량 계산, 마감·정산, 연계, 보안, 테스트, 단계 계획 |
| [요구사항 정의서](docs/requirements.md) | 기능(FR) 34개, 비기능(NFR) 10개 |
| [업무 규칙 카탈로그](docs/business-rules.md) | BR-01 ~ BR-22, 위반 시 처리, 검사 위치 |
| [ERD](docs/erd.md) | 스키마별 테이블, 제약·인덱스, 저장 프로시저 |
| [인터페이스 정의서](docs/interface-spec.md) | ERP REST, Modbus 레지스터 맵, 계근 전문, 내부 API |
| [버전 고정표](docs/versions.md) | 2026-12-20 기준 최신 안정 버전과 호환성 결정 |
| [ADR](docs/adr/README.md) | 주요 설계 결정 7건 |

## 기술 스택

| 분야 | 기술 |
|---|---|
| 런타임 | .NET 11 (SDK 11.0.101), C# 15 |
| 웹 | ASP.NET Core 11 Blazor Web App(Interactive Server), MudBlazor 9.16, Minimal API, OpenAPI + Scalar |
| 데이터 | SQL Server 2025 CU11, EF Core 11.0.1, Dapper 2.1.100, 저장 프로시저 |
| 배치·연계 | Quartz.NET 4.10, Microsoft.Extensions.Http.Resilience 11.1, Outbox |
| 현장 | FluentModbus 5.3.2(Modbus TCP), TCP 계근 전문, System.IO.Ports(실장비 선택) |
| 리포트 | QuestPDF 2026.9, ClosedXML 0.105 |
| 운영 | Aspire 17(로컬), Docker Compose(시연), OpenTelemetry 1.22, Serilog |
| 테스트 | xUnit v3, Shouldly, NSubstitute, Testcontainers(MsSql), Respawn, bUnit, Verify, Playwright(.NET) |
| CI | GitHub Actions |

## 진행 계획

| 단계 | 내용 | 상태 |
|---|---|---|
| 설계 | 본 문서들 | ✅ v0.1 |
| P0 기반 | 솔루션 골격·CI·Aspire·Compose | ✅ |
| P1 오더·재고 원장 | 기준정보, 오더·예약, 원장·잔액, 역분개, 명의변경·재고조정(승인), 수불부, 감사 로그, 승인함, Excel | ✅ |
| P2 계측·출하 | VCF(ASTM D1250 Table 54 계열), 검정표·계측, 탱크로리(계근·Bay·프리셋·대조·송장), 선박, 현장 시뮬레이터·어댑터, 일마감 대사·손실 배분 | ✅ |
| P3 정산·연계·리포트 | 월 정산(C# 계산 = 저장 프로시저 교차검증, 정정 정산서), ERP Outbox/수신, 가상 ERP, PDF·Excel | ✅ |
| P4 확장 | WPF 계근 단말, 파이프라인 배치 입고(생산관리 연계) | ✅ |

### 구성 요소

| 프로젝트 | 역할 | 로컬 주소(Aspire) |
|---|---|---|
| `TankOps.Web` | Blazor 업무 화면 + REST API(+ Scalar 문서 `/scalar`) | http://localhost:5155 |
| `TankOps.Worker` | Outbox 송신, 원장 검산, 자정 마감 계측, ATG 폴링·Bay 제어·계근 수신 | – |
| `TankOps.FieldSim` | 가상 ATG(Modbus 5020)·Bay 제어기(5021)·계근 인디케이터(TCP 5030) + 조작 화면(장애 주입) | http://localhost:5190 |
| `TankOps.MockErp` | 가상 ERP: 실적 수신(서명·멱등 검사, 장애 주입), 오더 발신 | http://localhost:5180 |
| `TankOps.ScaleTerminal` | 계근실 WPF 단말(Windows): 실시간 중량, 계근·대조·송장 인쇄·출문 | 데스크톱 앱 |

## 실행 방법

### 1) Aspire (개발용, 권장)

```powershell
dotnet user-secrets set "Parameters:sql-password" "<12자 이상, 대·소문자·숫자·기호>" --project src/TankOps.AppHost
dotnet user-secrets set "Parameters:seed-user-password" "<12자 이상>" --project src/TankOps.AppHost
# ERP 연계 비밀값 3개(임의 문자열): ERP→TankOps API 키·서명 키, TankOps→ERP 서명 키
dotnet user-secrets set "Parameters:erp-api-key" "<임의 32자 이상>" --project src/TankOps.AppHost
dotnet user-secrets set "Parameters:erp-inbound-hmac" "<임의 32자 이상>" --project src/TankOps.AppHost
dotnet user-secrets set "Parameters:erp-outbound-hmac" "<임의 32자 이상>" --project src/TankOps.AppHost
dotnet run --project src/TankOps.AppHost
```

대시보드 주소가 콘솔에 표시된다. Web 은 http://localhost:5155 , 현장 시뮬레이터 http://localhost:5190 , 가상 ERP http://localhost:5180 . 시연 계정은 `admin`, `op1`(운영), `wc1`(계근), `sv1`(책임자), `ac1`(정산), `ov1`(화주 조회)이고 비밀번호는 위에서 정한 `seed-user-password` 다.

### 2) Docker Compose (시연용)

```powershell
pwsh scripts/init-env.ps1
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d --build
```

Web http://localhost:8080 , 현장 시뮬레이터 http://localhost:8081 , 가상 ERP http://localhost:8082 . 비밀값은 `deploy/.env` 에만 생성되고 저장소에는 기본값이 없다(없으면 compose 가 시작을 거부한다).

### 3) 계근 단말(WPF, Windows)

```powershell
dotnet run --project src/TankOps.ScaleTerminal
```

서버 주소(기본 http://localhost:5155)와 `wc1` 계정으로 로그인한다. 비밀번호는 저장하지 않는다.

### 시연 순서(탱크로리 출하)

1. 가상 ERP 화면에서 출하 오더 전송 → TankOps 오더 목록에 `제출` 상태로 생성(IF-01, HMAC 검증, 같은 번호 재전송은 중복 처리)
2. 오더 화면에서 탱크 배정·승인 → 탱크로리 출하 화면에서 입문 등록
3. 현장 시뮬레이터에서 "차량 올리기"(공차) → 단말 또는 웹에서 계근(안정값만 채택, BR-13)
4. Bay 지정·적재 지시 → Worker 가 Bay 제어기에 프리셋·BatchId 를 쓰고 완료 결과를 읽어 원장에 1회 전기(BR-17)
5. 시뮬레이터에서 "만차 차량 올리기" → 만차 계근 → 대조(허용치 초과 시 보류 → 다른 사람이 승인, BR-16) → 송장 PDF → 출문
6. ERP 연계 화면에서 Outbox `Sent`, 가상 ERP 화면에서 수신 확인. 가상 ERP 를 "일시 장애"로 바꾸면 재시도, "영구 오류"면 DeadLetter → 재송신
7. 시뮬레이터의 카운터 동결·누유로 BR-18(Stale 계측 거부)·일마감 허용치 초과 보류를 시연

### 테스트

```powershell
dotnet test --project tests/TankOps.Domain.Tests
dotnet test --project tests/TankOps.Architecture.Tests
dotnet test --project tests/TankOps.Integration.Tests
```

통합 테스트는 Docker 가 필요하다(Testcontainers 로 SQL Server 2025 컨테이너 사용).

| 테스트 | 수 | 검증 내용 |
|---|---|---|
| Domain | 96 | 오더 상태 전이, 가용재고·예약, 혼유 금지·안전 상한, 원장 부호·역분개, VCF 기준값, 검정표 보간, 프리셋·계근 대조·안정값, 선박 클레임, 손실 배분, 정산 요율·최소보관료·정정, Outbox 백오프, 레지스터 맵 |
| Architecture | 6 | 계층 참조 방향, 수량에 부동소수점 금지, BR 코드 카탈로그·테스트 추적성 |
| Integration | 23 | 실 DB(SQL Server 2025)에서 원장·잔액 검산, 동시 승인 과예약 없음, 원장 수정·삭제·마감일 전기 차단 트리거, 탱크로리 출하 전 과정, 보류·2인 승인, 일마감 손실 배분·보류 승인, ATG Stale 거부, 정산 C#=SP, Outbox 재시도·DeadLetter, ERP 수신 서명·중복·충돌, 파이프라인 멱등, 명의변경·조정, PDF·Excel 생성 |

로컬에서 Aspire·Compose 각각으로 위 "시연 순서" 1~6을 API 스크립트로 끝까지 실행해 확인했다(2026-12-20).

## 개발 도구

설계 문서·코드·테스트 작성에 AI 코딩 도구(Claude)를 함께 사용했다. 모든 변경은 빌드(경고=오류), 단위·통합 테스트, 로컬 시연 실행으로 확인한다.
