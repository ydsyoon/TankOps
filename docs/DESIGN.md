# TankOps 설계서

> 액체화물 탱크터미널 **오더·재고·출하·정산 관리 시스템** (C# / .NET 11 / ASP.NET Core / SQL Server 2025)
> 문서 상태: **설계 v0.1 · P0~P4 구현 반영** · 작성일 2026-12-20
> 대상 터미널·고객사·데이터는 모두 가상이다.

> **구현 반영 요약(2026-12-20).** P0~P4 전 범위를 구현했다. 설계와 달라진 결정은 각 문서에 기록했다: 테이블·제약 → [ERD "구현 반영"](erd.md), 연계 헤더·경로·레지스터 11번 → [인터페이스 정의](interface-spec.md), 라이브러리·호환성 → [버전 고정표 결정 기록](versions.md), VCF 검증 한계 → [ADR-0006 구현 메모](adr/0006-vcf-calculation.md). 아직 하지 않은 것: E2E(Playwright)·bUnit·`dotnet format` CI 단계, `docs/ops/runbook.md`·`docs/screens.md`(실행·시연 절차는 README 에 있음), 실제 API MPMS 11.1 검증 예제 대조.

관련 문서: [요구사항](requirements.md) · [업무 규칙 카탈로그](business-rules.md) · [ERD](erd.md) · [인터페이스 정의](interface-spec.md) · [버전 고정표](versions.md) · [ADR](adr/README.md)

---

## 1. 목적과 범위

### 1.1 목적
울산의 가상 액체화물 터미널 "울산 제1터미널"에서 여러 화주(貨主)의 석유제품을 탱크에 보관하고, 선박·파이프라인·탱크로리로 입출하하는 업무를 하나의 시스템으로 관리한다. 주요 설계 목표는 다음과 같다.

| 설계 목표 | 설계에서 다루는 곳 |
|---|---|
| C# / .NET 업무 시스템 개발 | 전체 (ASP.NET Core, Blazor, EF Core, Worker Service) |
| 재고·주문 같은 업무 규칙을 코드로 구현 | §5 도메인 모델, [업무 규칙 카탈로그](business-rules.md) (BR ↔ 테스트 추적) |
| 숫자·데이터의 정확성 | §6 수량 계산(VCF·반올림), §5.4 원장, 일마감 실물 대사 |
| ERP·생산관리 연계 | §8 ERP 인터페이스(Outbox, 멱등성, 재전송) |
| 스마트팩토리 현장 연동 | §9 현장 설비(ATG·출하 제어기 Modbus TCP, 계근대 전문) |
| 요구사항 정의·문서화·인수인계 | 요구사항, ADR, 운영 매뉴얼, BR 추적표 |
| 형상관리 | §12 Git 운영 규칙 |

### 1.2 범위

| 포함 | 제외 (명시적 비범위) |
|---|---|
| 기준정보(화주·제품·탱크·스트래핑 테이블·차량·Bay·계약) | 실제 장비 연결(시뮬레이터로 대체, 연결 지점은 인터페이스로 분리) |
| 입출고 오더, 예약, 승인 | 선박 운항·하역 장비 제어 상세 |
| 탱크 계측·체적 환산(VCF)·화주별 재고 원장 | 회계 전표(ERP 영역, 연계 데이터만 송신) |
| 탱크로리 출하(계근·프리셋·송장) | 세관 시스템 실연동(통관 수량은 수기·ERP 수신으로 입력) |
| 선박 입출하(전후 계측 차이로 수량 확정) | 이중화·고가용성 클러스터 |
| 일마감(실물 대사·손실/이득 배분), 월 정산 | 다국어 |
| ERP 송수신, 리포트(PDF·Excel) | |

### 1.3 사용자(역할)

| 역할 | 코드 | 주요 업무 |
|---|---|---|
| 시스템 관리자 | `Admin` | 사용자·권한, 기준정보 잠금 해제 |
| 운영 담당 | `Operator` | 오더 승인, 탱크 배정, 선박 작업, 일마감 |
| 계근원 | `WeighClerk` | 입문·계근·출하 처리, 송장 발행 |
| 운영 책임자 | `Supervisor` | 허용오차 초과 승인, 마감 후 정정 승인(2인 승인의 두 번째 사람) |
| 정산 담당 | `Accountant` | 계약 단가, 월 정산 확정, ERP 송신 확인 |
| 화주 조회자 | `OwnerViewer` | 자기 회사 재고·오더·송장만 조회 |

---

## 2. 업무 흐름 개요

```mermaid
flowchart LR
  ERP["ERP(가상)"] -- "오더 수신 REST" --> ORD["오더 관리"]
  OP["운영 담당"] -- "오더 등록·승인" --> ORD
  ORD -- "승인 = 재고 예약" --> INV["화주별 재고 원장"]
  ORD --> TRK["탱크로리 출하"]
  ORD --> VSL["선박 입출하"]
  ATG["탱크 계측(ATG)"] --> GAU["계측·VCF 환산"]
  GAU --> VSL
  GAU --> CLS["일마감(실물 대사)"]
  WB["계근대"] --> TRK
  BAY["출하 제어기"] --> TRK
  TRK -- "실적 전기" --> INV
  VSL -- "실적 전기" --> INV
  INV --> CLS
  CLS -- "손실/이득 배분" --> INV
  INV --> STL["월 정산"]
  STL -- "Outbox" --> ERP
  TRK -- "출하 실적 Outbox" --> ERP
```

### 2.1 탱크로리 출하 (핵심 시나리오)

```mermaid
sequenceDiagram
  participant D as 기사/차량
  participant W as 계근원(TankOps)
  participant WB as 계근대
  participant B as 출하 제어기(Bay)
  participant L as 재고 원장
  participant E as ERP(Outbox)
  D->>W: 입문(차량번호·오더번호)
  W->>W: BR-11 차량·기사·오더 유효성
  W->>WB: 공차 계근 요청
  WB-->>W: 안정값(공차 중량)
  W->>W: BR-04 프리셋 수량 계산
  W->>B: Bay 배정·프리셋 지시(Modbus)
  B-->>W: 배치 완료(GOV·평균온도·밀도)
  W->>W: VCF 환산 → GSV·질량
  W->>WB: 만차 계근 요청
  WB-->>W: 안정값(총중량)
  W->>W: BR-05 계근 순중량 vs 미터 질량 대조
  alt 허용오차 이내
    W->>L: 출고 전기(예약 소진)
    W->>E: 출하 실적 이벤트 기록(같은 트랜잭션)
    W->>D: 송장 PDF 발행·출문
  else 초과
    W->>W: 출하 보류 → Supervisor 승인 대기
  end
```

---

## 3. 아키텍처

### 3.1 선택: 모듈러 모놀리스 ([ADR-0001](adr/0001-modular-monolith.md))
업무 화면·API는 하나의 웹 앱, 배치·현장 폴링은 하나의 워커로 두고, 코드 안에서 모듈 경계(오더/재고/출하/정산/연계)를 나눈다. 소규모 팀이 운영·유지보수하는 ERP에 맞는 크기를 택했고, 분산 트랜잭션 없이 "재고 전기 + Outbox 기록"을 하나의 DB 트랜잭션으로 묶을 수 있다는 점이 결정적이다.

```mermaid
flowchart TB
  subgraph Clients
    BR["브라우저<br/>Blazor Server(MudBlazor)"]
    WPF["계근 단말 WPF (P4, 선택)"]
  end
  subgraph App["TankOps.Web (ASP.NET Core)"]
    UI["Blazor 화면"]
    API["Minimal API /api/v1"]
  end
  subgraph Worker["TankOps.Worker (.NET Worker Service)"]
    Q["Quartz 작업<br/>일마감 점검·월정산·Outbox 송신"]
    FA["현장 어댑터<br/>ATG·Bay(Modbus) / 계근대(TCP)"]
  end
  subgraph Core["공유 라이브러리"]
    APPL["TankOps.Application<br/>유스케이스·검증·포트"]
    DOM["TankOps.Domain<br/>엔티티·값객체·BR·VCF"]
    INF["TankOps.Infrastructure<br/>EF Core·Dapper·SP·HTTP·Modbus"]
  end
  DB[("SQL Server 2025")]
  SIM["TankOps.FieldSim<br/>ATG·Bay·계근대 시뮬레이터"]
  MERP["TankOps.MockErp<br/>가상 ERP"]

  BR --> UI
  WPF --> API
  UI --> APPL
  API --> APPL
  Q --> APPL
  FA --> APPL
  APPL --> DOM
  APPL --> INF
  INF --> DB
  FA <-- "Modbus TCP / TCP 전문" --> SIM
  Q -- "HTTPS JSON" --> MERP
  MERP -- "오더 push (API Key)" --> API
```

### 3.2 계층 규칙
- `Domain`은 어떤 프로젝트도 참조하지 않는다(순수 C#). 업무 규칙과 수량 계산은 모두 여기에 둔다.
- `Application`은 `Domain`만 참조하고, DB·외부 연동은 인터페이스(포트)로 정의한다.
- `Infrastructure`가 포트를 구현한다. `Web`·`Worker`는 조립(DI)만 담당한다.
- 모듈 간 호출은 `Application`의 공개 유스케이스로만 한다(다른 모듈 테이블 직접 조회 금지, 조회용 읽기 모델은 예외로 명시).
- 아키텍처 규칙은 테스트로 강제한다(참조 방향을 검사하는 테스트를 `TankOps.Architecture.Tests`에 둠).

### 3.3 솔루션 구조 (예정)

```
TankOps/
├─ global.json                     # SDK 11.0.101 고정
├─ Directory.Build.props           # net11.0, Nullable, TreatWarningsAsErrors, 분석기
├─ Directory.Packages.props        # 중앙 패키지 버전 (versions.md와 일치)
├─ TankOps.slnx
├─ src/
│  ├─ TankOps.Domain/              # 엔티티, 값객체(Quantity, Density, Temperature), 상태기계, VCF
│  ├─ TankOps.Application/         # 유스케이스(Command/Query), 검증, 포트 인터페이스
│  ├─ TankOps.Infrastructure/      # EF Core DbContext·마이그레이션, Dapper 조회, Outbox, ERP 클라이언트,
│  │                               #   Modbus·계근대 어댑터, PDF·Excel
│  ├─ TankOps.Web/                 # Blazor Web App(Interactive Server) + Minimal API + Identity
│  ├─ TankOps.Worker/              # Quartz 작업, 현장 폴링 호스트
│  ├─ TankOps.FieldSim/            # ATG·Bay 제어기(Modbus 서버), 계근대(TCP 전문) 시뮬레이터
│  ├─ TankOps.MockErp/             # 가상 ERP(수신 로그, 장애율 설정, 오더 push)
│  ├─ TankOps.ServiceDefaults/     # OpenTelemetry·헬스체크·Resilience 공통 설정
│  ├─ TankOps.AppHost/             # Aspire 로컬 오케스트레이션
│  └─ TankOps.ScaleTerminal/       # (P4, 선택) WPF 계근 단말
├─ db/
│  ├─ procedures/                  # 일마감·월정산 저장 프로시저 (마이그레이션에서 적용)
│  ├─ triggers/                    # 원장 UPDATE/DELETE 차단
│  └─ seed/                        # 가상 기준정보(화주 5, 제품 6, 탱크 12, 스트래핑 테이블)
├─ tests/
│  ├─ TankOps.Domain.Tests/        # BR 단위 테스트, VCF 골든 테스트
│  ├─ TankOps.Application.Tests/
│  ├─ TankOps.Integration.Tests/   # Testcontainers(SQL Server 2025), 동시성, SP
│  ├─ TankOps.Web.Tests/           # bUnit 화면 컴포넌트
│  ├─ TankOps.Architecture.Tests/  # 참조 방향 규칙
│  └─ TankOps.E2E.Tests/           # Playwright: 출하 전 과정(시뮬레이터 연동)
├─ docs/                           # 본 설계 문서들, 운영 매뉴얼, 화면 정의
└─ .github/                        # CI, PR·이슈 템플릿
```

### 3.4 실행 구성
- **개발**: `dotnet run --project src/TankOps.AppHost` 한 번으로 SQL Server 컨테이너, Web, Worker, FieldSim, MockErp가 함께 뜨고 Aspire 대시보드에서 로그·추적을 본다.
- **시연·배포 형태**: `docker compose`(SQL Server + Web + Worker + FieldSim + MockErp). Aspire 없이도 실행 가능해야 한다(개발 도구가 없는 시연 PC 환경 대비).
- 설정·비밀값은 기본값 없이 환경변수/User Secrets로 주입하고, 누락 시 기동 실패(fail-fast).

---

## 4. 모듈 설계

| 모듈 | 주요 기능 | 주요 엔티티 |
|---|---|---|
| M1 기준정보 | 화주·제품·탱크·스트래핑 테이블·차량·기사·Bay·계약 단가 관리, 변경 이력 | Owner, Product, Tank, StrappingTable, Vehicle, Driver, LoadingBay, Contract |
| M2 오더 | 입고/출고 오더 등록·승인·취소, 예약, 탱크 배정, ERP 수신 오더 검증 | Order, Reservation |
| M3 재고 | 계측 입력(ATG/수기), VCF 환산, 화주별 원장·잔액, 탱크 간 이송, 재고 조정 | TankGauging, LedgerEntry, InventoryBalance, OwnerStock, Reservation, Transfer |
| M4 탱크로리 출하 | 입문~출문 상태 관리, 계근, 프리셋·배치 결과, 송장 | TruckTicket, WeighingRecord, BatchResult, Invoice(Waybill) |
| M5 선박 입출하 | 선석 일정, 작업 전후 계측, 수량 확정(전후 차), 선적 서류 수량 대비 차이 | VesselCall, VesselOperation |
| M6 마감·정산 | 일마감(실물 대사·손실/이득 배분·일자 잠금), 월 정산(보관료·작업료), 정정 전표 | DailyClose, CloseLine, Settlement, SettlementLine |
| M7 연계 | ERP 송신(Outbox)·수신, 송수신 이력, 실패 재전송 | OutboxMessage, InboundMessage |
| M8 리포트 | 일일 재고 보고서(Excel), 송장·정산서(PDF), 화주별 수불부 | (조회 전용) |
| M9 공통 | 인증·권한, 감사 로그, 2인 승인, 운영일자 | User, AuditLog, Approval, BusinessDay |

---

## 5. 도메인 모델

### 5.1 핵심 개념
- **화주(Owner)**: 탱크를 빌려 제품을 보관하는 회사. 재고 소유권의 단위.
- **공동 보관**: 한 탱크에는 한 제품만 들어가지만(혼유 금지), 같은 제품이면 여러 화주의 재고가 한 탱크에 섞여 보관될 수 있다. 실물은 탱크 단위로 계측하고, 소유는 **화주 × 탱크 원장**으로 나눈다.
- **수량 기준**: 장부 수량은 **15°C 표준체적(GSV, L@15°C)** 과 **질량(kg)** 을 함께 기록한다. 관측체적(GOV)은 계측·배치 기록에만 남긴다.

### 5.2 주요 값 객체 (Domain)

| 값 객체 | 내부 표현 | 규칙 |
|---|---|---|
| `Volume` | `decimal` 리터 + 기준(Observed/Standard15) | 기준이 다른 체적끼리 연산 금지(컴파일 단계에서 타입으로 구분: `ObservedVolume`, `StandardVolume`) |
| `Mass` | `decimal` kg | 진공중/공기중 구분 필드 |
| `Density15` | `decimal` kg/m³ | 제품군별 API 11.1 적용 밀도 범위를 설정 테이블로 두고, 범위 밖은 VCF 계산 거부 |
| `Temperature` | `decimal` °C | −50~150 |
| `Vcf` | `decimal` 소수 5자리 | 계산은 `double`(표준 절차), 결과만 반올림해 `decimal`로 보관 ([ADR-0006](adr/0006-vcf-calculation.md)) |
| `Money` | `decimal` 원 | 라인 단위 원 미만 절사(BR-21) |
| `BusinessDate` | `DateOnly` | 운영일자. 타임스탬프는 `DateTimeOffset`(UTC 저장, KST 표시) |

`float`/`double`은 VCF 계산 내부 외에는 사용하지 않는다(분석기 규칙과 코드 리뷰 체크리스트로 관리).

### 5.3 상태 기계

**오더(Order)**

```mermaid
stateDiagram-v2
  [*] --> Draft
  Draft --> Submitted: 제출(ERP 수신 시 바로 Submitted)
  Submitted --> Approved: 승인(BR-01 가용재고·BR-02 혼유·BR-08 보세 검사 → 예약 생성)
  Submitted --> Rejected: 반려(사유 필수)
  Approved --> InProgress: 첫 작업 시작
  Approved --> Cancelled: 취소(예약 해제)
  InProgress --> Completed: 잔량 0 또는 수동 완료(잔여 예약 해제)
  InProgress --> OnHold: 허용오차 초과 등
  OnHold --> InProgress: Supervisor 승인
  Completed --> Settled: 월 정산 확정
  Rejected --> [*]
  Cancelled --> [*]
  Settled --> [*]
```

**탱크로리 출하표(TruckTicket)**

`Arrived → TareWeighed → BayAssigned → Loading → Loaded → GrossWeighed → (Verified | Held) → Invoiced → Departed`, 취소는 `Loading` 이전까지만 허용(BR-12). 전이는 Domain 메서드로만 가능하고, 허용되지 않은 전이는 `DomainException`.

**탱크(Tank) 작업 상태**

`Idle / Receiving / Shipping / Settling(정치) / Maintenance` — 동시에 입고와 출고를 할 수 없고(BR-02b), 입고 직후 정치 시간 동안 출고 금지.

### 5.4 재고 원장 ([ADR-0004](adr/0004-append-only-ledger.md))
- `LedgerEntry`는 **추가만 가능(append-only)**. 수정·삭제는 DB 트리거와 DB 권한으로 막는다.
- 정정은 원 거래를 가리키는 **역분개 + 재전기**(BR-07).
- `InventoryBalance(OwnerId, TankId)`는 원장의 합을 미리 계산해 둔 잔액 테이블. 원장 기록과 **같은 트랜잭션**에서 갱신하고, `rowversion`으로 낙관적 동시성 제어(충돌 시 최대 3회 재시도 후 사용자에게 알림).
- 가용재고 = 장부재고 − 미소진 예약 − 보류수량 (BR-01).
- `OwnerStock(OwnerId, ProductId)`는 화주×제품 단위 장부·예약·보류 수량을 한 행에 모은 잔액. 가용재고는 탱크 여러 개에 걸친 합이라 `InventoryBalance`만으로는 동시 승인 경합을 한 행에서 막을 수 없다. 그래서 예약(승인)·출고 전기가 모두 이 행을 갱신하게 하고 `rowversion` 충돌로 과예약을 막는다(BR-01b, 통합 테스트에서 30건 동시 승인으로 검증). *(구현 중 추가 — 설계 초안에는 없던 테이블)*
- 매일 마감 시 `SUM(LedgerEntry)`와 `InventoryBalance`가 같은지 검산하는 저장 프로시저를 돌리고, 다르면 마감을 막는다.

| 거래 유형 | 부호 | 발생 |
|---|---|---|
| `Receipt` | + | 선박·파이프라인·탱크로리 입고 확정 |
| `Shipment` | − | 출하 확정(Verified) |
| `TransferOut` / `TransferIn` | − / + | 탱크 간 이송, 화주 간 명의 변경 |
| `GainLoss` | ± | 일마감 실물 대사 차이 배분 |
| `Adjustment` | ± | 승인된 재고 조정(사유 코드 필수) |
| `Reversal` | 원 거래의 반대 | 정정 |

---

## 6. 수량 계산 (데이터 정확성)

### 6.1 탱크 계측 → 표준체적
1. **TOV**(Total Observed Volume) = 스트래핑 테이블에서 액위(mm)로 선형 보간
2. **FW**(Free Water) = 같은 테이블로 수분 높이 환산
3. **GOV** = TOV − FW (부유식 지붕 보정 등은 비범위, 확장 지점만 둠)
4. **VCF** = f(제품군, 15°C 밀도, 관측온도) — API MPMS Ch.11.1(2004) / ASTM D1250-04 절차, 15°C 기준(Table 54A 원유·54B 제품 상당)
5. **GSV** = GOV × VCF
6. **질량(진공중)** = GSV × Density15, **질량(공기중)** = GSV × (Density15 − 1.1 kg/m³)

### 6.2 반올림·자리수 규칙 (BR-06)

| 값 | 저장 자리수 | 반올림 |
|---|---|---|
| 액위 | mm 정수 | 계측값 그대로 |
| 온도 | 0.1 °C | 사사오입(MidpointRounding.AwayFromZero) |
| 밀도(15°C) | 0.1 kg/m³ | 사사오입 |
| VCF | 소수 5자리 | 표준 규정에 따름(설정값으로 분리) |
| GOV·GSV | L 정수 | 사사오입 |
| 질량 | kg 정수 | 사사오입 |
| 금액 | 원 정수 | 라인별 원 미만 절사, 부가세도 절사 |

- 반올림은 **계산 마지막 단계에서 한 번**만 한다(중간값은 반올림하지 않음). 규칙은 `RoundingPolicy` 한 곳에 모으고 테스트로 고정한다.
- 화면 표시용 서식(천 단위 구분, kL 표시)은 저장값을 바꾸지 않는다.

### 6.3 검증 방법
- VCF: 표준 문서의 예제값과 공개 계산기 결과를 `tests/golden/vcf/*.csv`에 **출처와 함께** 저장하고 골든 테스트로 비교(허용 오차 0, 5자리 일치).
- 스트래핑 보간: 경계값(첫·마지막 행, 행과 정확히 일치, 범위 밖) 테스트.
- 원장 검산: 무작위 거래 1만 건 생성 후 잔액 = 원장 합 검사(통합 테스트).

---

## 7. 마감·정산

### 7.1 일마감 (매 운영일, Operator 실행 → Supervisor 확인)
1. 사전 점검: 진행 중 출하표·미확정 계측 없음, 원장 검산 통과
2. 탱크별 마감 계측(GSV) 입력 또는 ATG 값 확정
3. 탱크별 **장부 합계(전 화주)** vs **실물 GSV** 차이 계산
4. 차이율 ≤ 허용치(기본 ±0.20%, 제품별 설정) → 화주별 장부 비율로 `GainLoss` 자동 배분(BR-14). 끝수(L 단위)는 보유량 최대 화주에 귀속
5. 허용치 초과 → 마감 보류, 원인 메모 + Supervisor 승인 후 배분
6. 운영일자 잠금(BR-07), 일일 재고 보고서 생성, ERP로 일 재고 송신(Outbox)

### 7.2 월 정산 (Accountant)
- 보관료 = Σ(일별 마감 잔액 kL × 월 단가 ÷ 해당 월 일수), 계약별 최소 보관료 적용 (BR-20)
- 입출하 작업료 = Σ(처리량 kL × 작업 단가), 운송 수단별 단가
- 라인 금액 원 미만 절사, 부가세 10% 절사(BR-21)
- 상태: `Draft → Confirmed → SentToErp`. 확정 이후 변경은 정정 정산서로만
- 대량 집계는 저장 프로시저 `usp_Settlement_Calculate`(Dapper 호출)로 처리하고, 결과를 C# 계산과 비교하는 통합 테스트를 둔다(SP와 도메인 로직 이중화가 아니라 **검증용 대조**).

---

## 8. ERP 연계 (Outbox 패턴)
- 업무 트랜잭션(출하 확정, 마감, 정산 확정)과 `OutboxMessage` 기록을 **같은 트랜잭션**으로 커밋.
- Worker의 `OutboxDispatchJob`(5초 주기)이 `UPDLOCK, READPAST`로 미송신 건을 집어 HTTPS JSON 송신. 헤더 `Idempotency-Key: {MessageId}`로 ERP 쪽 중복 처리 방지.
- 재시도: `Microsoft.Extensions.Http.Resilience` 지수 백오프(최대 6회) → 초과 시 `DeadLetter` 상태, 화면에서 원인 확인 후 수동 재전송.
- 수신: ERP → `POST /api/v1/erp/orders` (API Key 해시 비교 + 요청 본문 HMAC-SHA256 서명 검증). 같은 `ErpOrderNo` 재수신은 멱등 처리.
- 전문 상세: [interface-spec.md](interface-spec.md)

---

## 9. 현장 설비 연동

| 설비 | 실제 환경(가정) | 이 프로젝트 | 어댑터 |
|---|---|---|---|
| 탱크 자동계측(ATG) | 레이더 게이지 → 게이지 서버 Modbus | FieldSim의 Modbus TCP 서버(탱크 12기 레지스터) | `AtgPoller`(5초 주기, 값 품질·동결 감지) |
| 출하 제어기(Bay 배치 컨트롤러) | 유량계·밸브 제어기 Modbus | FieldSim Modbus 서버(Bay 4개) | `BayController`(프리셋 쓰기·시작·완료 폴링) |
| 계근 인디케이터 | RS-232 연속 출력 | FieldSim TCP 서버(시리얼 over TCP 형식) | `WeighbridgeReader`(안정값 N회 연속 일치 시 확정) |

- 어댑터는 `Application` 포트(`ITankGaugeSource`, `IBayController`, `IScale`) 뒤에 숨겨 시뮬레이터 ↔ 실장비 교체를 설정만으로 가능하게 한다(실 RS-232는 `System.IO.Ports` 구현체 추가).
- 통신 단절 시: ATG는 마지막 값에 `Stale` 표시, Bay는 진행 중 배치를 `Unknown`으로 두고 재연결 후 누적량을 재조회해 확정(중복 전기 방지 키 = BatchId).
- 시뮬레이터는 출하량만큼 탱크 액위를 실제로 줄여 **일마감 실물 대사가 의미 있게** 동작하도록 하고, 설정으로 미터 오차·계측 노이즈를 넣어 허용오차 초과 시나리오를 재현한다.

---

## 10. 보안·감사
- ASP.NET Core Identity(쿠키) + 역할 기반 권한. `OwnerViewer`는 EF Core 전역 쿼리 필터로 자기 화주 데이터만 조회.
- 2인 승인: 허용오차 초과 출하, 마감 후 정정, 재고 조정은 요청자와 승인자가 달라야 함(BR-16).
- 감사 로그: 기준정보·오더·원장 관련 모든 변경을 `AuditLog`(누가·언제·전/후 값 JSON)로 남김. SQL Server 2025 `json` 타입 사용.
- 비밀값 기본값 없음, 연결 문자열·API Key는 환경변수/User Secrets, 저장 시 API Key는 해시.
- 입력 검증: FluentValidation(화면·API 공통), 서버 측 재검증 필수.

---

## 11. 테스트 전략

| 수준 | 도구 | 대상 | 목표 |
|---|---|---|---|
| 단위 | xUnit v3 + Shouldly | Domain: BR 전부, 상태 전이, VCF, 반올림, 정산 계산 | BR마다 테스트 1개 이상(추적표) |
| 유스케이스 | xUnit + NSubstitute | Application: 승인·출하 확정·마감 흐름 | |
| 통합 | Testcontainers(SQL Server 2025) + Respawn | 마이그레이션, 원장 트리거, SP, **동시 출하 과예약 방지**, Outbox | 실제 엔진에서 검증 |
| 화면 | bUnit | 오더 승인 다이얼로그, 출하 화면 상태 표시 | |
| 스냅샷 | Verify | 송장 PDF·ERP 전문 JSON | 의도치 않은 서식 변경 감지 |
| E2E | Playwright(.NET) | 입문 → 계근 → 출하 → 송장 → 원장·Outbox 확인(시뮬레이터 연동) | 핵심 시나리오 3개 |
| 아키텍처 | 참조 검사 테스트 | 계층 규칙 | |

- CI(GitHub Actions, ubuntu): `dotnet format --verify-no-changes` → 빌드(경고=오류) → 단위 → 통합(Testcontainers) → E2E → 커버리지 리포트 아티팩트.
- **업무 규칙 추적표**: [business-rules.md](business-rules.md)의 각 BR에 테스트 이름을 적고, CI에서 테스트 이름에 `BR-xx`가 없는 BR이 있으면 실패하게 하는 검사 스크립트를 둔다.

---

## 12. 형상관리·문서화 규칙
- 브랜치: `main`(보호) ← `feat/…`, `fix/…`, `docs/…`. 기능마다 이슈 → 브랜치 → PR → 체크리스트 셀프 리뷰 → Squash 머지.
- 커밋: Conventional Commits(`feat(order): BR-01 가용재고 검사`), 한 커밋은 한 가지 변경.
- 태그: 단계 완료마다 `v0.1.0`(P1) … `v1.0.0`(P3).
- PR 템플릿: 관련 BR/FR, 테스트 결과, 화면 캡처, AI 도구 사용 여부와 검증 방법.
- 문서: 설계 변경은 ADR 추가, 운영 절차는 `docs/ops/runbook.md`, 화면은 `docs/screens.md`. README에 개발 도구 사용 방식을 적는다.

---

## 13. 단계별 계획과 완료 기준

| 단계 | 범위 | 완료 기준 |
|---|---|---|
| **P0 기반** | 솔루션 골격, CPM, CI, Aspire·Compose, 마이그레이션 0, 시드 | CI 녹색, `AppHost` 한 번에 전체 기동, versions.md "확인 필요" 항목 해소 |
| **P1 오더·재고 원장** | M1 기준정보, M2 오더, M3 원장·잔액·예약, BR-01·02·03·07·08·09 | 동시 출하 과예약 방지 통합 테스트 통과, 원장 트리거 동작 |
| **P2 계측·출하** | 스트래핑·VCF·계측, M4 탱크로리 출하, M5 선박, FieldSim, 일마감 | Playwright E2E로 출하 전 과정 자동 검증, VCF 골든 테스트 통과, 일마감 대사·배분 |
| **P3 정산·연계·리포트** | M6 월정산(SP), M7 Outbox·ERP 수신, M8 PDF·Excel | ERP 장애 주입(장애율 100% → 복구) 후 손실·중복 0, 정산 SP ↔ C# 대조 테스트 통과 → `v1.0.0` |
| **P4 선택** | WPF 계근 단말, 정유 공정 시스템 연계(정제 제품 파이프라인 입고 이벤트) | |

---

## 14. 위험과 대응

| 위험 | 대응 |
|---|---|
| VCF 표준 해석 오류 | 골든 데이터 출처 명시, 표준 절차 단계별 중간값 테스트, 적용 범위 밖 입력은 계산 거부 |
| .NET 11(STS)·Aspire 17 조합의 미확인 호환 이슈 | P0에서 빌드로 확인, 문제 시 해당 프로젝트만 net10.0으로 내리는 대안을 versions.md에 기록 |
| 범위 과대(정산·선박까지) | P1~P2를 먼저 완결해 시연 가능 상태 확보, P3는 순차 |
| 실제 업무와 다른 단순화 | 단순화한 부분을 각 문서 "가정" 절에 명시 |
