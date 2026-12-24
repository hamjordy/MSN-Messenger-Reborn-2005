using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Microsoft.AspNetCore.SignalR.Client;

namespace MessengerReborn.Client;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<Contact> _contacts = new();
    private readonly ListBox[] _contactLists;
    private readonly AuthSession _session;
    private readonly AuthService _auth;
    private HubConnection? _presenceConnection;
    private HubConnection? _notificationConnection;

    public MainWindow(AuthSession session, AuthService auth)
    {
        _session = session;
        _auth = auth;
        InitializeComponent();
        Title = $"MSN Messenger Reborn 2005 — {_session.DisplayName}";
        DisplayNameBox.Text = _session.DisplayName;
        _contactLists = [FavoritesList, OnlineList, OfflineList];
        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await LoadProfileAsync();
        await RefreshFromServerAsync();
        await ConnectPresenceAsync();
        await ConnectNotificationsAsync();
    }

    private async Task ConnectNotificationsAsync()
    {
        try
        {
            _notificationConnection = new HubConnectionBuilder()
                .WithUrl(new Uri(_auth.BaseAddress, "hubs/chat"),
                    options => options.AccessTokenProvider = () => Task.FromResult<string?>(_session.AccessToken))
                .WithAutomaticReconnect()
                .Build();

            _notificationConnection.On<MessageDto>("PrivateMessage", message =>
            {
                if (message.RecipientUserId != _session.UserId) return;
                Dispatcher.Invoke(() =>
                {
                    var contact = _contacts.FirstOrDefault(c => c.UserId == message.SenderUserId);
                    if (contact is null) return;
                    contact.UnreadCount++;
                    RefreshContactLists();
                    ConnectionText.Text = $"Nieuw bericht van {contact.DisplayName}";
                    SystemSounds.Asterisk.Play();
                });
            });
            await _notificationConnection.StartAsync();
        }
        catch (Exception ex)
        {
            ConnectionText.Text = "Chatmeldingen niet beschikbaar";
            MessageBox.Show(this, ex.Message, "MSN Messenger Reborn 2005 — meldingen",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task ConnectPresenceAsync()
    {
        try
        {
            var hubUri = new Uri(_auth.BaseAddress, "hubs/presence");
            _presenceConnection = new HubConnectionBuilder()
                .WithUrl(hubUri, options => options.AccessTokenProvider = () => Task.FromResult<string?>(_session.AccessToken))
                .WithAutomaticReconnect()
                .Build();

            _presenceConnection.On<string, string, string>("ProfileChanged", (userId, displayName, personalMessage) =>
            {
                Dispatcher.Invoke(() =>
                {
                    var existing = _contacts.FirstOrDefault(contact => contact.UserId == userId);
                    if (existing is null) return;
                    existing.DisplayName = displayName;
                    existing.PersonalMessage = personalMessage;
                    RefreshContactLists();
                });
            });

            _presenceConnection.On<string, string>("PresenceChanged", (userId, status) =>
            {
                Dispatcher.Invoke(() =>
                {
                    var existing = _contacts.FirstOrDefault(contact => contact.UserId == userId);
                    if (existing is null) return;
                    existing.Status = status;
                    RefreshContactLists();
                });
            });

            _presenceConnection.Reconnecting += _ =>
            {
                Dispatcher.Invoke(() => ConnectionText.Text = "Verbinding herstellen…");
                return Task.CompletedTask;
            };
            _presenceConnection.Reconnected += _ =>
            {
                Dispatcher.Invoke(() => ConnectionText.Text = "Verbonden — live status actief");
                return Task.CompletedTask;
            };

            await _presenceConnection.StartAsync();
            ConnectionText.Text = "Verbonden — live status actief";
        }
        catch (Exception ex)
        {
            ConnectionText.Text = "Live status niet beschikbaar";
            MessageBox.Show(this, ex.Message, "MSN Messenger Reborn 2005 — verbinding", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    protected override async void OnClosed(EventArgs e)
    {
        foreach (var connection in new[] { _presenceConnection, _notificationConnection })
        {
            if (connection is null) continue;
            try { await connection.DisposeAsync(); }
            catch { /* Closing the window must not be blocked by a network error. */ }
        }
        base.OnClosed(e);
    }

    private async Task LoadProfileAsync()
    {
        try
        {
            var profile = await _auth.GetProfileAsync(_session.AccessToken);
            DisplayNameBox.Text = profile.DisplayName;
            PersonalMessageBox.Text = profile.PersonalMessage;
            Title = $"MSN Messenger Reborn 2005 — {profile.DisplayName}";
            await LoadAvatarAsync();
        }
        catch (Exception ex)
        {
            ConnectionText.Text = "Profiel kon niet worden geladen";
            MessageBox.Show(this, ex.Message, "Profiel laden", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task LoadAvatarAsync()
    {
        try
        {
            var bytes = await _auth.GetAvatarAsync(_session.AccessToken);
            if (bytes is null) { AvatarImage.Source = null; return; }
            using var stream = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            AvatarImage.Source = bitmap;
        }
        catch (Exception ex)
        {
            ConnectionText.Text = "Avatar kon niet worden geladen";
            MessageBox.Show(this, ex.Message, "Avatar laden", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void ChooseAvatar_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Kies je MSN-avatar",
            Filter = "Afbeeldingen (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var info = new FileInfo(dialog.FileName);
            if (info.Length > 256 * 1024) throw new AuthApiException("Je avatar mag maximaal 256 KB zijn.");
            await _auth.UploadAvatarAsync(_session.AccessToken, dialog.FileName);
            await LoadAvatarAsync();
            ConnectionText.Text = "Avatar opgeslagen";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Avatar uploaden", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var profile = await _auth.UpdateProfileAsync(_session.AccessToken, DisplayNameBox.Text, PersonalMessageBox.Text);
            _session.DisplayName = profile.DisplayName;
            DisplayNameBox.Text = profile.DisplayName;
            PersonalMessageBox.Text = profile.PersonalMessage;
            Title = $"MSN Messenger Reborn 2005 — {profile.DisplayName}";
            ConnectionText.Text = "Profiel opgeslagen en gesynchroniseerd";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Profiel opslaan", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task RefreshFromServerAsync()
    {
        try
        {
            var contacts = await _auth.GetContactsAsync(_session.AccessToken);
            var unread = _contacts.ToDictionary(c => c.UserId, c => c.UnreadCount);
            _contacts.Clear();
            foreach (var contact in contacts)
            {
                var item = new Contact(contact.UserId, contact.Email, contact.DisplayName, contact.Status, contact.PersonalMessage);
                if (unread.TryGetValue(item.UserId, out var count)) item.UnreadCount = count;
                _contacts.Add(item);
            }
            RefreshContactLists();
            ConnectionText.Text = $"Verbonden — {_contacts.Count} contacten";
            await ReviewIncomingRequestsAsync();
        }
        catch (Exception ex)
        {
            ConnectionText.Text = "Contacten konden niet worden geladen — controleer serververbinding";
            MessageBox.Show(this, ex.Message, "MSN Messenger Reborn 2005", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task ReviewIncomingRequestsAsync()
    {
        var requests = await _auth.GetIncomingRequestsAsync(_session.AccessToken);
        foreach (var request in requests)
        {
            var answer = MessageBox.Show(this,
                $"{request.DisplayName} ({request.Email}) wil je toevoegen als contact.\n\nAccepteren?",
                "Nieuw contactverzoek", MessageBoxButton.YesNo, MessageBoxImage.Question);
            await _auth.RespondToContactRequestAsync(_session.AccessToken, request.RequestId, answer == MessageBoxResult.Yes);
        }
        if (requests.Count > 0) await RefreshFromServerWithoutRequestsAsync();
    }

    private async Task RefreshFromServerWithoutRequestsAsync()
    {
        var contacts = await _auth.GetContactsAsync(_session.AccessToken);
        _contacts.Clear();
        foreach (var contact in contacts)
            _contacts.Add(new Contact(contact.UserId, contact.Email, contact.DisplayName, contact.Status, contact.PersonalMessage));
        RefreshContactLists();
    }

    private async void CreateGroup_Click(object sender, RoutedEventArgs e)
    {
        if (_contacts.Count == 0) { MessageBox.Show(this, "Voeg eerst contacten toe aan je lijst.", "Groep maken"); return; }
        var email = Microsoft.VisualBasic.Interaction.InputBox("E-mailadres van een bestaand contact dat je wilt uitnodigen:", "Nieuwe groepschat");
        if (string.IsNullOrWhiteSpace(email)) return;
        var member = _contacts.FirstOrDefault(x => string.Equals(x.Email, email.Trim(), StringComparison.OrdinalIgnoreCase));
        if (member is null) { MessageBox.Show(this, "Dit e-mailadres staat niet in je contactenlijst.", "Groep maken"); return; }
        var name = Microsoft.VisualBasic.Interaction.InputBox("Naam van de groepschat:", "Nieuwe groepschat", "Mijn MSN-groep");
        if (string.IsNullOrWhiteSpace(name)) return;
        try { var group = await _auth.CreateGroupAsync(_session.AccessToken, name, new[] { member.UserId }); new GroupConversationWindow(group, _session, _auth) { Owner = this }.Show(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Groep maken", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void AddContact_Click(object sender, RoutedEventArgs e)
    {
        var email = Microsoft.VisualBasic.Interaction.InputBox("E-mailadres van je contact:", "Contact toevoegen");
        if (string.IsNullOrWhiteSpace(email)) return;
        try
        {
            await _auth.AddContactAsync(_session.AccessToken, email);
            MessageBox.Show(this, "Contactverzoek verstuurd.", "MSN Messenger Reborn 2005", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Contact toevoegen", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RefreshContactLists()
    {
        var query = SearchBox?.Text?.Trim() ?? string.Empty;
        var filtered = _contacts.Where(c =>
            c.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            c.PersonalMessage.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        FavoritesList.ItemsSource = filtered.Where(c => c.IsFavorite).ToList();
        OnlineList.ItemsSource = filtered.Where(c => !c.IsFavorite && c.Status is "online" or "busy").ToList();
        OfflineList.ItemsSource = filtered.Where(c => !c.IsFavorite && c.Status is "away" or "offline").ToList();
        EmptySearchText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsInitialized) RefreshContactLists();
    }

    private void PresenceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ConnectionText is null || PresenceBox.SelectedItem is not ComboBoxItem item) return;
        ConnectionText.Text = $"{item.Content} — lokale preview, niet verbonden met server";
    }

    private void ContactList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox selected || selected.SelectedItem is not Contact contact) return;
        foreach (var list in _contactLists)
            if (!ReferenceEquals(list, selected)) list.SelectedItem = null;
    }

    private void ContactList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox list && list.SelectedItem is Contact contact)
        {
            contact.UnreadCount = 0;
            RefreshContactLists();
            var window = new ConversationWindow(contact.UserId, contact.DisplayName, _session, _auth) { Owner = this };
            window.Show();
        }
    }
}

public sealed class Contact(string userId, string email, string displayName, string status, string personalMessage = "")
{
    public string UserId { get; } = userId;
    public string Email { get; } = email;
    public string DisplayName { get; set; } = displayName;
    public string PersonalMessage { get; set; } = personalMessage;
    public string Status { get; set; } = status;
    public int UnreadCount { get; set; }
    public string UnreadLabel => UnreadCount > 0 ? $"✉ {UnreadCount} nieuw" : string.Empty;
    public bool IsFavorite => false;
    public string StatusGlyph => Status switch
    {
        "online" => "●",
        "busy" => "●",
        "away" => "◷",
        _ => "○"
    };
    public Brush StatusBrush => Status switch
    {
        "online" => Brushes.ForestGreen,
        "busy" => Brushes.Firebrick,
        "away" => Brushes.DarkOrange,
        _ => Brushes.Gray
    };
}
