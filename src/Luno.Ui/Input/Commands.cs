using Luno.Platform;

namespace Luno.Ui;

public readonly record struct Shortcut(Key Key, Modifiers Modifiers = Modifiers.None)
{
    public static Shortcut Primary(Key key, Modifiers extra = 0) =>
        new(key, extra | (OperatingSystem.IsMacOS() ? Modifiers.Super : Modifiers.Ctrl));
}

/// <summary>One action and availability predicate for menus, buttons and keyboard bindings.</summary>
public sealed class Command(string label, Action execute, Func<bool>? enabled = null)
{
    public string Label { get; } = label;
    public bool CanExecute => enabled?.Invoke() ?? true;
    public bool Execute()
    {
        if (!CanExecute) return false;
        execute();
        return true;
    }

    public MenuItem ToMenuItem() => new(Label, () => Execute(), !CanExecute);
    public Element Button() => Views.Button(Label, () => Execute()).BindDisabled(() => !CanExecute);
}

public sealed class CommandManager
{
    private readonly Dictionary<Shortcut, Command> _commands = [];
    public void Bind(Shortcut shortcut, Command command) => _commands[shortcut] = command;
    public bool Unbind(Shortcut shortcut) => _commands.Remove(shortcut);
    public bool Execute(Shortcut shortcut) => _commands.TryGetValue(shortcut, out var command) && command.Execute();
}

public sealed partial class Element
{
    internal CommandManager? Shortcuts;
    public Element BindCommand(Shortcut shortcut, Command command)
    {
        (Shortcuts ??= new()).Bind(shortcut, command);
        return this;
    }

    public void CapturePointer() => Tree?.CapturePointer(this);
    public void ReleasePointer() => Tree?.ReleasePointer(this);
    public void Focus() => Tree?.Focus(this);
}

public sealed class FocusManager
{
    private readonly UiTree _tree;
    internal FocusManager(UiTree tree) => _tree = tree;
    public Element? Current => _tree.Focused;

    public bool FocusFirst(Element panel)
    {
        if (panel.Tree != _tree || panel.IsDisabled || !panel.IsVisible) return false;
        if (panel.IsFocusable)
        {
            _tree.Focus(panel);
            return true;
        }
        foreach (var child in panel.Children)
            if (FocusFirst(child)) return true;
        return false;
    }

    /// <summary>Capture focus before opening temporary UI. The returned action restores a live target.</summary>
    public Action Save(Element? fallback = null)
    {
        Element? previous = Current;
        return () =>
        {
            Element? next = previous;
            for (var node = previous; node != null; node = node.Parent)
                if (node.Tree != _tree || !node.IsVisible || node.IsDisabled) { next = null; break; }
            _tree.Focus(next ?? fallback);
        };
    }
}
