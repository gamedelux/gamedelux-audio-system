using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GdlStudio.App.Views;

public sealed partial class RoutingMatrixView : UserControl
{
    public RoutingMatrixView()
    {
        InitializeComponent();
        FilterBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Escape && FilterBox.Text.Length > 0) { FilterBox.Text = ""; e.Handled = true; }
        };
    }

    /// <summary>Wird ausgelöst, wenn die Matrix in ein eigenes Fenster soll.</summary>
    public event EventHandler? PopoutRequested;

    /// <summary>Routing gibt es nur als eigenes Fenster (CONSOLE V2): dort braucht es keinen Andock-Knopf.</summary>
    public bool IsPoppedOut
    {
        get => _poppedOut;
        set
        {
            _poppedOut = value;
            PopoutButton.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        }
    }
    private bool _poppedOut;

    private void OnPopoutClick(object sender, RoutedEventArgs e) => PopoutRequested?.Invoke(this, EventArgs.Empty);
}
