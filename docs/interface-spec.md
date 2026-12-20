# 인터페이스 정의서

> 버전 0.1 (2026-12-20). 현장 설비 전문은 **이 프로젝트용으로 단순화한 가상 규격**이며 특정 제조사 규격이 아니다.

## 1. 목록

| ID | 방향 | 상대 | 방식 | 데이터 | 단계 |
|---|---|---|---|---|---|
| IF-01 | ERP → TankOps | 가상 ERP | HTTPS REST(JSON), API Key + HMAC | 입출고 오더 | P3 |
| IF-02 | TankOps → ERP | 가상 ERP | HTTPS REST(JSON), Outbox | 출하 실적(탱크로리·선박) | P3 |
| IF-03 | TankOps → ERP | 가상 ERP | 〃 | 일 재고(화주 × 제품) | P3 |
| IF-04 | TankOps → ERP | 가상 ERP | 〃 | 월 정산서 | P3 |
| IF-10 | ATG → TankOps | FieldSim | Modbus TCP(폴링) | 탱크 액위·온도·수분 | P2 |
| IF-11 | TankOps ↔ Bay 제어기 | FieldSim | Modbus TCP(쓰기·폴링) | 프리셋·시작·배치 결과 | P2 |
| IF-12 | 계근 인디케이터 → TankOps | FieldSim | TCP 스트림(시리얼 연속 출력 형식) | 중량·안정 여부 | P2 |
| IF-13 | 생산관리(파이프라인) → TankOps | (정유 공정 시스템 연계 가정) | REST + HMAC | 배치 입고 실적 | P4 |
| IF-20 | 브라우저 → TankOps | 사용자 | Blazor Server(SignalR) | 업무 화면 | P1~ |
| IF-21 | 외부 단말 → TankOps | WPF 단말(P4) | REST `/api/v1` (쿠키 또는 Identity 토큰) | 출하표·계근 | P4 |

## 2. ERP 연계

### 2.1 공통
- 송신(IF-02~04) Base URL·서명 키: `Integration:ErpOutbound:BaseUrl`, `Integration:ErpOutbound:HmacSecret`(기본값 없음, 없으면 송신하지 않고 재시도 대기). 경로 `POST {BaseUrl}tankops/{메시지유형 소문자}`(`shipment`·`receipt`·`dailyinventory`·`settlement`).
- 송신 헤더: `Idempotency-Key: {OutboxMessageId(GUID)}`, `X-Timestamp: {Unix 초}`, `X-Signature: {hex(HMAC-SHA256(secret, "{X-Timestamp}.{본문}"))}`(소문자 hex).
- 송신 결과 판정: 2xx·409(이미 처리) = 성공, 408·429·5xx·시간 초과 = 일시 오류(5초→15초→45초→2분→5분→15분 재시도 후 DeadLetter), 그 밖의 4xx = 영구 오류(즉시 DeadLetter, 관리자 재송신).
- 수신 인증(IF-01, IF-13): `X-Api-Key`(서버는 SHA-256 해시만 보관하고 고정시간 비교), `X-Timestamp`(Unix 초, ±5분 밖이면 거절), `X-Signature`(위와 같은 방식). 설정 `Integration:ErpInbound:ApiKeySha256`(또는 개발용 `ApiKey` → 기동 시 해시로 변환) · `HmacSecret`. 실패는 401.
- 수량 단위는 문자열이 아닌 숫자(JSON number), L@15°C 정수와 kg 정수. 날짜는 `yyyy-MM-dd`, 시각은 오프셋 포함 ISO-8601.
- 오류 응답은 RFC 9457 Problem Details(`application/problem+json`), `errors`에 필드별 사유와 BR ID.

### 2.2 IF-01 오더 수신 `POST /api/v1/integration/erp/orders`

```json
{
  "erpOrderNo": "SO-2026-120045",
  "ownerCode": "OWN-003",
  "productCode": "DSL",
  "direction": "Shipment",
  "mode": "Truck",
  "plannedQtyL15": 30000,
  "validFrom": "2026-12-21",
  "validTo": "2026-12-27",
  "customsClearedQtyL15": null,
  "remarks": "울산 남구 주유소 납품"
}
```

| 응답 | 의미 |
|---|---|
| `201 Created` + `{ "orderNo": "ORD-20261221-00007" }` | 신규 등록(상태 `Submitted`, 승인은 터미널이 한다) |
| `200 OK` + `{ "orderNo": ..., "duplicate": true }` | 같은 `erpOrderNo`·같은 내용 재수신(멱등) |
| `409 Conflict` | 같은 `erpOrderNo`인데 내용이 다름 |
| `422 Unprocessable Entity` | 검증 실패(미등록 화주·제품, 기간 역전 등) |

