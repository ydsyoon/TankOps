using TankOps.FieldSim;

// 현장 시뮬레이터: ATG·Bay 제어기(Modbus TCP), 계근 인디케이터(TCP 스트림), 조작용 HTTP API·화면.
// 실제 현장 장비 없이 TankOps 현장 어댑터(Worker)를 끝까지 시험하기 위한 도구다.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.Configure<FieldSimOptions>(builder.Configuration.GetSection("FieldSim"));
builder.Services.AddSingleton<SimState>();
builder.Services.AddSingleton<TankLoader>();
builder.Services.AddHostedService<ModbusHost>();
builder.Services.AddHostedService<ScaleServer>();

var app = builder.Build();
app.MapDefaultEndpoints();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/state", (SimState s) =>
{
    lock (s.Sync)
    {
        return Results.Ok(new
        {
            source = s.Source,
            scaleKg = s.ScaleTargetKg,
            tanks = s.Tanks.Select(t => new { t.No, t.Code, gsvL = t.GsvL, t.TemperatureC, levelMm = t.LevelMm, t.WaterMm, t.Frozen, t.SensorError, t.Counter }),
            bays = s.Bays.Select(b => new { b.UnitId, b.State, b.ActiveBatchId, b.CompletedBatchId, b.TankNo, b.PresetGsvL, b.DeliveredGsvL, b.GovL, b.LastMassKg }),
        });
    }
});

// 계근대: 차량 올리기(목표 중량) — 몇 행 흔들린 뒤 안정
app.MapPost("/api/scale", (decimal kg, SimState s) =>
{
    lock (s.Sync)
    {
        s.ScaleTargetKg = Math.Max(0, Math.Round(kg, 0));
        s.ScaleSettleTicks = 6;
    }

    return Results.NoContent();
});

// 만차 차량: 공차 + 해당 Bay 마지막 적재 질량 + 계근 오차(±noise kg)
app.MapPost("/api/scale/loaded", (byte bay, decimal tareKg, int? noiseKg, SimState s) =>
{
    lock (s.Sync)
    {
        var b = s.Bays.FirstOrDefault(x => x.UnitId == bay);
        if (b is null)
        {
            return Results.NotFound();
        }

        var noise = noiseKg ?? 20;
        s.ScaleTargetKg = Math.Round(tareKg + b.LastMassKg + Random.Shared.Next(-noise, noise + 1), 0);
        s.ScaleSettleTicks = 6;
        return Results.Ok(new { kg = s.ScaleTargetKg });
    }
});

// ATG 장애 주입(BR-18): 카운터 동결 / 센서 오류
app.MapPost("/api/tanks/{no:int}/freeze", (int no, bool on, SimState s) => Mutate(s, no, t => t.Frozen = on));
app.MapPost("/api/tanks/{no:int}/sensor-error", (int no, bool on, SimState s) => Mutate(s, no, t => t.SensorError = on));
app.MapPost("/api/tanks/{no:int}/water", (int no, int mm, SimState s) => Mutate(s, no, t => t.WaterMm = Math.Max(0, mm)));

// 선박·파이프라인 펌핑 모사: 탱크 GSV 증감(L15)
app.MapPost("/api/tanks/{no:int}/pump", (int no, decimal l15, SimState s) => Mutate(s, no, t => t.GsvL = Math.Max(0, t.GsvL + l15)));

// 누유 모사(일마감 허용치 초과 시연): GSV 를 % 만큼 줄인다
app.MapPost("/api/tanks/{no:int}/leak", (int no, decimal pct, SimState s) => Mutate(s, no, t => t.GsvL = Math.Round(t.GsvL * (1 - pct / 100m), 0)));

// Bay 비상정지·리셋은 Worker 가 명령 레지스터로 하지만, 현장 버튼처럼 바로 바꿀 수도 있다.
app.MapPost("/api/bays/{unit:int}/estop", (int unit, SimState s) =>
{
    lock (s.Sync)
    {
        var b = s.Bays.FirstOrDefault(x => x.UnitId == unit);
        if (b is not null && b.State == 1)
        {
            b.State = 3;
        }
    }

    return Results.NoContent();
});

// DB 장부로 다시 맞춤
app.MapPost("/api/resync", async (TankLoader loader, CancellationToken ct) =>
{
    await loader.LoadAsync(ct).ConfigureAwait(false);
    return Results.NoContent();
});

await app.RunAsync().ConfigureAwait(false);

static IResult Mutate(SimState s, int no, Action<SimTank> change)
{
    lock (s.Sync)
    {
        var tank = s.Tanks.FirstOrDefault(t => t.No == no);
        if (tank is null)
        {
            return Results.NotFound();
        }

        change(tank);
    }

    return Results.NoContent();
}
