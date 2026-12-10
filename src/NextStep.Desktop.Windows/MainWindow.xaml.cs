using System.ComponentModel;
using System.Windows;

namespace NextStep.Desktop.Windows;

public partial class MainWindow : Window
{
    private readonly App app;
    public MainWindow(App app)
    {
        InitializeComponent();
        this.app = app;
    }
    public void Refresh()
    {
        AutoStart.IsChecked = app.Settings.AutoStart;
        LanEnabled.IsChecked = app.Settings.LanEnabled;
        LocalAddress.Text = "En esta computadora: " + app.LocalUrl;
        PhoneAddress.Text = app.Settings.LanEnabled ? "Desde el teléfono: " + app.LanUrl :
            "Activa el acceso LAN para usarlo desde el teléfono.";
    }
    private void Open_Click(object sender, RoutedEventArgs e) => app.OpenBrowser();
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        app.SaveSettings(AutoStart.IsChecked == true, LanEnabled.IsChecked == true);
        Refresh();
        Feedback.Text = "Configuración guardada. El servidor se está reiniciando.";
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
        base.OnClosing(e);
    }
}