### 2.3 IF-02 출하 실적 `POST {Erp}/tankops/shipment`

```json
{
  "messageId": "6f1d0c9e-2b7a-4b0c-9a51-3b8f6a0e5d21",
  "ticketNo": "TT-20261221-0031",
  "orderNo": "ORD-20261221-0007",
  "erpOrderNo": "SO-2026-120045",
  "businessDate": "2026-12-21",
  "ownerCode": "OWN-003",
  "productCode": "DSL-ULS",
  "tankCode": "T-105",
  "vehiclePlate": "울산12가3456",
  "govL": 30120,
  "avgTempC": 8.4,
  "density15": 845.0,
  "vcf": 1.00562,
  "gsvL15": 30289,
  "massAirKg": 25234,
  "weighbridgeNetKg": 25260,
  "waybillNo": "WB-20261221-0031",
  "completedAt": "2026-12-21T10:42:13+09:00"
}
```
> 예시 수치는 형식 설명용이며 계산 검증값이 아니다(검증값은 `tests/golden`에 출처와 함께 둔다).

### 2.4 IF-03 일 재고, IF-04 월 정산
- IF-03 `POST {Erp}/tankops/daily-inventory`: `businessDate`, 화주·제품별 `openingL15, receiptL15, shipmentL15, transferL15, gainLossL15, closingL15, closingMassKg`.
- IF-04 `POST {Erp}/tankops/settlements`: 정산서 헤더(`ownerCode, yearMonth, supplyAmount, vatAmount, correctsSettlementNo`) + 라인(`feeType, baseQty, unitPrice, amount`).

### 2.5 재시도·상태

| Outbox 상태 | 전이 조건 |
|---|---|
| `Pending` | 업무 트랜잭션 커밋 시 생성 |
| `Sent` | ERP 2xx 응답 |
| `Retrying` | 5xx·시간 초과·연결 실패, `NextAttemptAt` = 지수 백오프(5s, 15s, 45s, 2m, 5m, 15m) |
| `DeadLetter` | 6회 초과 또는 4xx(400/409/422) — 화면에서 확인 후 수동 재전송 |

## 3. 현장 설비 (FieldSim 가상 규격)

### 3.1 IF-10 ATG — Modbus TCP, Unit ID 1, 탱크 n(1~12)의 기준 주소 = `(n−1) × 10`

| 오프셋 | 종류 | 형식 | 의미 |
|---|---|---|---|
| +0~1 | Input Register | UInt32 (Big-endian word order) | 액위 mm |
| +2 | Input Register | Int16, ×0.1 | 온도 °C |
| +3 | Input Register | UInt16 | 수분 높이 mm |
| +4 | Input Register | UInt16 비트 | 상태(bit0 정상, bit1 고액위 경보, bit2 저액위 경보, bit3 센서 오류) |
| +5~6 | Input Register | UInt32 | 갱신 카운터(동결 감지용, BR-18) |

### 3.2 IF-11 Bay 배치 제어기 — Modbus TCP, Bay n의 Unit ID = n

| 주소 | 종류 | 형식 | 의미 |
|---|---|---|---|
| 0~1 | Holding | UInt32 | 프리셋 L(쓰기) |
| 2 | Holding | UInt16 | 명령(1=시작, 2=정지, 3=리셋) |
| 3~10 | Holding | ASCII 16자 | BatchId(쓰기, TankOps가 생성) |
| 11 | Holding | UInt16 | 원천 탱크 번호(탱크 코드 순 1..n, 쓰기) |
| 100 | Input | UInt16 | 상태(0 대기, 1 적재 중, 2 완료, 3 비상정지, 4 오류) |
| 101~102 | Input | UInt32 | 누적 GOV L |
| 103 | Input | Int16, ×0.1 | 평균 온도 °C |
| 104 | Input | UInt16, ×0.1 | 밀도(15°C) kg/m³ |
| 105~112 | Input | ASCII 16자 | 완료된 BatchId(재연결 후 재조회용, BR-17) |

흐름: 프리셋·BatchId·탱크 번호 쓰기(0~11) → 명령 레지스터(2)에 1 → 상태 폴링(1초) → 상태 2 이고 완료 BatchId 가 일치하면 결과 반영. 같은 BatchId 결과는 다시 읽어도 원장에 한 번만 전기(`BATCH:{BatchId}`, BR-17). 인코딩은 `TankOps.Domain.Field.RegisterMap` 하나를 시뮬레이터와 어댑터가 함께 쓴다.

