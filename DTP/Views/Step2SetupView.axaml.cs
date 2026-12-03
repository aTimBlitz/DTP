using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace DTP.Views;

public partial class Step2SetupView : UserControl
{
    public Step2SetupView()
    {
        InitializeComponent();
    }

    private void OnSelectAllGotFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            Dispatcher.UIThread.Post(tb.SelectAll);
        }
    }
}