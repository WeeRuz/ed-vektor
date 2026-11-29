using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Views;

public partial class MenuEditorView : UserControl
{
    public MenuEditorView()
    {
        InitializeComponent();
        // Enter applies a group name at once (otherwise it applies when the field loses focus).
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || e.Source is not TextBox { DataContext: MenuEditGroup group } box) return;
            group.Name = box.Text ?? "";
            box.Text = group.Name;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }
}
