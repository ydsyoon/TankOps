# ERD (논리 모델)

> SQL Server 2025, 단일 데이터베이스 `TankOps`. 스키마로 모듈을 나눈다: `md`(기준정보), `ord`(오더), `inv`(재고), `trk`(탱크로리), `vsl`(선박), `stl`(마감·정산), `itf`(연계), `sec`(보안·감사).
> 모든 테이블 공통 컬럼: `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`(원장 제외), 변경 가능한 테이블은 `RowVersion rowversion`.
> 수량 컬럼: 체적 `decimal(18,0)` L, 질량 `decimal(18,0)` kg, 밀도 `decimal(7,1)`, 온도 `decimal(5,1)`, VCF `decimal(7,5)`, 금액 `decimal(18,0)`.

```mermaid
erDiagram
  OWNER ||--o{ CONTRACT : has
  OWNER ||--o{ ORDER : places
  PRODUCT ||--o{ ORDER : for
  PRODUCT ||--o{ TANK : stores
  TANK ||--o{ STRAPPING_TABLE : calibrated_by
  STRAPPING_TABLE ||--o{ STRAPPING_ROW : rows
  ORDER ||--o{ ORDER_TANK : assigned
  TANK ||--o{ ORDER_TANK : assigned
  ORDER ||--o{ RESERVATION : reserves
  OWNER ||--o{ INVENTORY_BALANCE : owns
  TANK ||--o{ INVENTORY_BALANCE : holds
  OWNER ||--o{ OWNER_STOCK : owns
  PRODUCT ||--o{ OWNER_STOCK : of
  OWNER ||--o{ LEDGER_ENTRY : posts
  TANK ||--o{ LEDGER_ENTRY : posts
  LEDGER_ENTRY ||--o| LEDGER_ENTRY : reverses
  TANK ||--o{ TANK_GAUGING : measured
  ORDER ||--o{ TRUCK_TICKET : fulfilled_by
  VEHICLE ||--o{ TRUCK_TICKET : uses
  DRIVER ||--o{ TRUCK_TICKET : drives
  LOADING_BAY ||--o{ TRUCK_TICKET : loads_at
  TRUCK_TICKET ||--o{ WEIGHING_RECORD : weighed
  TRUCK_TICKET ||--o| BATCH_RESULT : metered
  TRUCK_TICKET ||--o| WAYBILL : invoiced
  ORDER ||--o{ VESSEL_OPERATION : fulfilled_by
  VESSEL_CALL ||--o{ VESSEL_OPERATION : contains
  DAILY_CLOSE ||--o{ CLOSE_LINE : per_tank
  OWNER ||--o{ SETTLEMENT : billed
  SETTLEMENT ||--o{ SETTLEMENT_LINE : lines
  OUTBOX_MESSAGE }o--|| ORDER : about

  OWNER {
    int OwnerId PK
    varchar Code UK
    nvarchar Name
    char BizRegNo
    varchar Status
  }
  PRODUCT {
    int ProductId PK
    varchar Code UK
    nvarchar Name
    varchar VcfGroup
    decimal RefDensity15
    bit IsBonded
    decimal LossTolerancePct
  }
  TANK {
    int TankId PK
    varchar Code UK
    int ProductId FK
    decimal CapacityL
    decimal SafeFillPct
    varchar OpState
    datetimeoffset SettleUntil
  }
  STRAPPING_TABLE {
    int StrappingTableId PK
    int TankId FK
    int Version
    date ValidFrom
    bit IsActive
  }
  STRAPPING_ROW {
    int StrappingTableId PK
    int LevelMm PK
    decimal VolumeL
  }
  CONTRACT {
    int ContractId PK
    int OwnerId FK
    date ValidFrom
    date ValidTo
    decimal StorageRatePerKlMonth
    decimal HandlingRatePerKl
    decimal MinStorageFee
  }
  ORDER {
    bigint OrderId PK
    varchar OrderNo UK
    varchar ErpOrderNo UK
    int OwnerId FK
    int ProductId FK
    varchar Direction
    varchar Mode
    decimal PlannedQtyL15
    decimal CompletedQtyL15
    varchar Status
    date ValidFrom
    date ValidTo
    decimal CustomsClearedQtyL15
  }
  ORDER_TANK {
    bigint OrderId PK
    int TankId PK
    decimal AllocatedQtyL15
  }
  RESERVATION {
    bigint ReservationId PK
    bigint OrderId FK
    int OwnerId
    int ProductId
    decimal QtyL15
    decimal ConsumedQtyL15
    varchar Status
  }
  OWNER_STOCK {
    int OwnerId PK
    int ProductId PK
    decimal BookQtyL15
    decimal BookMassKg
    decimal ReservedQtyL15
    decimal HeldQtyL15
    rowversion RowVersion
  }
  INVENTORY_BALANCE {
    int OwnerId PK
    int TankId PK
    int ProductId
    decimal QtyL15
    decimal MassKg
    decimal HeldQtyL15
    rowversion RowVersion
  }
  LEDGER_ENTRY {
    bigint EntryId PK
    int OwnerId FK
    int TankId FK
    int ProductId
    varchar TxnType
    decimal QtyL15
    decimal MassKg
    date BusinessDate
    varchar RefType
    bigint RefId
    bigint ReversalOfEntryId FK
    varchar IdempotencyKey UK
    datetimeoffset PostedAt
    nvarchar PostedBy
  }
  TANK_GAUGING {
    bigint GaugingId PK
    int TankId FK
    datetimeoffset MeasuredAt
    varchar Source
    int LevelMm
    int WaterMm
    decimal TempC
    decimal Density15
    decimal TovL
    decimal FwL
    decimal GovL
    decimal Vcf
    decimal GsvL
    decimal MassAirKg
    varchar Quality
  }
  VEHICLE {
    int VehicleId PK
    varchar PlateNo UK
    decimal MaxGrossKg
    decimal TareRefKg
    date InspectionValidTo
  }
  DRIVER {
    int DriverId PK
    nvarchar Name
    date LicenseValidTo
  }
  LOADING_BAY {
    int BayId PK
    varchar Code UK
    varchar ControllerAddress
    bit IsActive
  }
  TRUCK_TICKET {
    bigint TicketId PK
    varchar TicketNo UK
    bigint OrderId FK
    int VehicleId FK
    int DriverId FK
    int BayId FK
    int TankId FK
    varchar Status
    decimal PresetQtyL
    date BusinessDate
  }
  WEIGHING_RECORD {
    bigint WeighingId PK
    bigint TicketId FK
    varchar Kind
    decimal WeightKg
    bit IsManual
    datetimeoffset WeighedAt
  }
  BATCH_RESULT {
    varchar BatchId PK
    bigint TicketId FK
    decimal GovL
    decimal AvgTempC
    decimal Density15
    decimal Vcf
    decimal GsvL
    decimal MassAirKg
  }
  WAYBILL {
    bigint WaybillId PK
    bigint TicketId FK
    varchar WaybillNo UK
    int PrintCount
  }
  VESSEL_CALL {
    bigint VesselCallId PK
    nvarchar VesselName
    varchar Berth
    datetimeoffset Eta
    datetimeoffset Etd
  }
  VESSEL_OPERATION {
    bigint VesselOpId PK
    bigint VesselCallId FK
    bigint OrderId FK
    bigint OpeningGaugingId
    bigint ClosingGaugingId
    decimal ShipFigureL15
    decimal ShoreFigureL15
  }
  DAILY_CLOSE {
    date BusinessDate PK
    varchar Status
    nvarchar ClosedBy
    nvarchar ApprovedBy
  }
  CLOSE_LINE {
    date BusinessDate PK
    int TankId PK
    decimal BookQtyL15
    decimal PhysicalQtyL15
    decimal DiffPct
    varchar Result
  }
  SETTLEMENT {
    bigint SettlementId PK
    int OwnerId FK
    char YearMonth
    varchar Status
    bigint CorrectsSettlementId
    decimal SupplyAmount
    decimal VatAmount
  }
  SETTLEMENT_LINE {
    bigint LineId PK
    bigint SettlementId FK
    varchar FeeType
    decimal BaseQty
    decimal UnitPrice
    decimal Amount
  }
  OUTBOX_MESSAGE {
    uniqueidentifier MessageId PK
    varchar MessageType
    json Payload
    varchar Status
    int AttemptCount
    datetimeoffset NextAttemptAt
    nvarchar LastError
  }
```

