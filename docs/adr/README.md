# ADR (Architecture Decision Records)

| 번호 | 제목 | 상태 |
|---|---|---|
| [0001](0001-modular-monolith.md) | 모듈러 모놀리스 채택 | 승인 |
| [0002](0002-dotnet-11.md) | .NET 11(최신 STS) 채택과 LTS 전환 계획 | 승인 |
| [0003](0003-sqlserver-efcore-dapper.md) | SQL Server 2025 + EF Core(쓰기) / Dapper·SP(집계) | 승인 |
| [0004](0004-append-only-ledger.md) | 추가 전용 재고 원장 + 잔액 테이블 | 승인 |
| [0005](0005-blazor-server-mudblazor.md) | Blazor Web App(Interactive Server) + MudBlazor | 승인 |
| [0006](0006-vcf-calculation.md) | VCF는 double로 계산하고 반올림 후 decimal 보관 | 승인 |
| [0007](0007-outbox-erp.md) | ERP 송신은 Outbox + 멱등 키 | 승인 |

형식: 배경 → 결정 → 대안 → 결과(장단점). 결정을 바꿀 때는 기존 ADR을 고치지 않고 새 ADR로 "대체"한다.
