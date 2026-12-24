using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Win32;

namespace MessengerReborn.Client;

public partial class GroupConversationWindow : Window
{
    private readonly GroupDto _group;
    private readonly AuthSession _session;
    private readonly AuthService _auth;
    private HubConnection? _connection;
    private readonly HashSet<string> _shown = [];
    private readonly HashSet<string> _shownAttachmentIds = [];

    public GroupConversationWindow(GroupDto group, AuthSession session, AuthService auth)
    {
        _group = group; _session = session; _auth = auth;
        InitializeComponent();
        GroupTitle.Text = group.Name + "  ·  " + group.MemberCount + " leden";
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _connection = new HubConnectionBuilder()
                .WithUrl(new Uri(_auth.BaseAddress, "hubs/groups"), options => options.AccessTokenProvider = () => Task.FromResult<string?>(_session.AccessToken))
                .WithAutomaticReconnect().Build();
            _connection.On<GroupMessageDto>("GroupMessage", message => Dispatcher.Invoke(() => AddMessage(message)));
            _connection.On<AttachmentDto>("GroupAttachment", file => Dispatcher.Invoke(() => AddAttachment(file)));
            _connection.Reconnecting += _ => { Dispatcher.Invoke(() => GroupStatus.Text = "Verbinding herstellen…"); return Task.CompletedTask; };
            _connection.Reconnected += async _ => { await _connection.InvokeAsync("JoinGroup", _group.GroupId); await LoadHistoryAsync(); Dispatcher.Invoke(() => GroupStatus.Text = "Live verbonden"); };
            await _connection.StartAsync();
            await _connection.InvokeAsync("JoinGroup", _group.GroupId);
            await LoadHistoryAsync();
            GroupStatus.Text = "Live verbonden";
        }
        catch (Exception ex) { GroupStatus.Text = "Verbinding mislukt"; System.Windows.MessageBox.Show(this, ex.Message, "Groepsgesprek", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async Task LoadHistoryAsync()
    {
        var history = await _auth.GetGroupMessagesAsync(_session.AccessToken, _group.GroupId);
        foreach (var message in history) AddMessage(message);
        var attachments = await _auth.GetGroupAttachmentsAsync(_session.AccessToken, _group.GroupId);
        foreach (var attachment in attachments) AddAttachment(attachment);
    }

    private async void Attach_Click(object sender, RoutedEventArgs e)
    {
        if (_connection?.State != HubConnectionState.Connected) { System.Windows.MessageBox.Show(this, "Groepschat niet verbonden."); return; }
        var dialog = new OpenFileDialog { Title = "Bestand delen met de groep (maximaal 10 MB)", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var info = new System.IO.FileInfo(dialog.FileName);
            if (info.Length > 10 * 1024 * 1024) throw new InvalidOperationException("Bestanden mogen maximaal 10 MB zijn.");
            var file = await _auth.UploadGroupFileAsync(_session.AccessToken, _group.GroupId, dialog.FileName);
            await _connection.InvokeAsync("ShareGroupAttachment", file.FileId, _group.GroupId);
        }
        catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, "Bestand delen mislukt", MessageBoxButton.OK, MessageBoxImage.Warning); }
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

    private void AddMessage(GroupMessageDto message)
    {
        if (!_shown.Add(message.MessageId)) return;
        var mine = message.SenderUserId == _session.UserId;
        MessagesPanel.Children.Add(new Border
        {
            HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            MaxWidth = 440, Background = new SolidColorBrush(mine ? Color.FromRgb(234,242,252) : Color.FromRgb(245,248,252)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(190,210,235)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5), Padding = new Thickness(9), Margin = new Thickness(4),
            Child = new TextBlock { Text = (mine ? "Jij" : "Groepslid") + " · " + message.CreatedAt.ToLocalTime().ToString("HH:mm") + Environment.NewLine + message.Body, TextWrapping = TextWrapping.Wrap }
        });
        MessagesScroll.ScrollToEnd();
    }

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendAsync();
    private async void MessageInput_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; await SendAsync(); } }
    private async Task SendAsync()
    {
        var body = MessageInput.Text.Trim();
        if (body.Length == 0) return;
        if (_connection?.State != HubConnectionState.Connected) { System.Windows.MessageBox.Show(this, "Niet verbonden met de groepschat."); return; }
        try { await _connection.InvokeAsync("SendGroupMessage", _group.GroupId, body); MessageInput.Clear(); }
        catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, "Bericht niet verzonden", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    protected override async void OnClosed(EventArgs e)
    {
        if (_connection is not null) { try { await _connection.DisposeAsync(); } catch { } }
        base.OnClosed(e);
    }
}