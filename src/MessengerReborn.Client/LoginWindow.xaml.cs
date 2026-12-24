using System.Net.Http;
using System.Windows;
using System.Windows.Input;

namespace MessengerReborn.Client;

public partial class LoginWindow : Window
{
    private readonly AuthService _auth = new();
    private bool _busy;

    public LoginWindow()
    {
        InitializeComponent();
        EmailBox.Focus();
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        var registering = RegisterMode.IsChecked == true;
        DisplayNamePanel.Visibility = registering ? Visibility.Visible : Visibility.Collapsed;
        SubmitButton.Content = registering ? "Account aanmaken" : "Inloggen";
        PasswordHint.Text = registering
            ? "Minimaal 12 tekens. Gebruik een uniek wachtwoord."
            : "Je wachtwoord wordt veilig gecontroleerd door de server.";
        StatusText.Text = "";
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var email = EmailBox.Text.Trim();
        var password = PasswordBox.Password;
        var registering = RegisterMode.IsChecked == true;
        var displayName = DisplayNameBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            StatusText.Text = "Vul je e-mailadres en wachtwoord in.";
            return;
        }
        if (registering && string.IsNullOrWhiteSpace(displayName))
        {
            StatusText.Text = "Kies een weergavenaam.";
            return;
        }

        SetBusy(true);
        try
        {
            var session = registering
                ? await _auth.RegisterAsync(email, displayName, password)
                : await _auth.LoginAsync(email, password);

            var main = new MainWindow(session, _auth);
            Application.Current.MainWindow = main;
            main.Show();
            Close();
        }
        catch (AuthApiException ex)
        {
            StatusText.Text = ex.Message;
        }
        catch (HttpRequestException)
        {
            StatusText.Text = "Kan de Reborn-server niet bereiken. Start de server op http://localhost:5080 en probeer opnieuw.";
        }
        catch (TaskCanceledException)
        {
            StatusText.Text = "De server reageert niet op tijd. Controleer je verbinding.";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        SubmitButton.IsEnabled = !busy;
        SubmitButton.Content = busy ? "Even geduld..." : (RegisterMode.IsChecked == true ? "Account aanmaken" : "Inloggen");
        Mouse.OverrideCursor = busy ? System.Windows.Input.Cursors.Wait : null;
    }
}