## 주요 제약·인덱스

| 대상 | 제약 / 인덱스 | 이유 |
|---|---|---|
| `inv.LedgerEntry` | `INSTEAD OF UPDATE, DELETE` 트리거로 차단, 앱 계정에 UPDATE/DELETE 권한 미부여 | 추가만 가능(BR-07, NFR-02) |
| `inv.LedgerEntry` | `UNIQUE(IdempotencyKey)` | 중복 전기 방지(BR-17) |
| `inv.LedgerEntry` | `CHECK (BusinessDate > 마지막 마감일)`는 트리거로 검사 | 마감일 잠금(BR-07) |
| `inv.LedgerEntry` | `IX(OwnerId, BusinessDate) INCLUDE(QtyL15, MassKg)` | 수불부 조회 |
| `inv.InventoryBalance` | `CHECK (QtyL15 >= 0)` | 음수 재고 방지(최후 방어선) |
| `inv.OwnerStock` | `CHECK (BookQtyL15 >= 0 AND ReservedQtyL15 >= 0 AND HeldQtyL15 >= 0)`, `rowversion` | 화주×제품 가용재고의 동시성 지점(BR-01/01b). 예약·출고는 모두 이 행을 갱신하므로 동시 승인은 여기서 충돌한다 |
| `inv.Reservation` | 필터 인덱스 `WHERE Status = 'Active'` | 가용재고 계산 |
| `trk.BatchResult` | `PK(BatchId)` | 배치 멱등 |
| `ord.Order` | `UNIQUE(ErpOrderNo) WHERE ErpOrderNo IS NOT NULL` | ERP 재수신 멱등 |
| `itf.OutboxMessage` | `IX(Status, NextAttemptAt)` | 송신 대상 선택 |
| `sec.AuditLog` | `json` 컬럼(Before/After) | SQL Server 2025 네이티브 JSON |

