using System.Windows;
using Viper.Desktop.ViewModels;

namespace Viper.Desktop;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private async void SubmitCredentials(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel model &&
            await model.AuthenticateAsync(PasswordInput.Password, RepeatPasswordInput.Password))
        {
            PasswordInput.Clear();
            RepeatPasswordInput.Clear();
        }
    }
}
