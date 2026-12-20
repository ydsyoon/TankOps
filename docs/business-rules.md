# 업무 규칙 카탈로그 (Business Rules)

> 재고·주문·출하·정산 규칙을 ID로 관리한다. 구현 시 **각 규칙은 Domain(또는 Application)의 한 곳에서만 검사**하고, 테스트 이름에 BR ID를 넣는다(예: `BR01_출고오더_승인시_가용재고_초과면_거절`).
> "테스트" 열은 해당 규칙을 검증하는 테스트(클래스.메서드)다. `TraceabilityTests`가 소스에서 검사하는 BR 코드마다 테스트 이름에 `BRxx_`가 있는지 CI에서 확인한다. "미구현"은 아직 구현 단계(P2~P4)에 들어가지 않은 규칙이다.
> 수치(허용오차·정치시간 등)는 가정값이며 `appsettings`·기준정보 테이블에서 바꿀 수 있다.

## 1. 오더·재고

| ID | 규칙 | 위반 시 | 검사 위치 | 테스트 |
|---|---|---|---|---|
| BR-01 | 출고 오더 승인 시 요청 수량 ≤ 화주 가용재고. 가용재고 = 장부재고(해당 제품, 전 탱크) − 미소진 예약 − 보류수량 | 승인 거절(부족 수량 표시) | `Order.Approve` | `InventoryRulesTests.BR01_가용재고는_장부에서_예약을_뺀_값`<br>`InventoryRulesTests.BR01_예약분_출고는_예약을_소진하고_장부를_줄인다`<br>`InventoryRulesTests.BR01_예약을_넘는_출고분은_남의_예약을_침범할_수_없다` 외 3건 |
| BR-01b | 승인과 동시에 예약(Reservation)을 만들고, 동시 승인 경합은 잔액 `rowversion` 충돌로 막는다 | 재시도 후 실패 시 "다른 사용자가 먼저 처리" 안내 | Application + DB | `InventoryFlowTests.BR01b_동시_출고승인_경합에서도_과예약이_생기지_않는다` |
| BR-02 | 오더 제품 = 배정 탱크 제품 (혼유 금지). 빈 탱크(재고 0, Idle)는 제품 변경 후 사용 가능 | 배정 거절 | `Tank.AssignFor` | `TankRulesTests.BR02_다른제품이_있는_탱크에는_배정할_수_없다`<br>`TankRulesTests.BR02_재고0인_빈탱크는_제품을_바꿔_배정할_수_있다` |
| BR-02b | 한 탱크에서 입고와 출고를 동시에 진행할 수 없다. 입고 완료 후 정치 시간(기본 2시간) 동안 출고 금지 | 작업 시작 거절 | `Tank.StartOperation` | `TankRulesTests.BR02b_입고중인_탱크에서는_출고를_시작할_수_없다`<br>`TankRulesTests.BR02b_입고완료후_정치시간_동안은_출고불가_이후_허용`<br>`TankRulesTests.BR02b_정비중_탱크는_작업할_수_없다` |
| BR-03 | 입고 예정량 + 현재 GSV 환산 체적 ≤ 탱크 안전 상한(용량 × 안전율, 기본 95%) | 입고 승인 거절 또는 분할 배정 요구 | `Tank.CanReceive` | `TankRulesTests.BR03_안전상한을_넘는_입고배정은_거절`<br>`TankRulesTests.BR03_안전상한과_정확히_같으면_허용`<br>`InventoryFlowTests.BR03_안전상한을_넘는_입고배정은_DB_재고를_기준으로_거절된다` |
| BR-07 | 마감된 운영일자의 거래는 수정·삭제할 수 없다. 정정은 역분개 + 재전기로만, 2인 승인 필요 | 저장 거절 | Domain + DB 트리거 | `InventoryRulesTests.BR07_마감된_일자에는_전기할_수_없다`<br>`InventoryRulesTests.BR07_정정은_반대부호_역분개로_만들어진다`<br>`InventoryRulesTests.BR07_마감은_순서대로만_가능하다` 외 3건 |
| BR-08 | 보세 재고는 통관 완료 수량을 넘어 반출할 수 없다 | 출고 승인 거절 | `Order.Approve` | `OrderRulesTests.BR08_보세제품_출고는_통관수량을_넘으면_승인거절`<br>`OrderRulesTests.BR08_보세제품_출고는_통관수량_이내면_승인` |
| BR-09 | 오더 취소·완료 시 남은 예약은 즉시 해제한다. 예약 합계가 오더 잔량을 넘을 수 없다 | 불변식 위반 예외 | `Order` | `OrderRulesTests.BR09_예약수량은_오더잔량을_넘을_수_없다`<br>`OrderRulesTests.BR09_예약_해제는_남은수량을_돌려주고_다시_해제해도_0`<br>`OrderRulesTests.BR09_예약소진은_잔량까지만_하고_전부_소진되면_Consumed` 외 1건 |
| BR-10 | 오더 유효기간이 지나면 신규 작업(입문)을 받지 않는다. 진행 중 작업은 완료 허용 | 입문 거절 | `TruckTicket.Arrive` | `OrderRulesTests.BR10_유효기간_밖에서는_작업을_시작할_수_없다` |

