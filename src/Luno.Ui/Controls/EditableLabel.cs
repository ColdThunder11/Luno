using Luno.Platform;
using Luno.Reactive;

namespace Luno.Ui;

public sealed partial class Element
{
    internal Action? StartEditing;
    public void BeginEdit() => StartEditing?.Invoke();
}

public static partial class Views
{
    /// <summary>Double-click, F2 or BeginEdit starts editing. Enter commits, Escape cancels.
    /// Failed validation keeps the editor open on Enter and discards the draft on blur.</summary>
    public static Element EditableLabel(Signal<string> value, Func<string, bool>? validate = null,
        Action<string>? committed = null, bool selectStem = false, bool commitOnBlur = true)
    {
        var draft = State("");
        var label = Label(value).MaxLines(1);
        var edit = TextInput(draft).Height(28).Padding(2, 4).Radius(4).Visible(false);
        var host = Box(label, edit).Justify(Justify.Center).Focusable();
        var controller = edit.InputController!;
        bool editing = false;

        void End(bool save, bool blur = false)
        {
            if (!editing) return;
            string next = draft.Peek();
            if (save && validate?.Invoke(next) == false)
            {
                if (!blur) return;
                save = false;
            }
            editing = false;
            edit.Visible(false);
            label.Visible(true);
            if (!blur) host.Focus();
            if (save && next != value.Peek())
            {
                value.Set(next);
                committed?.Invoke(next);
            }
        }

        void Start()
        {
            if (editing || host.Tree == null || host.IsDisabled) return;
            editing = true;
            string text = value.Peek();
            draft.Set(text);
            label.Visible(false);
            edit.Visible(true);
            edit.Focus();
            int end = selectStem ? text.LastIndexOf('.') : -1;
            controller.SelectPrefix(end > 0 ? end : text.Length);
        }

        controller.Submit = _ => End(true);
        controller.CancelEdit = () => End(false);
        controller.Blurred = () => End(commitOnBlur, true);
        host.StartEditing = Start;
        return host.OnPointerDown(e => { if (e.Clicks == 2) Start(); }).OnKeyDown(e =>
        {
            if (e.Key is Key.F2 or Key.Enter && !editing)
            {
                Start();
                e.Handled = true;
            }
        });
    }
}
