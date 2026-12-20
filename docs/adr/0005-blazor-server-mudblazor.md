# ADR-0005 Blazor Web App(Interactive Server) + MudBlazor

- 상태: 승인 (2026-12-20)

## 배경
사내 업무 화면(그리드·폼·승인)이 대부분이고 사용자는 터미널 내부 인원이다. 서버·화면을 C#/.NET 한 언어로 유지하는 것이 유지보수 인력 측면에서 유리하다.

## 결정
- ASP.NET Core 11 Blazor Web App, 렌더 모드 Interactive Server(서버에서 C#으로 화면 로직 처리, SignalR 연결).
- UI 컴포넌트: MudBlazor 9.16(데이터 그리드·다이얼로그·폼 검증). net11.0 TFM 제공 확인.
- 출하 현황판은 서버 푸시(Blazor 회로)로 실시간 갱신.
- 외부 클라이언트(WPF 단말, ERP)는 같은 앱의 Minimal API를 사용.

## 대안
- React SPA + API: 화면 표현력은 좋지만 프론트·백엔드 언어가 갈라져 소규모 팀 유지보수 부담.
- Razor Pages/MVC: 실시간 현황판·복잡한 폼 상호작용 구현이 번거롭다.
- Microsoft Fluent UI Blazor 5.1: 후보였으나 업무용 데이터 그리드 기능과 국내 사용 사례에서 MudBlazor 우선.

## 결과
- (+) 화면부터 DB까지 C# 하나, 도메인 검증 코드를 화면에서 재사용
- (−) 서버 연결 유지 필요(사내망 전제), 동시 사용자 수가 매우 많아지면 Interactive WebAssembly 전환 검토
