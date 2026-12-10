namespace Nct.Browser.App.Shell;

/// <summary>Named entry points shared by shell controls and future shortcuts.</summary>
internal sealed record CommandInfo(string Name, string Description, bool RequiresArgument);

internal sealed class CommandRegistry
{
    private readonly Dictionary<string, (Func<object?, Task> Execute, string Description, bool RequiresArgument)> commands = new(StringComparer.Ordinal);

    public void Register(string name, Func<Task> execute, string description = "") =>
        commands.Add(name, (_ => execute(), description, false));
    public void Register<T>(string name, Func<T, Task> execute, string description = "") => commands.Add(name, (argument =>
        argument is T value ? execute(value) : throw new ArgumentException($"Invalid argument for shell command: {name}", nameof(argument)), description, true));

    public Task ExecuteAsync(string name, object? argument = null) => commands.TryGetValue(name, out var command)
        ? command.Execute(argument)
        : throw new ArgumentException($"Unknown shell command: {name}", nameof(name));

    public IReadOnlyList<CommandInfo> List() => commands
        .Select(entry => new CommandInfo(entry.Key, entry.Value.Description, entry.Value.RequiresArgument))
        .OrderBy(info => info.Name, StringComparer.Ordinal).ToArray();
}
