using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.AspNetCore.SignalR.Client;

namespace MessengerReborn.Client;

public partial class GroupConversationWindow : Window
{
    private readonly GroupDto _group;
    private readonly AuthSession _session;
    private readonly AuthService _auth;
    private HubConnection? _connection;
    private readonly HashSet<string> _shown = [];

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