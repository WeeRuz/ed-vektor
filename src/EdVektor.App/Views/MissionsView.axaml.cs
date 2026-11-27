using Avalonia.Controls;
using Avalonia.Input;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class MissionsView : UserControl
{
    public MissionsView() => InitializeComponent();

    /// <summary>A mission opens or closes.</summary>
    private void OnTogglePressed(object? sender, PointerPressedEventArgs e)
    {
        if ((sender as Control)?.DataContext is MissionRow row) row.ToggleCommand.Execute(null);
    }
}