### 3.3 IF-12 계근 인디케이터 — TCP 스트림, ASCII, 행 끝 `CR LF`, 초당 5행

```
ST,GS,+0025260kg
US,GS,+0025180kg
```

| 필드 | 값 |
|---|---|
| 1 | `ST` 안정 / `US` 불안정 / `OL` 과부하 |
| 2 | `GS` 총중량 / `NT` 순중량 |
| 3 | 부호 + 7자리 정수 + 단위 |

확정 규칙: `ST` 행이 연속 3회 같은 값(BR-13). `OL`·형식 오류 행은 버리고 오류 카운터 증가.

## 4. 내부 API (`/api/v1`, OpenAPI → Scalar UI `/scalar`)

인증은 Identity 쿠키(웹 로그인 또는 `POST /auth/login`). 권한은 서비스 계층에서 다시 검사한다. 전체 목록과 스키마는 Scalar(`/scalar`)에서 본다. 주요 경로:

| 메서드·경로 | 설명 | 권한 |
|---|---|---|
| `POST /auth/login` · `GET /auth/me` | 데스크톱 단말 로그인(쿠키 발급, 잠금 정책 동일)·내 정보 | 익명 · 로그인 |
| `GET /orders?status=&ownerCode=&from=&to=` | 오더 검색 | Operator, OwnerViewer(자기 것) |
| `POST /orders/{orderNo}/allocations` · `/approve` | 탱크 배정 · 승인(BR-01, 02, 08) | Operator |
| `GET /inventory/balances` · `/owner-stocks` · `/statement` | 잔액·가용재고 · 수불부 | Operator, OwnerViewer |
| `POST /inventory/transfers` · `/adjustments` · `/ledger/{entryId}/correction` | 명의변경 · 조정 요청 · 정정 요청 | Operator |
| `GET /scale` | 계근대 현재값·안정값 | 로그인 |
| `POST /truck-tickets` | 입문 등록 | WeighClerk, Operator |
| `POST /truck-tickets/{ticketNo}/weigh` · `/manual-weigh` | 계근 확정(공차/만차, 안정값만) · 수기 계근 요청 | WeighClerk |
| `POST /truck-tickets/{ticketNo}/bay` · `/start` · `/verify` · `/invoice` · `/depart` | Bay·프리셋 · 적재 지시 · 대조 · 송장 · 출문 | WeighClerk, Operator |
| `GET /truck-tickets/{ticketNo}/waybill.pdf` | 송장 PDF | 로그인 |
| `GET /atg` · `POST /gaugings/manual` · `/gaugings/atg/{tankCode}` · `/gaugings/closing/{date}` · `POST /strapping-tables/{tankCode}` | ATG 현황 · 수기/ATG 계측 · 마감 일괄 계측 · 검정표 CSV | Operator |
| `POST /closing/{date}` · `GET /closing` | 일마감 실행 · 이력 | Operator, Supervisor |
| `POST /approvals/{id}/approve` · `/reject` | 2인 승인(요청자와 다른 사람) | Supervisor |
| `POST /settlements/calculate` · `/cross-check` · `/{no}/confirm` · `GET /settlements/{no}/pdf` | 월 정산 · SP 교차검증 · 확정 · 정산서 PDF | Accountant |
| `GET /outbox?status=` · `POST /outbox/{id}/resend` | 연계 관제 | Accountant, Admin |
| `POST /vessel-calls` · `/{callNo}/berth` · `/{callNo}/operations` · `POST /vessel-operations/{id}/gaugings` · `/finalize` | 선박 입항 · 접안 · 작업 · 전후 계측 · 확정(BR-19) | Operator |
| `GET /audit-logs?from=&to=` | 감사 로그 | Admin, Supervisor |
| `GET /reports/daily-inventory.xlsx` · `statement.xlsx` · `orders.xlsx` | Excel 내려받기 | 로그인 |

### 4.1 IF-13 파이프라인 배치 입고(생산관리 연계, P4) `POST /api/v1/integration/pipeline/batches`

인증은 IF-01 과 같다. 본문 `{ "batchId", "orderNo", "tankCode", "govL", "temperatureC", "density15", "endedAt" }`. 서버가 VCF 로 GSV 를 계산해 입고 원장에 전기하고(`PIPE:{batchId}` 멱등) ERP 입고 실적을 Outbox 에 남긴다.
