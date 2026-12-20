namespace Anzu.Plugins;

public interface ICommandPlugin
{
    string Keyword { get; }
    string Name { get; }
    string Description { get; }
    Task<PluginResult> QueryAsync(string argument, CancellationToken token);
}

public sealed record PluginResult(IReadOnlyList<PluginItem> Items, string? Message = null);
public sealed record PluginItem(string Id, string Title, string Detail, IReadOnlyList<PluginAction> Actions, string Glyph = "\uE74C")
{
    // Presentation only. Never use this path as the target of an action.
    public string? AppIconPath { get; init; }
}
public enum PluginShortcut { None, Copy, Reveal, Force }
public sealed record PluginAction(string Title, string Detail, Func<CancellationToken,Task<PluginResult>>? Run = null,
    PluginShortcut Shortcut = PluginShortcut.None, string? CopyText = null, string? RevealPath = null,
    string? Confirmation = null, bool Settings = false, Uri? Web = null);
