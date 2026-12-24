using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Win32;

namespace MessengerReborn.Client;

public partial class ConversationWindow : Window
{
    private readonly string _contactId;
    private readonly AuthSession _session;
    private readonly AuthService _auth;
    private HubConnection? _chatConnection;
    private readonly HashSet<string> _shownMessageIds = [];
    private readonly HashSet<string> _shownAttachmentIds = [];

    public ConversationWindow(string contactId, string contactName, AuthSession session, AuthService auth)
    {
        _contactId = contactId;
        _session = session;
        _auth = auth;
        InitializeComponent();
        ContactTitle.Text = contactName;
        Title = $"Gesprek met {contactName}";
        Loaded += ConversationWindow_Loaded;
    }

    private async void ConversationWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _chatConnection = new HubConnectionBuilder()
                .WithUrl(new Uri(_auth.BaseAddress, "hubs/chat"), options =>
                    options.AccessTokenProvider = () => Task.FromResult<string?>(_session.AccessToken))
                .WithAutomaticReconnect()
                .Build();

            _chatConnection.On<MessageDto>("PrivateMessage", message =>
            {
                Dispatcher.Invoke(() => AddMessage(message));
                if (message.RecipientUserId == _session.UserId)
                    _ = _chatConnection.InvokeAsync("AcknowledgeDelivered", message.MessageId);
            });
            _chatConnection.On<AttachmentDto>("PrivateAttachment", file => Dispatcher.Invoke(() => AddAttachment(file)));
            _chatConnection.Reconnecting += _ =>
            {
                Dispatcher.Invoke(() => ConnectionStatus.Text = "Verbinding herstellen…");
                return Task.CompletedTask;
            };
            _chatConnection.Reconnected += async _ =>
            {
                Dispatcher.Invoke(() => ConnectionStatus.Text = "Live verbonden — berichten bijwerken…");
                try { await LoadHistoryAsync(); }
                catch { Dispatcher.Invoke(() => ConnectionStatus.Text = "Opnieuw verbonden; geschiedenis kon niet worden bijgewerkt"); }
                Dispatcher.Invoke(() => ConnectionStatus.Text = "Live verbonden");
            };

            await _chatConnection.StartAsync();
            await LoadHistoryAsync();
            ConnectionStatus.Text = "Live verbonden";
        }
        catch (Exception ex)
        {
            ConnectionStatus.Text = "Chatverbinding mislukt";
            System.Windows.MessageBox.Show(this, ex.Message, "MSN Messenger Reborn 2005", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task LoadHistoryAsync()
    {
        var history = await _auth.GetMessagesAsync(_session.AccessToken, _contactId);
        foreach (var message in history) AddMessage(message);
        var attachments = await _auth.GetPrivateAttachmentsAsync(_session.AccessToken, _contactId);
        foreach (var attachment in attachments) AddAttachment(attachment);

        if (_chatConnection?.State == HubConnectionState.Connected)
        {
            foreach (var incoming in history.Where(message =>
                message.RecipientUserId == _session.UserId && message.DeliveredAt is null))
                await _chatConnection.InvokeAsync("AcknowledgeDelivered", incoming.MessageId);
        }
    }

    private async void SendButton_Click(object sender, RoutedEventArgs e) => await SendMessageAsync();

    private async void MessageBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await SendMessageAsync();
    }

    private async Task SendMessageAsync()
    {
        var body = MessageBox.Text.Trim();
        if (body.Length == 0) return;
        if (_chatConnection?.State != HubConnectionState.Connected)
        {
            System.Windows.MessageBox.Show(this, "De chatserver is niet verbonden. Probeer het opnieuw zodra de verbinding hersteld is.",
                "Bericht niet verzonden", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            await _chatConnection.InvokeAsync("SendPrivateMessage", _contactId, body);
            MessageBox.Clear();
            MessageBox.Focus();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Bericht verzenden mislukt", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void AttachButton_Click(object sender, RoutedEventArgs e)
    {
        if (_chatConnection?.State != HubConnectionState.Connected) { System.Windows.MessageBox.Show(this, "Chatserver niet verbonden."); return; }
        var dialog = new OpenFileDialog { Title = "Bestand versturen (maximaal 10 MB)", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var info = new System.IO.FileInfo(dialog.FileName);
            if (info.Length > 10 * 1024 * 1024) throw new InvalidOperationException("Bestanden mogen maximaal 10 MB zijn.");
            var file = await _auth.UploadPrivateFileAsync(_session.AccessToken, _contactId, dialog.FileName);
            await _chatConnection.InvokeAsync("SharePrivateAttachment", file.FileId, _contactId);
        }
        catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, "Bestand versturen mislukt", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void AddAttachment(AttachmentDto file)
    {
        if (!_shownAttachmentIds.Add(file.FileId)) return;
        var button = new Button { Content = $"⬇  {file.FileName} ({Math.Ceiling(file.Length / 1024d):0} KB)", Padding = new Thickness(8,5,8,5), Margin = new Thickness(2) };
        button.Click += async (_, _) =>
        {
            var save = new SaveFileDialog { FileName = file.FileName, Title = "Bestand opslaan" };
            if (save.ShowDialog(this) != true) return;
            try { await _auth.DownloadFileAsync(_session.AccessToken, file.FileId, save.FileName); }
            catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, "Download mislukt", MessageBoxButton.OK, MessageBoxImage.Warning); }
        };
        MessagesPanel.Children.Add(new Border { HorizontalAlignment = file.SenderUserId == _session.UserId ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromRgb(238,245,255)), BorderBrush = new SolidColorBrush(Color.FromRgb(170,195,225)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(5), Margin = new Thickness(4), Child = button });
        MessagesScroll.ScrollToEnd();
    }

    private void AddMessage(MessageDto message)
    {
        if (!_shownMessageIds.Add(message.MessageId)) return;
        var mine = message.SenderUserId == _session.UserId;
        MessagesPanel.Children.Add(new Border
        {
            HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            MaxWidth = 390,
            Background = new SolidColorBrush(mine ? Color.FromRgb(234, 242, 252) : Color.FromRgb(245, 248, 252)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(190, 210, 235)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(9),
            Margin = new Thickness(mine ? 35 : 3, 3, mine ? 3 : 35, 5),
            Child = new TextBlock
            {
                Text = $"{(mine ? "Jij" : ContactTitle.Text)}  •  {message.CreatedAt.ToLocalTime():HH:mm}\n{message.Body}",
                TextWrapping = TextWrapping.Wrap
            }
        });
        MessagesScroll.ScrollToEnd();
    }

    protected override async void OnClosed(EventArgs e)
    {
        if (_chatConnection is not null)
        {
            try { await _chatConnection.DisposeAsync(); }
            catch { }
        }
        base.OnClosed(e);
    }
}
