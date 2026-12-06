using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirHealth.Desktop.Core.AD;
using DirHealth.Desktop.Core.Storage;

namespace DirHealth.Desktop.ViewModels;

public partial class LoginViewModel : BaseViewModel
{
    private readonly AdConnector _connector;

    [ObservableProperty] private string _domain   = "";
    [ObservableProperty] private string _username = "";
    [ObservableProperty] private string _errorMessage = "";
    [ObservableProperty] private bool   _hasError;
    [ObservableProperty] private bool   _rememberCredentials;
    [ObservableProperty] private bool   _isConnecting;

    partial void OnErrorMessageChanged(string value) => HasError = !string.IsNullOrEmpty(value);

    public string Password { get; set; } = "";

    public event Action? LoginSucceeded;
    public event Action? LoginCancelled;

    public LoginViewModel(AdConnector connector)
    {
        _connector = connector;

        // Auto-detect domain
        try { Domain = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().DomainName; }
        catch { }

        // Load remembered credentials
        var saved = CredentialStore.Load();
        if (saved != null)
        {
            Domain               = saved.Domain;
            Username             = saved.Username;
            Password             = saved.Password;
            RememberCredentials  = true;
        }
    }

    [RelayCommand]
    public async Task ConnectAsync()
    {
        if (string.IsNullOrWhiteSpace(Username))
        {
            ErrorMessage = "Please enter a username.";
            return;
        }

        IsConnecting = true;
        ErrorMessage = "";
        try
        {
            _connector.Domain   = string.IsNullOrWhiteSpace(Domain) ? null : Domain;
            _connector.Username = Username;
            _connector.Password = Password;

            var check = await Task.Run(() => _connector.CheckDomainAdmin());
            if (!check.IsAdmin)
            {
                // "Could not check" and "not an admin" are different answers (S13-1) —
                // both refuse the login, but only the second one is about the account.
                ErrorMessage = check.Status == AdminCheckStatus.Failed
                    ? $"Could not verify {check.GroupName} membership: {check.Error}"
                    : $"{AccountLabel(Domain, Username)} is not a member of {check.GroupName}.";
                _connector.Username = null;
                _connector.Password = null;
                return;
            }

            if (RememberCredentials)
                CredentialStore.Save(Domain, Username, Password);
            else
                CredentialStore.Clear();

            LoginSucceeded?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Connection failed: {ex.Message}";
            _connector.Username = null;
            _connector.Password = null;
        }
        finally { IsConnecting = false; }
    }

    /// <summary>
    /// The account as the error message names it. A username that already carries its domain
    /// ("CONTOSO\j.wagner" or "j.wagner@contoso.local") is shown as typed — prefixing the domain field
    /// gave "contoso.local\CONTOSO\j.wagner" (wave 2). Display only; the bind uses the fields as they are.
    /// </summary>
    public static string AccountLabel(string? domain, string? username)
    {
        var user = (username ?? "").Trim();
        if (user.Contains('\\') || user.Contains('@') || string.IsNullOrWhiteSpace(domain)) return user;
        return $"{domain.Trim()}\\{user}";
    }

    [RelayCommand]
    public void Cancel() => LoginCancelled?.Invoke();
}
