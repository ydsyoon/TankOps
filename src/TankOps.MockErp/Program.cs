using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// 가상 ERP: TankOps 가 보내는 실적(IF-02~04)을 받고(서명·멱등 검사, 장애 주입), TankOps 로 오더(IF-01)를 서명해서 보낸다.
// 비밀값은 설정으로만 받는다(기본값 없음): MockErp:InboundHmacSecret, MockErp:TankOpsApiKey, MockErp:TankOpsHmacSecret.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddHttpClient("tankops", (sp, c) =>
{
    var url = sp.GetRequiredService<IConfiguration>()["MockErp:TankOpsBaseUrl"];
    if (!string.IsNullOrWhiteSpace(url))
    {
        c.BaseAddress = new Uri(url);
    }
});

var app = builder.Build();
app.MapDefaultEndpoints();
app.UseDefaultFiles();
app.UseStaticFiles();

var config = app.Configuration.GetSection("MockErp");
var received = new ConcurrentDictionary<string, Received>();
var mode = new FailureSettings(config["FailureMode"] ?? "None", config.GetValue("TransientFailureRate", 0.0));

app.MapPost("/tankops/{type}", async (string type, HttpRequest request, ILogger<Program> logger) =>
{
    using var reader = new StreamReader(request.Body, Encoding.UTF8);
    var body = await reader.ReadToEndAsync().ConfigureAwait(false);
    var secret = config["InboundHmacSecret"];
    var ts = request.Headers["X-Timestamp"].ToString();
    var sig = request.Headers["X-Signature"].ToString();
    var key = request.Headers["Idempotency-Key"].ToString();

    if (string.IsNullOrWhiteSpace(secret) || !Verify(secret, ts, body, sig))
    {
        return Results.Problem("서명 검증 실패", statusCode: StatusCodes.Status401Unauthorized);
    }

    if (string.IsNullOrWhiteSpace(key))
    {
        return Results.Problem("Idempotency-Key 필요", statusCode: StatusCodes.Status400BadRequest);
    }

    if (received.TryGetValue(key, out var existing))
    {
        existing.Duplicates++;
        return Results.Ok(new { status = "duplicate", erpDocNo = existing.ErpDocNo });
    }

    lock (mode)
    {
        if (mode.Mode.Equals("Permanent", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Problem("가상 ERP: 마스터 코드 불일치(영구 오류 주입)", statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        if (mode.Mode.Equals("Transient", StringComparison.OrdinalIgnoreCase) || Random.Shared.NextDouble() < mode.TransientRate)
        {
            return Results.Problem("가상 ERP: 일시 장애(주입)", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    var doc = $"ERP-{type.ToUpperInvariant()[..Math.Min(4, type.Length)]}-{received.Count + 1:D6}";
    received[key] = new Received(key, type, DateTimeOffset.Now, body, doc);
    LogReceived(logger, type, key, doc);
    return Results.Ok(new { status = "accepted", erpDocNo = doc });
});

app.MapGet("/api/received", () => received.Values.OrderByDescending(r => r.At).Take(200));

app.MapPost("/api/failure-mode", (string modeName, double? rate) =>
{
    lock (mode)
    {
        mode.Mode = modeName;
        mode.TransientRate = Math.Clamp(rate ?? 0, 0, 1);
    }

    return Results.Ok(mode);
});
app.MapGet("/api/failure-mode", () => mode);

// TankOps 로 오더 보내기(IF-01): API 키 + HMAC 서명. 같은 erpOrderNo 재전송은 200(중복), 내용이 다르면 409.
app.MapPost("/api/push-order", async (JsonElement order, IHttpClientFactory factory) =>
{
    var apiKey = config["TankOpsApiKey"];
    var secret = config["TankOpsHmacSecret"];
    if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(config["TankOpsBaseUrl"]))
    {
        return Results.Problem("MockErp:TankOpsBaseUrl·TankOpsApiKey·TankOpsHmacSecret 설정이 필요합니다.", statusCode: 500);
    }

    var body = order.GetRawText();
    var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
    using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/integration/erp/orders")
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };
    request.Headers.Add("X-Api-Key", apiKey);
    request.Headers.Add("X-Timestamp", ts);
    request.Headers.Add("X-Signature", Sign(secret, ts, body));
    using var response = await factory.CreateClient("tankops").SendAsync(request).ConfigureAwait(false);
    return Results.Json(new { status = (int)response.StatusCode, body = await response.Content.ReadAsStringAsync().ConfigureAwait(false) });
});

await app.RunAsync().ConfigureAwait(false);

static string Sign(string secret, string ts, string body) =>
    Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{ts}.{body}")));

static bool Verify(string secret, string ts, string body, string signature)
{
    if (!long.TryParse(ts, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix)
        || Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - unix) > 300 || string.IsNullOrEmpty(signature))
    {
        return false;
    }

    return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(secret, ts, body)), Encoding.ASCII.GetBytes(signature.ToLowerInvariant()));
}

static void LogReceived(ILogger logger, string type, string key, string doc) =>
    logger.LogInformation("수신 {Type} {Key} → {Doc}", type, key, doc);

internal sealed class Received(string key, string type, DateTimeOffset at, string body, string erpDocNo)
{
    public string Key { get; } = key;
    public string Type { get; } = type;
    public DateTimeOffset At { get; } = at;
    public string Body { get; } = body;
    public string ErpDocNo { get; } = erpDocNo;
    public int Duplicates { get; set; }
}

internal sealed class FailureSettings(string mode, double transientRate)
{
    public string Mode { get; set; } = mode;
    public double TransientRate { get; set; } = transientRate;
}
