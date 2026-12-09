using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace IRP.Desktop;

public sealed class MainWindow : Window
{
    private readonly HttpClient _http = new();
    private readonly string _baseUrl = Environment.GetEnvironmentVariable("IRP_API_URL") ?? "http://localhost:8080";
    private readonly TextBox _user = new() { Watermark = "نام کاربری", Text = "admin" };
    private readonly TextBox _password = new() { Watermark = "رمز عبور", PasswordChar = '●' };
    private readonly TextBox _date = new() { Text = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd") };
    private readonly TextBox _device = new() { Watermark = "کد دستگاه" };
    private readonly TextBox _base = new() { Watermark = "مبنا" };
    private readonly TextBox _weight = new() { Watermark = "وزن" };
    private readonly TextBox _services = new() { Watermark = "تعداد خدمات", Text = "1" };
    private readonly TextBlock _status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private string? _token;

    public MainWindow()
    {
        Title = "سامانه هوشمند مدیریت پیمانکار آریا";
        Width = 760; Height = 680;
        FlowDirection = Avalonia.Media.FlowDirection.RightToLeft;
        var panel = new StackPanel { Margin = new Thickness(22), Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = "سامانه هوشمند مدیریت پیمانکار آریا", FontSize = 25, FontWeight = Avalonia.Media.FontWeight.Bold });
        panel.Children.Add(new TextBlock { Text = "اتصال به سرور مرکزی؛ اطلاعات در PostgreSQL ذخیره و در موتور سرور محاسبه می‌شوند." });
        panel.Children.Add(new TextBlock { Text = "ورود" });
        panel.Children.Add(_user); panel.Children.Add(_password);
        var login = new Button { Content = "ورود به سامانه" }; login.Click += async (_, _) => await Login(); panel.Children.Add(login);
        panel.Children.Add(new TextBlock { Text = "ثبت عملیات وزنی" , FontSize = 18, Margin = new Thickness(0,14,0,0) });
        panel.Children.Add(_date); panel.Children.Add(_device); panel.Children.Add(_base); panel.Children.Add(_weight); panel.Children.Add(_services);
        var save = new Button { Content = "ثبت عملیات و محاسبه مبلغ" }; save.Click += async (_, _) => await SaveWeight(); panel.Children.Add(save);
        var report = new Button { Content = "دریافت خلاصه عملکرد" }; report.Click += async (_, _) => await Report(); panel.Children.Add(report);
        panel.Children.Add(_status);
        Content = new ScrollViewer { Content = panel };
    }

    private async Task Login()
    {
        try {
            var response = await _http.PostAsJsonAsync(_baseUrl + "/api/auth/login", new { username = _user.Text, password = _password.Text });
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException("ورود ناموفق بود؛ نشانی سرور یا مشخصات کاربری را بررسی کنید.");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            _token = json.RootElement.GetProperty("accessToken").GetString();
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            _status.Text = "ورود موفق؛ اتصال به سرور برقرار شد.";
        } catch (Exception ex) { _status.Text = ex.Message; }
    }

    private async Task SaveWeight()
    {
        if (_token is null) { _status.Text = "ابتدا وارد سامانه شوید."; return; }
        try {
            var payload = new { operationDate = DateOnly.Parse(_date.Text!), deviceCode = _device.Text, baseName = _base.Text, workGroup = "", weight = decimal.Parse(_weight.Text!), services = int.Parse(_services.Text!) };
            var response = await _http.PostAsJsonAsync(_baseUrl + "/api/operations/weight", payload);
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(body);
            using var json = JsonDocument.Parse(body);
            _status.Text = "عملیات ذخیره شد. مبلغ: " + json.RootElement.GetProperty("amount").GetDecimal().ToString("N0");
        } catch (Exception ex) { _status.Text = ex.Message; }
    }

    private async Task Report()
    {
        if (_token is null) { _status.Text = "ابتدا وارد سامانه شوید."; return; }
        try {
            var response = await _http.GetAsync(_baseUrl + "/api/reports/summary");
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var r = json.RootElement;
            _status.Text = $"وزن: {r.GetProperty("weight").GetDecimal():N3} | خدمات: {r.GetProperty("services").GetInt32()} | مبلغ ثبت‌شده وزنی: {r.GetProperty("grossAmount").GetDecimal():N0} | خالص وزنی پس از ۱۰٪: {r.GetProperty("netAmount").GetDecimal():N0}";
        } catch (Exception ex) { _status.Text = ex.Message; }
    }
}
