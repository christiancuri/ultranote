using System.Windows.Input;

namespace UltraNote.Desktop.ViewModels;

/// <summary>An action of a model for a button or a menu item. The models report their own errors, so running never throws.</summary>
public sealed class UiCommand(Func<Task> run, Func<bool>? canRun = null) : ICommand
{
    public UiCommand(Action run, Func<bool>? canRun = null)
        : this(
            () =>
            {
                run();
                return Task.CompletedTask;
            },
            canRun)
    {
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanRun => canRun?.Invoke() ?? true;

    /// <summary>Does nothing while <see cref="CanRun"/> is false.</summary>
    public Task RunAsync() => CanRun ? run() : Task.CompletedTask;

    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

    bool ICommand.CanExecute(object? parameter) => CanRun;

    void ICommand.Execute(object? parameter) => _ = RunAsync();
}
