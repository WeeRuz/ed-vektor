using System.Windows.Input;

namespace EdHelper.App.ViewModels;

/// <summary>An <see cref="ICommand"/> that runs a delegate and is always enabled.</summary>
public sealed class RelayCommand(Action execute) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => execute();
}
