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

    /// <summary>Message shown to the user for a failed sign-in or data request.</summary>
    public static string Describe(Exception error) => error switch
    {
        LibreLinkUpException { Error: LibreLinkUpError.InvalidCredentials } => "Wrong e-mail or password.",
        LibreLinkUpException { Error: LibreLinkUpError.ActionRequired } =>
            "The account first needs a step in the LibreLinkUp app (accepting the terms or confirming the e-mail). Open the app and try again.",
        LibreLinkUpException { Error: LibreLinkUpError.RateLimited } => "Too many attempts. Try again in a few minutes.",
        LibreLinkUpException e => $"LibreLinkUp gave an unexpected answer. Try again later. ({e.Message})",
        _ => "Could not reach LibreLinkUp. Check your internet connection.",
    };

    public const string NoConnectionsMessage =
        "No sensor is shared with this account. Invite it in the LibreLink app (Connected Apps → LibreLinkUp).";

    private async void OnSubmit(object sender, RoutedEventArgs e)
    {
        string email = EmailBox.Text.Trim();
        string password = PasswordBox.Password;
        if (email.Length == 0 || password.Length == 0)
        {
            ShowError("Enter both the e-mail and the password.");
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
