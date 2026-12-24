using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MessengerReborn.Client;

public partial class ConversationWindow : Window
{
    public ConversationWindow(string contactName)
    {
        InitializeComponent();
        ContactTitle.Text = contactName;
        Title = $"Gesprek met {contactName}";
    }

    private void SendButton_Click(object sender, RoutedEventArgs e) => AddPreviewMessage();

    private void MessageBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddPreviewMessage();
            e.Handled = true;
        }
    }

    private void AddPreviewMessage()
    {
        var message = MessageBox.Text.Trim();
        if (message.Length == 0) return;

        MessagesPanel.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(234, 242, 252)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(190, 210, 235)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(9),
            Margin = new Thickness(35, 3, 3, 5),
            Child = new TextBlock { Text = $"Jij  •  {DateTime.Now:HH:mm}\n{message}", TextWrapping = TextWrapping.Wrap }
        });
        MessageBox.Clear();
        MessagesScroll.ScrollToEnd();
    }
}