## 2. 탱크로리 출하

| ID | 규칙 | 위반 시 | 검사 위치 | 테스트 |
|---|---|---|---|---|
| BR-04 | 프리셋 수량 = min(오더 잔량, 차량 최대 적재 중량 − 공차 중량을 체적 환산한 값, 탱크 구획 용량 합) | — (계산 규칙) | `PresetCalculator` | `TruckRulesTests.BR04_프리셋은_오더잔량_중량한도_구획용량_중_최소값`<br>`TruckRulesTests.BR04_공차가_최대총중량_이상이면_프리셋을_계산하지_않는다` |
| BR-05 | (만차 − 공차) 계근 순중량과 미터 기준 공기중 질량의 차이율이 허용치(기본 ±0.30%)를 넘으면 출하 보류 | `Held`, Supervisor 승인 전 송장 발행 불가 | `TruckTicket.Verify` | `TruckRulesTests.BR05_계근_미터_차이가_허용치_이내면_확정된다`<br>`TruckRulesTests.BR05_허용치를_넘으면_보류되고_송장을_발행할_수_없다`<br>`OperationsFlowTests.BR05_탱크로리_출하_전과정이_원장_ERP_Outbox_송장까지_반영된다` |
| BR-11 | 입문 시 차량 등록·검사 유효기간, 기사 자격, 오더 상태(Approved/InProgress), 차량-오더 화주 허용 관계를 확인 | 입문 거절(사유 코드) | `TruckTicket.Arrive` | `TruckRulesTests.BR11_검사기간이_지난_차량은_입문할_수_없다`<br>`TruckRulesTests.BR11_자격이_만료된_기사는_입문할_수_없다`<br>`TruckRulesTests.BR11_화주가_허용하지_않은_차량은_입문할_수_없다`<br>`TruckRulesTests.BR11_승인되지_않은_오더로는_입문할_수_없다` |
| BR-12 | 출하표 취소는 `Loading` 이전까지만. 이후는 배치 결과를 반영한 뒤 정정 절차 | 취소 거절 | `TruckTicket.Cancel` | `TruckRulesTests.BR12_적재가_시작된_출하표는_취소할_수_없다`<br>`TruckRulesTests.BR12_적재_전에는_취소할_수_있다` |
| BR-13 | 계근값은 인디케이터 안정 신호가 연속 N회(기본 3회) 같은 값일 때만 확정. 수기 입력은 사유와 Supervisor 승인 필요 | 확정 거절 | `WeighbridgeReader`, Domain | `TruckRulesTests.BR13_수기_계근은_사유와_다른사람의_승인이_필요하다`<br>`TruckRulesTests.BR13_안정값은_연속_3회_같은_ST_행에서만_확정된다`<br>`TruckRulesTests.BR13_불안정_행이나_값_변화는_카운트를_초기화한다`<br>`TruckRulesTests.BR13_과부하와_형식오류_행은_버리고_오류를_센다` |
| BR-17 | 같은 BatchId의 배치 결과는 한 번만 전기한다(통신 재연결 후 재조회 포함) | 중복 무시(멱등) | Application + 유니크 키 | `InventoryFlowTests.BR17_같은_실적을_다시_확정해도_한번만_전기된다` |

## 3. 계측·환산

