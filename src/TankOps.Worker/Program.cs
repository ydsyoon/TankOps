using Quartz;
using TankOps.Application;
using TankOps.Application.Abstractions;
using TankOps.Infrastructure;
using TankOps.Worker;
using TankOps.Worker.Field;
using TankOps.Worker.Jobs;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddTankOpsInfrastructure();
builder.Services.AddTankOpsApplication(builder.Configuration.GetSection("Operations").Get<OperationsOptions>());
builder.Services.AddTankOpsErpClient(builder.Configuration);
builder.Services.AddSingleton<ICurrentUser, SystemUser>();

// 현장 어댑터(IF-10~12): Field:Enabled=true 일 때만
var field = builder.Configuration.GetSection("Field");
builder.Services.Configure<FieldOptions>(field);
if (field.GetValue("Enabled", false))
{
    builder.Services.AddHostedService<AtgPoller>();
    builder.Services.AddHostedService<BayDispatcher>();
    builder.Services.AddHostedService<WeighbridgeReader>();
}

var seoul = TimeZoneInfo.FindSystemTimeZoneById("Asia/Seoul");
var verifyCron = builder.Configuration["Jobs:LedgerVerification:Cron"] ?? "0 0/30 * * * ?"; // 30분마다
var outboxCron = builder.Configuration["Jobs:OutboxDispatch:Cron"] ?? "0/5 * * * * ?";      // 5초마다
var closingCron = builder.Configuration["Jobs:ClosingGaugeCapture:Cron"] ?? "0 5 0 * * ?";  // 매일 00:05

builder.Services.AddQuartz(q =>
{
    q.ScheduleJob<LedgerVerificationJob>(
        trigger => trigger.WithIdentity("ledger-verification-trigger").WithCronSchedule(verifyCron, c => c.InTimeZone(seoul)).StartNow(),
        job => job.WithIdentity(LedgerVerificationJob.Key));
    q.ScheduleJob<OutboxDispatchJob>(
        trigger => trigger.WithIdentity("outbox-dispatch-trigger").WithCronSchedule(outboxCron, c => c.InTimeZone(seoul)),
        job => job.WithIdentity(OutboxDispatchJob.Key));
    q.ScheduleJob<ClosingGaugeCaptureJob>(
        trigger => trigger.WithIdentity("closing-gauge-capture-trigger").WithCronSchedule(closingCron, c => c.InTimeZone(seoul)),
        job => job.WithIdentity(ClosingGaugeCaptureJob.Key));
});
builder.Services.AddQuartzHostedService(o => o.WaitForJobsToComplete = true);

await builder.Build().RunAsync().ConfigureAwait(false);
