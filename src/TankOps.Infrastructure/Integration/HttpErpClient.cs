using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using TankOps.Application.Abstractions;
using TankOps.Application.Integration;

namespace TankOps.Infrastructure.Integration;

/// <summary>ERP 송신 설정(IF-02~04). BaseUrl·HmacSecret 이 없으면 송신하지 않고 일시 오류로 남긴다(재시도 대기).</summary>
public sealed class ErpOutboundOptions
{
    public Uri? BaseUrl { get; set; }

    public string? HmacSecret { get; set; }

    public bool IsConfigured => BaseUrl is not null && !string.IsNullOrWhiteSpace(HmacSecret);

    public static ErpOutboundOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection("Integration:ErpOutbound");
        var url = section["BaseUrl"];
        return new ErpOutboundOptions
        {
            BaseUrl = string.IsNullOrWhiteSpace(url) ? null : new Uri(url.EndsWith('/') ? url : url + "/"),
            HmacSecret = section["HmacSecret"],
        };
    }
}

/// <summary>
/// HTTP ERP 클라이언트. 요청마다 Idempotency-Key(메시지 ID)·X-Timestamp·X-Signature(HMAC-SHA256 "{ts}.{body}")를 붙인다.
/// 2xx·409(이미 처리됨) = 성공, 408·429·5xx·네트워크 = 일시 오류(재시도), 그 밖의 4xx = 영구 오류(DeadLetter).
/// 재시도·타임아웃 정책은 호스트가 HttpClient 에 표준 Resilience 핸들러로 붙인다.
/// </summary>
internal sealed class HttpErpClient(HttpClient http, ErpOutboundOptions options, TimeProvider time) : IErpClient
{
    public async Task<ErpSendResult> SendAsync(string messageType, Guid messageId, string payloadJson, CancellationToken ct = default)
    {
        if (!options.IsConfigured)
        {
            return new ErpSendResult(ErpSendOutcome.Transient, "ERP 송신 설정(Integration:ErpOutbound)이 없습니다.");
        }

        var timestamp = time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(options.BaseUrl!, $"tankops/{messageType.ToLowerInvariant()}"))
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", messageId.ToString());
        request.Headers.Add("X-Timestamp", timestamp);
        request.Headers.Add("X-Signature", ErpInboundService.Sign(options.HmacSecret!, timestamp, payloadJson));

        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        var code = (int)response.StatusCode;
        if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.Conflict)
        {
            return new ErpSendResult(ErpSendOutcome.Success);
        }

        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var error = $"HTTP {code}: {(body.Length > 300 ? body[..300] : body)}";
        return code is 408 or 429 || code >= 500
            ? new ErpSendResult(ErpSendOutcome.Transient, error)
            : new ErpSendResult(ErpSendOutcome.Permanent, error);
    }
}
