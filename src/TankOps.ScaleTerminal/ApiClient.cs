using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using TankOps.Domain.Trucking;

namespace TankOps.ScaleTerminal;

public sealed record ScaleView(string ScaleId, decimal? StableKg, DateTimeOffset? StableAt, decimal LastKg, DateTimeOffset LastAt, long ErrorCount, bool IsFresh);

public sealed record TicketView(
    string TicketNo, string OrderNo, string OwnerCode, string ProductCode, string VehiclePlate, string DriverName, TicketStatus Status,
    decimal? TareKg, string? BayCode, decimal? PresetL15, decimal? LoadedL15, decimal? GrossKg, decimal? DiffPct, string? HoldReason, string? WaybillNo)
{
    public string StatusText => Status switch
    {
        TicketStatus.Arrived => "입문(공차 계근 대기)",
        TicketStatus.TareWeighed => "공차 완료",
        TicketStatus.BayAssigned => "Bay 지정",
        TicketStatus.Loading => "적재 중",
        TicketStatus.Loaded => "적재 완료(만차 계근 대기)",
        TicketStatus.GrossWeighed => "만차 완료(대조 대기)",
        TicketStatus.Verified => "대조 완료",
        TicketStatus.Held => "보류(책임자 승인 대기)",
        TicketStatus.Invoiced => "송장 발행",
        TicketStatus.Departed => "출문",
        TicketStatus.Cancelled => "취소",
        _ => Status.ToString(),
    };
}

/// <summary>TankOps Web API 클라이언트. 로그인하면 Identity 쿠키를 받아 이후 요청에 쓴다(비밀번호는 저장하지 않는다).</summary>
public sealed class ApiClient : IDisposable
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;
    private readonly HttpClient _http;

    public ApiClient(Uri baseAddress)
    {
        var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true };
        _http = new HttpClient(handler) { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(10) };
    }

    public async Task LoginAsync(string userName, string password)
    {
        using var response = await _http.PostAsJsonAsync("api/v1/auth/login", new { userName, password }, Json).ConfigureAwait(false);
        await EnsureAsync(response).ConfigureAwait(false);
    }

    public async Task<ScaleView?> GetScaleAsync() =>
        await GetAsync<ScaleView>("api/v1/scale").ConfigureAwait(false);

    public async Task<IReadOnlyList<TicketView>> GetOpenTicketsAsync() =>
        await GetAsync<List<TicketView>>("api/v1/truck-tickets/?openOnly=true").ConfigureAwait(false) ?? [];

    public Task WeighAsync(string ticketNo) => PostAsync($"api/v1/truck-tickets/{Uri.EscapeDataString(ticketNo)}/weigh");

    public Task VerifyAsync(string ticketNo) => PostAsync($"api/v1/truck-tickets/{Uri.EscapeDataString(ticketNo)}/verify");

    public Task InvoiceAsync(string ticketNo) => PostAsync($"api/v1/truck-tickets/{Uri.EscapeDataString(ticketNo)}/invoice");

    public Task DepartAsync(string ticketNo) => PostAsync($"api/v1/truck-tickets/{Uri.EscapeDataString(ticketNo)}/depart");

    public async Task<byte[]> GetWaybillPdfAsync(string ticketNo)
    {
        using var response = await _http.GetAsync(new Uri($"api/v1/truck-tickets/{Uri.EscapeDataString(ticketNo)}/waybill.pdf", UriKind.Relative)).ConfigureAwait(false);
        await EnsureAsync(response).ConfigureAwait(false);
        return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
    }

    public void Dispose() => _http.Dispose();

    private async Task<T?> GetAsync<T>(string url)
    {
        using var response = await _http.GetAsync(new Uri(url, UriKind.Relative)).ConfigureAwait(false);
        await EnsureAsync(response).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<T>(Json).ConfigureAwait(false);
    }

    private async Task PostAsync(string url)
    {
        using var response = await _http.PostAsync(new Uri(url, UriKind.Relative), null).ConfigureAwait(false);
        await EnsureAsync(response).ConfigureAwait(false);
    }

    /// <summary>실패 응답의 ProblemDetails(detail/title)를 사용자에게 그대로 보여 준다(예: BR-13 안정값 없음).</summary>
    private static async Task EnsureAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        string? message = null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            message = doc.RootElement.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString()
                : doc.RootElement.TryGetProperty("title", out var t) ? t.GetString() : null;
        }
        catch (JsonException)
        {
        }

        throw new ApiException(response.StatusCode == HttpStatusCode.Unauthorized && message is null
            ? "로그인이 필요합니다."
            : message ?? $"HTTP {(int)response.StatusCode}");
    }
}

public sealed class ApiException(string message) : Exception(message);