| ID | 규칙 | 위반 시 | 검사 위치 | 테스트 |
|---|---|---|---|---|
| BR-06 | 단위·자리수·반올림은 [설계서 §6.2](DESIGN.md#62-반올림자리수-규칙-br-06) 표를 따르고, 반올림은 계산 마지막 단계에서 한 번만 | — | `RoundingPolicy` | `InventoryRulesTests.BR06_원장_수량은_정수리터만_허용한다`<br>`InventoryRulesTests.BR06_반올림정책_수량은_사사오입_금액은_절사` |
| BR-15 | 스트래핑 테이블 범위 밖 액위, 제품군 적용 범위 밖 밀도·온도는 환산하지 않는다 | 계측 거절(사유 표시) | `StrappingTable`, `VcfCalculator` | `GaugingRulesTests.BR15_제품군_적용범위_밖_밀도는_환산하지_않는다`<br>`GaugingRulesTests.BR15_환산범위_밖_온도는_환산하지_않는다`<br>`GaugingRulesTests.BR15_검정표_범위밖_액위는_환산하지_않는다` |
| BR-18 | ATG 값이 설정 시간(기본 60초) 동안 갱신되지 않거나 값이 동결되면 `Stale`로 표시하고 마감 계측값으로 쓸 수 없다 | 마감 진행 차단 | `AtgPoller`, `DailyClose` | `VesselClosingRulesTests.BR18_갱신카운터가_동결되면_Stale_이다`<br>`VesselClosingRulesTests.BR18_읽기가_끊기거나_센서오류면_Stale_이고_정상갱신이면_사용가능하다`<br>`OperationsFlowTests.BR18_ATG_값이_멈추면_마감계측으로_쓰지_않는다` |
| BR-19 | 선박 입출하 수량 = 작업 후 계측 GSV − 작업 전 계측 GSV(해당 탱크들 합). 선적 서류 수량과의 차이율을 기록하고 허용치 초과 시 클레임 대상 표시 | 경고 표시 | `VesselOperation.Finalize` | `VesselClosingRulesTests.BR19_입고수량은_작업후_계측에서_작업전_계측을_뺀_값이다`<br>`VesselClosingRulesTests.BR19_서류수량과_차이가_허용치를_넘으면_클레임_대상으로_표시한다`<br>`VesselClosingRulesTests.BR19_전후_차이가_작업방향과_반대면_확정할_수_없다` |

## 4. 마감·정산

| ID | 규칙 | 위반 시 | 검사 위치 | 테스트 |
|---|---|---|---|---|
| BR-14 | 일마감 시 탱크별 실물 GSV − 장부 합계 차이율 ≤ 허용치(기본 ±0.20%)이면 화주별 장부 비율로 GainLoss 배분, 끝수는 최대 보유 화주에 귀속 | 초과 시 마감 보류 + Supervisor 승인 | `DailyClose` | `VesselClosingRulesTests.BR14_손실은_화주_장부비율로_배분하고_끝수는_최대보유_화주에_귀속한다`<br>`VesselClosingRulesTests.BR14_보유량이_같으면_화주ID가_작은쪽이_끝수를_받는다`<br>`VesselClosingRulesTests.BR14_허용치_이내면_마감할_수_있다`<br>`VesselClosingRulesTests.BR14_허용치를_넘으면_보류되고_승인_전에는_마감할_수_없다` 외 3건 |
| BR-14b | 마감 전 원장 합계 = 잔액 테이블 검산이 일치해야 한다 | 마감 차단 | SP `usp_Ledger_Verify` | `InventoryFlowTests.BR14b_입고부터_출고까지_원장과_잔액이_일치하고_검산이_통과한다`<br>(마감 시 `ClosingService`가 같은 SP로 검산) |
| BR-16 | 2인 승인 대상(허용오차 초과 출하, 마감 후 정정, 재고 조정)은 요청자 ≠ 승인자 | 승인 거절 | `Approval` | `InventoryRulesTests.BR16_정정과_재고조정은_요청자와_승인자가_달라야_한다` |
| BR-20 | 보관료 = Σ(일별 마감 잔액 kL × 월 단가 ÷ 해당 월 일수). 월 합계가 계약 최소 보관료보다 작으면 최소 보관료 | — (계산 규칙) | `StorageFeeCalculator`, SP | `SettlementRulesTests.BR20_보관료는_일별_마감잔액_kL에_월단가를_곱하고_월일수로_나눈다`<br>`SettlementRulesTests.BR20_월_보관료가_최소보관료보다_작으면_차액을_최소보관료_라인으로_보탠다`<br>`OperationsFlowTests.BR20_BR21_정산_C샵_계산과_저장프로시저_결과가_같고_BR22_확정후_재계산은_정정정산서다` |
| BR-21 | 금액은 라인별로 원 미만 절사, 부가세 10%도 원 미만 절사. 합계는 절사된 라인의 합 | — | `Money`, `RoundingPolicy` | `SettlementRulesTests.BR21_라인금액과_부가세는_원미만_절사한다`<br>`SettlementRulesTests.BR21_합계는_절사된_라인의_합이다`<br>`OperationsFlowTests.BR20_BR21_정산_C샵_계산과_저장프로시저_결과가_같고_BR22_확정후_재계산은_정정정산서다` |
| BR-22 | 확정된 정산서는 수정할 수 없고 정정 정산서(음수 라인 포함)로만 조정 | 저장 거절 | `Settlement` | `SettlementRulesTests.BR22_확정된_정산서는_수정할_수_없다`<br>`SettlementRulesTests.BR22_정정정산서는_원정산서_라인을_음수로_되돌리고_새_라인을_더한다`<br>`SettlementRulesTests.BR22_확정되지_않은_정산서는_정정대상이_아니다`<br>`OperationsFlowTests.BR20_BR21_정산_C샵_계산과_저장프로시저_결과가_같고_BR22_확정후_재계산은_정정정산서다` |

## 5. 가정(단순화) 목록
- 부유식 지붕 보정, 탱크 강판 온도 보정(CTSh)은 생략하고 확장 지점만 둔다.
- 환산 기준은 15°C 하나만 사용한다(60°F 기준 미지원).
- 통관 수량은 ERP 수신 또는 수기 입력으로만 들어온다.
- 손실/이득 허용치는 제품별 1개 값(계절별 차등 없음).
