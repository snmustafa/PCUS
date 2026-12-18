using System.Windows;

namespace Pcus;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        StateChanged += (_, _) => UpdateMaximizedState();
        UpdateMaximizedState();
        Core.Loc.Changed += UpdateMaximizedState;
    }

    private void UpdateMaximizedState()
    {
        // When a borderless window is maximized, Windows pushes its edges off-screen; compensate for that
        Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        MaxButton.Tag = FindResource(WindowState == WindowState.Maximized ? "Win.Restore" : "Win.Max");
        MaxButton.ToolTip = Core.Loc.T(WindowState == WindowState.Maximized ? "win_restore" : "win_max");
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
