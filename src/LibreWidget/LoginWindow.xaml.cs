using System.Net.Http;
using System.Windows;
using System.Windows.Input;

namespace LibreWidget;

public partial class LoginWindow : Window
{
    private readonly LibreLinkUpClient _client;
    private readonly CredentialStore _store;

    public LoginWindow(LibreLinkUpClient client, CredentialStore store, string? email, string? message, bool hideFromCapture)
    {
        InitializeComponent();
        _client = client;
        _store = store;
        EmailBox.Text = email ?? "";
        ShowError(message);
        SourceInitialized += (_, _) => MainWindow.SetCaptureHidden(this, hideFromCapture);
        Loaded += (_, _) =>
        {
            Activate();
            (EmailBox.Text.Length == 0 ? (UIElement)EmailBox : PasswordBox).Focus();
        };
    }

    /// <summary>The person whose sensor is shown; set once sign-in succeeded.</summary>
    public string? PatientId { get; private set; }

    /// <summary>Message for a failed sign-in or data request, in the language of the widget.</summary>
    public static string Describe(Exception error) => error switch
    {
        LibreLinkUpException { Error: LibreLinkUpError.InvalidCredentials } => "Nesprávny e-mail alebo heslo.",
        LibreLinkUpException { Error: LibreLinkUpError.ActionRequired } =>
            "Účet najprv vyžaduje krok v aplikácii LibreLinkUp (potvrdenie podmienok alebo e-mailu). Otvor ju a skús to znova.",
        LibreLinkUpException { Error: LibreLinkUpError.RateLimited } => "Priveľa pokusov. Skús to o pár minút.",
        LibreLinkUpException e => $"LibreLinkUp odpovedal neočakávane. Skús to neskôr. ({e.Message})",
        _ => "Nepodarilo sa spojiť s LibreLinkUp. Skontroluj pripojenie na internet.",
    };

    public const string NoConnectionsMessage =
        "Tomuto účtu nie je zdieľaný žiadny senzor. Pozvi ho v aplikácii LibreLink (Pripojené aplikácie → LibreLinkUp).";

    private async void OnSubmit(object sender, RoutedEventArgs e)
    {
        string email = EmailBox.Text.Trim();
        string password = PasswordBox.Password;
        if (email.Length == 0 || password.Length == 0)
        {
            ShowError("Zadaj e-mail aj heslo.");
            return;
        }

        SubmitButton.IsEnabled = false;
        ShowError(null);
        try
        {
            await _client.LoginAsync(email, password);
            IReadOnlyList<Connection> connections = await _client.GetConnectionsAsync();
            if (connections.Count == 0)
            {
                ShowError(NoConnectionsMessage);
                return;
            }
            _store.Save(new Credentials(email, password));
            PatientId = connections[0].PatientId;
            DialogResult = true;
        }
        catch (Exception error) when (error is LibreLinkUpException or HttpRequestException or TaskCanceledException)
        {
            ShowError(Describe(error));
        }
        finally
        {
            SubmitButton.IsEnabled = true;
        }
    }

    private void ShowError(string? message)
    {
        ErrorText.Text = message ?? "";
        ErrorText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