## 저장 프로시저 (P2~P3)

| 이름 | 역할 | 호출 |
|---|---|---|
| `inv.usp_Ledger_Verify` | 원장 합 = 잔액 검산, 불일치 목록 반환 | 일마감 사전 점검 |
| `stl.usp_DailyClose_Calculate` | 탱크별 장부·실물 차이 계산 | 일마감 |
| `stl.usp_Settlement_Calculate` | 월 보관료(일별 잔액 기반)·작업료 집계 | 월 정산(Dapper) |
| `inv.usp_OwnerLedger_Report` | 화주별 수불부 집계 | 리포트 |

## 구현 반영 (2026-12-20, 마이그레이션 `InitialSchema` → `LedgerProtection` → `OperationsAndSettlement`)

실제 테이블(스키마별):

| 스키마 | 테이블 |
|---|---|
| `md` | Owner, Product, Tank, StrappingTable, StrappingRow, Vehicle, VehicleOwner, Driver, LoadingBay |
| `ord` | Order, OrderTank |
| `inv` | LedgerEntry, InventoryBalance, OwnerStock, Reservation, TankGauging |
| `trk` | TruckTicket |
| `vsl` | VesselCall, VesselOperation, VesselOpTank |
| `stl` | DailyClose, CloseLine, DailyBalance, Contract, Settlement, SettlementLine |
| `ops` | ApprovalRequest, 시퀀스 TicketNoSeq·WaybillNoSeq·SettlementNoSeq·VesselCallNoSeq |
| `itf` | OutboxMessage, InboundMessage |
| `fld` | AtgSnapshot, ScaleState |
| `sec` | AspNet* (Identity), AuditLog |

논리 모델과 달라진 점:

| 설계 | 구현 | 이유 |
|---|---|---|
| `trk.BatchResult` 별도 테이블 | `trk.TruckTicket` 의 배치 열 + `UNIQUE(BatchId) WHERE BatchId IS NOT NULL`, 원장 `BATCH:{BatchId}` 멱등 키 | 출하표 1건 = 배치 1건이라 분리 이득이 없음. 멱등은 원장 키로 보장 |
| 차량당 진행 중 출하표 1건 | `UNIQUE(VehicleId) WHERE Status IN (열린 상태들)` | 필터 인덱스는 `NOT IN` 미지원 |
| `stl.usp_DailyClose_Calculate`, `inv.usp_OwnerLedger_Report` | C# 도메인(`CloseLine.Reconcile`) + Dapper 집계(`ReportingQueries`) | 대사·배분은 도메인 테스트로 검증하는 편이 명확. 정산만 SP 를 두고 C# 계산과 교차검증(BR-20·21) |
| `sec.AuditLog` Before/After | `Changes` JSON 하나(속성별 from/to) | EF `SaveChangesInterceptor` 가 변경 속성만 기록 |
| 검정표 행·정산 라인 키 | 소유 컬렉션 복합 키(부모 Id + LevelMm / LineNo), IDENTITY 아님 | 행 번호가 업무 의미를 가짐 |

