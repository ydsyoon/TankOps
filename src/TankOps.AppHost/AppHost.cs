// 로컬 개발 오케스트레이션: SQL Server 2025 컨테이너 + Web + Worker + 현장 시뮬레이터 + 가상 ERP (설계서 §3.4).
// 비밀값은 기본값 없이 Aspire 파라미터(User Secrets 또는 대시보드 입력)로 받는다.
var builder = DistributedApplication.CreateBuilder(args);

var sqlPassword = builder.AddParameter("sql-password", secret: true);
var seedPassword = builder.AddParameter("seed-user-password", secret: true);
var erpApiKey = builder.AddParameter("erp-api-key", secret: true);           // ERP → TankOps API 키
var erpInboundHmac = builder.AddParameter("erp-inbound-hmac", secret: true); // ERP → TankOps 서명 키
var erpOutboundHmac = builder.AddParameter("erp-outbound-hmac", secret: true); // TankOps → ERP 서명 키

var sql = builder.AddSqlServer("sql", password: sqlPassword)
    .WithImageTag("2025-CU11-ubuntu-24.04") // 패키지 기본값(2022-latest) 대신 운영과 같은 2025 고정
    .WithDataVolume("tankops-sql-data")
    .WithLifetime(ContainerLifetime.Persistent);

var db = sql.AddDatabase("tankops", databaseName: "TankOps");

var web = builder.AddDotnetProject("web", "../TankOps.Web/TankOps.Web.csproj")
    .WithReference(db)
    .WaitFor(db)
    .WithEnvironment("Database__MigrateOnStartup", "true")
    .WithEnvironment("Seed__Enabled", "true")
    .WithEnvironment("Seed__UserPassword", seedPassword)
    .WithEnvironment("Integration__ErpInbound__ApiKey", erpApiKey)
    .WithEnvironment("Integration__ErpInbound__HmacSecret", erpInboundHmac)
    .WithExternalHttpEndpoints();

// 현장 시뮬레이터: ATG/Bay(Modbus TCP 5020/5021), 계근 인디케이터(TCP 5030). 시작 시 DB 장부로 탱크 값을 맞춘다.
var fieldSim = builder.AddDotnetProject("fieldsim", "../TankOps.FieldSim/TankOps.FieldSim.csproj")
    .WithReference(db)
    .WaitFor(web)
    .WithEndpoint(port: 5020, targetPort: 5020, scheme: "tcp", name: "atg", isProxied: false)
    .WithEndpoint(port: 5021, targetPort: 5021, scheme: "tcp", name: "bay", isProxied: false)
    .WithEndpoint(port: 5030, targetPort: 5030, scheme: "tcp", name: "scale", isProxied: false);

var mockErp = builder.AddDotnetProject("mockerp", "../TankOps.MockErp/TankOps.MockErp.csproj")
    .WithEnvironment("MockErp__InboundHmacSecret", erpOutboundHmac)
    .WithEnvironment("MockErp__TankOpsBaseUrl", web.GetEndpoint("http"))
    .WithEnvironment("MockErp__TankOpsApiKey", erpApiKey)
    .WithEnvironment("MockErp__TankOpsHmacSecret", erpInboundHmac);

builder.AddDotnetProject("worker", "../TankOps.Worker/TankOps.Worker.csproj")
    .WithReference(db)
    .WaitFor(web) // 스키마 마이그레이션은 Web 이 담당
    .WaitFor(fieldSim)
    .WithEnvironment("Field__Enabled", "true")
    .WithEnvironment("Field__Host", "localhost")
    .WithEnvironment("Integration__ErpOutbound__BaseUrl", mockErp.GetEndpoint("http"))
    .WithEnvironment("Integration__ErpOutbound__HmacSecret", erpOutboundHmac);

await builder.Build().RunAsync().ConfigureAwait(false);
