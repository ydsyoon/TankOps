# ADR-0007 ERP 송신은 Outbox + 멱등 키

- 상태: 승인 (2026-12-20)

## 배경
출하 확정 후 ERP 호출이 실패하면 "재고는 줄었는데 ERP엔 없는" 불일치가 생긴다. 반대로 재시도 때문에 ERP에 같은 실적이 두 번 들어가면 안 된다.

## 결정
- 업무 트랜잭션 안에서 `itf.OutboxMessage`를 함께 INSERT.
- 워커가 `UPDLOCK, READPAST`로 집어 송신, `Idempotency-Key` 헤더로 ERP 측 중복 제거.
- 재시도는 Microsoft.Extensions.Http.Resilience 지수 백오프, 한도 초과·4xx는 DeadLetter → 화면에서 재전송.
- 메시지 메타 정보는 SQL Server 2025 `json` 컬럼에 보관.

## 대안
- 업무 처리 후 바로 HTTP 호출: 실패 시 불일치.
- 메시지 브로커(RabbitMQ·Kafka) 도입: 이 규모에서는 운영 부담만 늘고, 브로커 발행과 DB 커밋을 묶는 문제는 여전히 Outbox가 필요.

## 결과
- (+) 손실 0·중복 0을 장애 주입 테스트로 증명 가능
- (−) 송신 지연(최대 폴링 주기 5초) 허용
