namespace Nct.Browser.App.Shell;

/// <summary>Named entry points shared by shell controls and future shortcuts.</summary>
internal sealed class CommandRegistry
{
    private readonly Dictionary<string, Func<object?, Task>> commands = new(StringComparer.Ordinal);

    public void Register(string name, Func<Task> execute) => commands.Add(name, _ => execute());
    public void Register<T>(string name, Func<T, Task> execute) => commands.Add(name, argument =>
        argument is T value ? execute(value) : throw new ArgumentException($"Invalid argument for shell command: {name}", nameof(argument)));

    public Task ExecuteAsync(string name, object? argument = null) => commands.TryGetValue(name, out var execute)
        ? execute(argument)
        : throw new ArgumentException($"Unknown shell command: {name}", nameof(name));
}
