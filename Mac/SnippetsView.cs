using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Toolbelt;

/// <summary>Ready texts (address, IBAN, usual replies): open the list, click one, and it is pasted where you were.</summary>
public sealed class SnippetsView : ToolView
{
    public override string Key => "snippets";
    public override string Title => Loc.T("tool.snippets");
    public override string IconData => Icons.Snippets;

    SnippetStore Store => AppRef.Snippets;
    TextBox _search, _name, _text;
    StackPanel _list;
    Panel _form;
    readonly List<(Snippet Item, Border View)> _visible = new();
    int _sel = -1;
    string _editing; // id of the text being changed, "" = a new one, null = the list is shown
    internal bool Editing => _editing != null;

    bool Pastes => AppRef.S.PasteDirectly && MacNative.CanPaste;

    public override Control HeaderExtras()
    {
        var (box, tb) = Ui.SearchBox(Loc.T("clip.search"), 180);
        Ui.Tip(box, "⌘F");
        _search = tb;
        tb.TextChanged += (_, _) => { _sel = -1; Rebuild(); };
        return box;
    }

    public override Control Body()
    {
        _list = new StackPanel { Margin = new Thickness(16, 12, 14, 10) };
        _form = new Panel { IsVisible = false };
        Rebuild();
        return new Panel { Children = { Ui.Scroll(_list), _form } };
    }

    public override Control Footer() => Ui.Cols("*,Auto", Ui.Text(Loc.T(Pastes ? "snip.footer.paste" : "snip.footer.copy"), 12, Ui.B("TextFaint")),
        Ui.Button(Loc.T("snip.new"), () => { if (_editing == null) Edit(null); }, Ui.GAdd, height: 30));

    public override void Shown()
    {
        if (Store.Draft is { } d) { Store.Draft = null; Edit(d); }
        else _search.Focus();
    }

    public override void Closed()
    {
        // closed in the middle of typing: nothing is lost, the form comes back next time
        if (_editing != null && Changed()) Store.Draft = new Snippet { Id = _editing, Title = _name.Text ?? "", Text = _text.Text ?? "" };
        _editing = null;
        _list.Children.Clear();
        _visible.Clear();
    }

    // ---------- list ----------

    void Rebuild()
    {
        if (_list == null) return;
        _list.Children.Clear();
        _visible.Clear();
        foreach (var s in Store.Find(_search?.Text))
        {
            var row = Row(s);
            _list.Children.Add(row);
            _visible.Add((s, row));
        }
        if (_visible.Count == 0) _list.Children.Add(Empty(Store.Items.Count > 0));
        if (_sel >= _visible.Count) _sel = _visible.Count - 1;
        PaintSelection();
    }

