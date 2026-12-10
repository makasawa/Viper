using System.Windows;
using Viper.Desktop.Services;
using Viper.Desktop.ViewModels;

namespace Viper.Desktop;

public partial class App : Application
{
    private MarketplaceClient? _client;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _client = new MarketplaceClient();
        var model = new MainViewModel(_client);
        var window = new MainWindow { DataContext = model };
        window.Loaded += async (_, _) => await model.InitializeAsync();
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _client?.Dispose();
        base.OnExit(e);
    }
}
