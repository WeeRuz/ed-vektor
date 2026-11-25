using System.Windows.Input;

namespace EdVektor.App.ViewModels;

/// <summary>An <see cref="ICommand"/> that runs a delegate and is always enabled.</summary>
public sealed class RelayCommand(Action execute) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => execute();
}

/// <summary>An <see cref="ICommand"/> that runs a delegate with its parameter and is always enabled.</summary>
public sealed class RelayCommand<T>(Action<T?> execute) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => execute(parameter is T t ? t : default);
}
