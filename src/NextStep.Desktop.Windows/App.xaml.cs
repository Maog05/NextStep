using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows;
using Forms = System.Windows.Forms;

namespace NextStep.Desktop.Windows;

public partial class App : System.Windows.Application
{
    private const string AppName = "NextStep";
    private const int Port = 45827;
    private readonly string settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NextStep", "desktop.json");
    private Forms.NotifyIcon? tray;
    private Process? ownedHost;
    private Mutex? mutex;
    private MainWindow? window;
    public DesktopSettings Settings { get; private set; } = new();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        mutex = new Mutex(true, "NextStep.Desktop.Windows.SingleInstance", out var created);
        if (!created) { Shutdown(); return; }
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        LoadSettings();
        tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = AppName,
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip()
        };
        tray.ContextMenuStrip.Items.Add("Abrir NextStep", null, (_, _) => ShowWindow());
        tray.ContextMenuStrip.Items.Add("Abrir en navegador", null, (_, _) => OpenBrowser());
        tray.ContextMenuStrip.Items.Add("Salir", null, (_, _) => Shutdown());
        tray.DoubleClick += (_, _) => ShowWindow();
        try { await StartHost(); }
        catch (Exception error) { System.Windows.MessageBox.Show(error.Message, AppName); }
        if (!e.Args.Contains("--background")) ShowWindow();
    }

    private void ShowWindow()
    {
        window ??= new MainWindow(this);
        window.Refresh();
        window.Show(); window.WindowState = WindowState.Normal; window.Activate();
    }

    public void OpenBrowser() => Process.Start(new ProcessStartInfo($"http://127.0.0.1:{Port}")
    { UseShellExecute = true });

    public string LocalUrl => $"http://127.0.0.1:{Port}";
    public string LanUrl
    {
        get
        {
            try
            {
                var address = System.Net.Dns.GetHostEntry(System.Net.Dns.GetHostName()).AddressList
                    .FirstOrDefault(item => item.AddressFamily == AddressFamily.InterNetwork &&
                                            !System.Net.IPAddress.IsLoopback(item));
                return address is null ? "Sin dirección IPv4 disponible" : $"http://{address}:{Port}";
            }
            catch { return "Sin dirección IPv4 disponible"; }
        }
    }

    private async Task StartHost()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(600) };
        try { if ((await client.GetAsync(LocalUrl + "/api/health")).IsSuccessStatusCode) return; }
        catch { /* Aún no hay host. */ }

        var basePath = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("NEXTSTEP_HOST_PATH"),
            Path.Combine(basePath, "NextStep.Host.exe"),
            Path.Combine(basePath, "NextStep.Host.dll"),
            Path.GetFullPath(Path.Combine(basePath, "..", "..", "..", "..", "NextStep.Host", "bin", "Debug", "net10.0", "NextStep.Host.dll"))
        };
        var hostPath = candidates.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
        if (hostPath is null) throw new FileNotFoundException("No se encontró NextStep.Host. Compila primero el proyecto Host o define NEXTSTEP_HOST_PATH.");
        var isDll = hostPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        var start = new ProcessStartInfo(isDll ? "dotnet" : hostPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(hostPath)!
        };
        if (isDll) start.ArgumentList.Add(hostPath);
        start.Environment["NEXTSTEP_LAN"] = Settings.LanEnabled ? "1" : "0";
        ownedHost = Process.Start(start) ?? throw new InvalidOperationException("No se pudo iniciar el servidor.");
        for (var attempt = 0; attempt < 30; attempt++)
        {
            await Task.Delay(200);
            if (ownedHost.HasExited) throw new InvalidOperationException("El servidor se cerró durante el inicio.");
            try { if ((await client.GetAsync(LocalUrl + "/api/health")).IsSuccessStatusCode) return; }
            catch { /* Sigue iniciando. */ }
        }
        throw new TimeoutException("El servidor no respondió a tiempo.");
    }

    private void LoadSettings()
    {
        try { if (File.Exists(settingsPath)) Settings = JsonSerializer.Deserialize<DesktopSettings>(File.ReadAllText(settingsPath)) ?? new(); }
        catch { Settings = new(); }
    }

    public void SaveSettings(bool autoStart, bool lanEnabled)
    {
        Settings = new DesktopSettings(autoStart, lanEnabled);
        Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
        File.WriteAllText(settingsPath, JsonSerializer.Serialize(Settings));
        using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
        if (autoStart) run?.SetValue(AppName, $"\"{Environment.ProcessPath}\" --background");
        else run?.DeleteValue(AppName, false);
        if (ownedHost is not null && !ownedHost.HasExited) ownedHost.Kill();
        ownedHost?.Dispose(); ownedHost = null;
        _ = StartHost();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        if (ownedHost is not null && !ownedHost.HasExited) ownedHost.Kill();
        ownedHost?.Dispose();
        mutex?.Dispose();
        base.OnExit(e);
    }
}

public record DesktopSettings(bool AutoStart = false, bool LanEnabled = false);
