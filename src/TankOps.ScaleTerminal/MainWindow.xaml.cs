using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TankOps.Domain.Trucking;

namespace TankOps.ScaleTerminal;

/// <summary>
/// 계근실 단말: 계근대 실시간 값(1초), 진행 중 출하표(3초)를 보여 주고 계근·대조·송장·출문을 실행한다.
/// 업무 규칙은 모두 서버가 판단하고(안정값, 허용치, 2인 원칙), 단말은 결과·거절 사유를 그대로 보여 준다.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "창 수명과 같으며 Closed 이벤트에서 해제한다.")]
public partial class MainWindow : Window
{
    private static readonly Brush Stable = new SolidColorBrush(Color.FromRgb(0x1F, 0x8A, 0x4C));
    private static readonly Brush Unstable = new SolidColorBrush(Color.FromRgb(0xC2, 0x7C, 0x0E));
    private static readonly Brush Offline = new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E));
    private readonly DispatcherTimer _scaleTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _ticketTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private ApiClient? _api;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        _scaleTimer.Tick += async (_, _) => await RefreshScaleAsync();
        _ticketTimer.Tick += async (_, _) => await RefreshTicketsAsync();
    }

    private TicketView? Selected => TicketGrid.SelectedItem as TicketView;

    private async void OnLogin(object sender, RoutedEventArgs e)
    {
        if (!Uri.TryCreate(ServerBox.Text.TrimEnd('/') + "/", UriKind.Absolute, out var baseUri))
        {
            Show("서버 주소가 올바르지 않습니다.", error: true);
            return;
        }

        _api?.Dispose();
        _api = new ApiClient(baseUri);
        try
        {
            LoginButton.IsEnabled = false;
            await _api.LoginAsync(UserBox.Text.Trim(), PasswordBox.Password);
            PasswordBox.Clear();
            LoginState.Text = $"{UserBox.Text.Trim()} 로그인";
            Show("로그인했습니다. 계근대 값과 진행 중 출하표를 불러옵니다.");
            _scaleTimer.Start();
            _ticketTimer.Start();
            await RefreshScaleAsync();
            await RefreshTicketsAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            Show("로그인 실패: " + ex.Message, error: true);
        }
        finally
        {
            LoginButton.IsEnabled = true;
        }
    }

    private async Task RefreshScaleAsync()
    {
        if (_api is null)
        {
            return;
        }

        try
        {
            var s = await _api.GetScaleAsync();
            if (s is null)
            {
                SetBadge("값 없음", Offline);
                return;
            }

            ScaleIdText.Text = $"계근대 {s.ScaleId}";
            WeightText.Text = s.LastKg.ToString("N0", CultureInfo.CurrentCulture);
            if (!s.IsFresh)
            {
                SetBadge("인디케이터 끊김", Offline);
            }
            else if (s.StableKg is { } stable && stable == s.LastKg)
            {
                SetBadge("안정(ST)", Stable);
            }
            else
            {
                SetBadge("흔들림(US)", Unstable);
            }

            ScaleDetail.Text = $"안정값 {s.StableKg?.ToString("N0", CultureInfo.CurrentCulture) ?? "-"} kg · 수신 {s.LastAt.ToLocalTime():HH:mm:ss} · 형식 오류 {s.ErrorCount}행";
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            SetBadge("서버 연결 실패", Offline);
        }
    }

    private async Task RefreshTicketsAsync()
    {
        if (_api is null)
        {
            return;
        }

        try
        {
            var selectedNo = Selected?.TicketNo;
            var tickets = await _api.GetOpenTicketsAsync();
            TicketGrid.ItemsSource = tickets;
            TicketGrid.SelectedItem = tickets.FirstOrDefault(t => t.TicketNo == selectedNo);
            UpdateButtons();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            Show("출하표 조회 실패: " + ex.Message, error: true);
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        var status = Selected?.Status;
        WeighButton.IsEnabled = !_busy && status is TicketStatus.Arrived or TicketStatus.Loaded;
        VerifyButton.IsEnabled = !_busy && status is TicketStatus.GrossWeighed;
        InvoiceButton.IsEnabled = !_busy && status is TicketStatus.Verified or TicketStatus.Invoiced;
        DepartButton.IsEnabled = !_busy && status is TicketStatus.Invoiced;
    }

    private async Task RunAsync(Func<ApiClient, string, Task<string>> action)
    {
        if (_api is null || Selected is not { } ticket)
        {
            return;
        }

        _busy = true;
        UpdateButtons();
        try
        {
            Show(await action(_api, ticket.TicketNo));
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException or IOException)
        {
            Show($"{ticket.TicketNo}: {ex.Message}", error: true);
        }
        finally
        {
            _busy = false;
            await RefreshTicketsAsync();
        }
    }

    private async void OnWeigh(object sender, RoutedEventArgs e) => await RunAsync(async (api, no) =>
    {
        await api.WeighAsync(no);
        return $"{no} 계근 완료(인디케이터 안정값 채택).";
    });

    private async void OnVerify(object sender, RoutedEventArgs e) => await RunAsync(async (api, no) =>
    {
        await api.VerifyAsync(no);
        return $"{no} 대조 처리. 허용치를 넘으면 보류되어 책임자 승인함으로 갑니다.";
    });

    private async void OnInvoice(object sender, RoutedEventArgs e) => await RunAsync(async (api, no) =>
    {
        await api.InvoiceAsync(no);
        var pdf = await api.GetWaybillPdfAsync(no);
        var path = Path.Combine(Path.GetTempPath(), $"TankOps-{no}.pdf");
        await File.WriteAllBytesAsync(path, pdf);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        return $"{no} 송장 발행 — PDF 를 열었습니다(재발행해도 같은 송장 번호).";
    });

    private async void OnDepart(object sender, RoutedEventArgs e) => await RunAsync(async (api, no) =>
    {
        await api.DepartAsync(no);
        return $"{no} 출문 처리.";
    });

    private void SetBadge(string text, Brush brush)
    {
        StableText.Text = text;
        StableBadge.Background = brush;
    }

    private void Show(string message, bool error = false)
    {
        MessageText.Text = $"[{DateTime.Now:HH:mm:ss}] {message}";
        MessageText.Foreground = error ? Offline : Brushes.Black;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _scaleTimer.Stop();
        _ticketTimer.Stop();
        _api?.Dispose();
    }
}
