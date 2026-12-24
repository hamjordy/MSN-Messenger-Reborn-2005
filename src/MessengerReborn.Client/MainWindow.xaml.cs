using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MessengerReborn.Client;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<Contact> _contacts = new();
    private readonly ListBox[] _contactLists;
    private readonly AuthSession _session;
    private readonly AuthService _auth;

    public MainWindow(AuthSession session, AuthService auth)
    {
        _session = session;
        _auth = auth;
        InitializeComponent();
        Title = $"MSN Messenger Reborn 2005 — {_session.DisplayName}";
        DisplayNameBox.Text = _session.DisplayName;
        _contactLists = [FavoritesList, OnlineList, OfflineList];

        // Preview data only. Real accounts and server-synced contacts arrive in later phases.
        _contacts.Add(new("Alex", "Gaming vanavond?", "online", true));
        _contacts.Add(new("Dion", "Even niet storen 🎧", "busy", true));
        _contacts.Add(new("Sam", "Be right back", "away"));
        _contacts.Add(new("Robin", "Tot morgen!", "offline"));
        _contacts.Add(new("Jamie", "Nieuw persoonlijk bericht", "online"));
        RefreshContactLists();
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
            var window = new ConversationWindow(contact.DisplayName)
            {
                Owner = this
            };
            window.Show();
        }
    }
}

public sealed class Contact(string displayName, string personalMessage, string status, bool isFavorite = false)
{
    public string DisplayName { get; } = displayName;
    public string PersonalMessage { get; } = personalMessage;
    public string Status { get; } = status;
    public bool IsFavorite { get; } = isFavorite;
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