    Control Empty(bool searched)
    {
        var t = Ui.Wrapped(Loc.T(searched ? "clip.empty.search" : "snip.empty"), 13, Ui.B("TextFaint"), center: true);
        t.MaxWidth = 320; t.Margin = new Thickness(0, 10, 0, 0);
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 18), Children = { Ui.Icon(Icons.Snippets, 34, Ui.B("Line2"), 1.4), t } };
        if (searched) return sp;
        // a quick start: the name is filled in, only the text is left to write
        var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var name in Loc.T("snip.examples").Split('|'))
        {
            var b = Ui.Button(name, () => Edit(new Snippet { Id = "", Title = name }), Ui.GAdd);
            b.Margin = new Thickness(3);
            chips.Children.Add(b);
        }
        sp.Children.Add(chips);
        return sp;
    }

    Border Row(Snippet s)
    {
        var two = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 1),
            Children = { Ui.Text(s.Title, 13, Ui.B("Text"), FontWeight.SemiBold), Ui.Text(SnippetStore.OneLine(s.Text), 12, Ui.B("TextDim")) },
        };
        var right = Ui.Row(0, Ui.IconButton(Ui.GCopy, Loc.T("common.copy"), () => AppRef.UseText(s.Text, false), 30, 16), Ui.IconButton(Ui.GEdit, Loc.T("snip.edit"), () => Edit(s), 30, 16));
        var g = Ui.Cols("*,Auto", two, right);
        g.Height = 50;

        var m = Ui.Menu();
        if (Pastes) m.Add(Loc.T("clip.paste"), () => AppRef.UseText(s.Text));
        m.Add(Loc.T("common.copy"), () => AppRef.UseText(s.Text, false)).Add(Loc.T("snip.edit"), () => Edit(s));
        int at = Store.Items.IndexOf(s);
        if (Store.Items.Count > 1) m.Line();
        if (at > 0) m.Add(Loc.T("snip.up"), () => { Store.Move(s, -1); Rebuild(); });
        if (at < Store.Items.Count - 1) m.Add(Loc.T("snip.down"), () => { Store.Move(s, 1); Rebuild(); });

        var row = Ui.Tip(new Border
        {
            Child = g, Background = Ui.B("Card"), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 4),
            BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Padding = new Thickness(0, 0, 6, 0), ContextMenu = m,
        }, s.Text.Length > 600 ? s.Text[..600] + "…" : s.Text);
        // the buttons keep their room, so the text doesn't jump when the pointer comes
        void Hover(bool on) { row.Background = Ui.B(on ? "CardHover" : "Card"); right.Opacity = on ? 1 : 0; right.IsHitTestVisible = on; }
        Hover(false);
        row.PointerEntered += (_, _) => Hover(true);
        row.PointerExited += (_, _) => Hover(false);
        Ui.OnClick(row, _ => AppRef.UseText(s.Text));
        return row;
    }

    // ---------- writing one ----------

    /// <summary>The form for a new text (null, or an empty id with a name to start from) or an existing one.</summary>
    internal void Edit(Snippet s)
    {
        if (_editing == null) Panel.KeepOpen++; // the text may have to be copied from another window meanwhile
        _editing = s?.Id ?? "";
        bool isNew = Store.Items.All(i => i.Id != _editing);
        _form.Children.Clear();

        var (nameBox, name) = Ui.Input(s?.Title, Loc.T("snip.name"), 36);
        var (textBox, text) = Ui.Input(s?.Text, Loc.T("snip.text"), 140);
        (_name, _text) = (name, text);
        name.MaxLength = 80;
        text.AcceptsReturn = true;
        text.TextWrapping = TextWrapping.Wrap;
        text.VerticalContentAlignment = VerticalAlignment.Top;
        text.Margin = new Thickness(10, 8, 6, 8);
        text.MaxHeight = 240;
        textBox.Margin = new Thickness(0, 8, 0, 12);

        Control del = new Panel();
        if (!isNew)
        {
            // a text that was written by hand is not thrown away with one click
            bool sure = false;
            Border b = null;
            b = Ui.Button(Loc.T("common.delete"), () =>
            {
                if (sure) { Store.Remove(_editing); CloseForm(); return; }
                sure = true;
                var label = ((StackPanel)b.Child).Children.OfType<TextBlock>().Last();
                label.Text = Loc.T("snip.delete.sure");
                label.Foreground = Ui.B("Danger");
            }, Ui.GDelete);
            del = b;
        }
        var buttons = Ui.Cols("Auto,*,Auto", del, new Panel(), Ui.Row(8, Ui.Button(Loc.T("snip.cancel"), CloseForm, tip: "Esc"), Ui.Button(Loc.T("snip.save"), SaveForm, Ui.GCheck, accent: true, tip: "⌘↩")));
        _form.Children.Add(new StackPanel { Margin = new Thickness(16, 14, 16, 14), Children = { nameBox, textBox, buttons } });
        _form.IsVisible = true;
        _list.IsVisible = false; // the window is as tall as the form, not as a long list
        (string.IsNullOrEmpty(s?.Title) ? name : text).Focus();
        text.CaretIndex = text.Text?.Length ?? 0;
    }

    bool Changed()
    {
        var s = Store.Items.FirstOrDefault(i => i.Id == _editing);
        return s == null ? !string.IsNullOrWhiteSpace(_text.Text) : s.Title != _name.Text || s.Text != _text.Text;
    }

    void SaveForm()
    {
        if (string.IsNullOrWhiteSpace(_text.Text)) { Panel.Toast(Loc.T("snip.needText")); _text.Focus(); return; }
        if (!Store.Put(_editing, _name.Text, _text.Text)) { Panel.Toast(Loc.T("snip.saveFailed")); return; }
        CloseForm();
    }

    void CloseForm()
    {
        if (_editing == null) return;
        _editing = null;
        Panel.KeepOpen--;
        _form.IsVisible = false;
        _form.Children.Clear();
        _list.IsVisible = true;
        Rebuild();
        _search.Focus();
    }

    // ---------- keyboard ----------

    public override void KeyDown(KeyEventArgs e)
    {
        if (_editing != null)
        {
            if (e.Key == Avalonia.Input.Key.Escape) { CloseForm(); e.Handled = true; }
            else if (e.Key == Avalonia.Input.Key.Enter && (e.KeyModifiers == Ui.Cmd || _name.IsFocused))
            {
                if (_name.IsFocused && string.IsNullOrEmpty(_text.Text)) _text.Focus(); else SaveForm();
                e.Handled = true;
            }
            return;
        }
        if (e.Key == Avalonia.Input.Key.F && e.KeyModifiers == Ui.Cmd) { _search.Focus(); _search.SelectAll(); e.Handled = true; return; }
        if (_visible.Count == 0) return;
        switch (e.Key)
        {
            case Avalonia.Input.Key.Down: _sel = Math.Min(_visible.Count - 1, _sel + 1); PaintSelection(true); break;
            case Avalonia.Input.Key.Up: _sel = Math.Max(0, _sel - 1); PaintSelection(true); break;
            case Avalonia.Input.Key.Enter: AppRef.UseText(_visible[Math.Max(0, _sel)].Item.Text, !e.KeyModifiers.HasFlag(KeyModifiers.Shift)); break;
            default: return;
        }
        e.Handled = true;
    }

    void PaintSelection(bool scroll = false)
    {
        for (int i = 0; i < _visible.Count; i++) _visible[i].View.BorderBrush = i == _sel ? Ui.B("Accent") : Brushes.Transparent;
        if (scroll && _sel >= 0) _visible[_sel].View.BringIntoView();
    }
}
