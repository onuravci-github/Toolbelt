using WKey = System.Windows.Input.Key;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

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
    Grid _form;
    readonly List<(Snippet Item, Border View)> _visible = new();
    int _sel = -1;
    string _editing; // id of the text being changed, "" = a new one, null = the list is shown

    public override UIElement HeaderExtras()
    {
        var (box, tb) = Ui.SearchBox(Loc.T("clip.search"), 150);
        _search = tb;
        tb.TextChanged += (_, _) => { _sel = -1; Rebuild(); };
        return box;
    }

    public override UIElement Body()
    {
        _list = new StackPanel { Margin = new Thickness(16, 12, 10, 10) };
        var scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0), Focusable = false };
        _form = new Grid { Visibility = Visibility.Collapsed };
        Rebuild();
        return new Grid { Children = { scroll, _form } };
    }

    public override UIElement Footer()
    {
        var d = new DockPanel { LastChildFill = true };
        var add = Ui.Button(Loc.T("snip.new"), () => { if (_editing == null) Edit(null); }, Ui.GAdd, height: 26);
        DockPanel.SetDock(add, Dock.Right);
        d.Children.Add(add);
        d.Children.Add(Ui.Text(Loc.T(AppRef.S.PasteDirectly ? "snip.footer.paste" : "snip.footer.copy"), 11.5, Ui.B("TextFaint")));
        return d;
    }

    public override void Shown()
    {
        if (Store.Draft is { } d) { Store.Draft = null; Edit(d); }
        else _search.Focus();
    }

    public override void Closed()
    {
        // closed in the middle of typing: nothing is lost, the form comes back next time
        if (_editing != null && Changed()) Store.Draft = new Snippet { Id = _editing, Title = _name.Text, Text = _text.Text };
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

    UIElement Empty(bool searched)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 18) };
        sp.Children.Add(Ui.Icon(Icons.Snippets, 34, Ui.B("Line2"), 1.4));
        sp.Children.Add(new TextBlock
        {
            Text = Loc.T(searched ? "clip.empty.search" : "snip.empty"), FontFamily = Ui.Font, FontSize = 12, Foreground = Ui.B("TextFaint"),
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 290, Margin = new Thickness(0, 10, 0, 0),
        });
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
        var g = new Grid { Height = 46 };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 1),
            Children = { Ui.Text(s.Title, 12.5, Ui.B("Text"), FontWeights.SemiBold), Ui.Text(SnippetStore.OneLine(s.Text), 11.5, Ui.B("TextDim")) },
        });
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden };
        right.Children.Add(Ui.IconButton(Ui.GCopy, Loc.T("common.copy"), () => AppRef.UseText(s.Text, false), 26, 12));
        right.Children.Add(Ui.IconButton(Ui.GEdit, Loc.T("snip.edit"), () => Edit(s), 26, 12));
        Grid.SetColumn(right, 1);
        g.Children.Add(right);

        var row = new Border
        {
            Child = g, Background = Ui.B("Card"), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Padding = new Thickness(0, 0, 6, 0),
            ToolTip = new TextBlock { Text = s.Text.Length > 600 ? s.Text[..600] + "…" : s.Text, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
        };
        row.MouseEnter += (_, _) => { row.Background = Ui.B("CardHover"); right.Visibility = Visibility.Visible; };
        row.MouseLeave += (_, _) => { row.Background = Ui.B("Card"); right.Visibility = Visibility.Hidden; };
        row.MouseLeftButtonUp += (_, e) => { if (!e.Handled) AppRef.UseText(s.Text); };

        var m = new ContextMenu();
        void Add(string t, Action a, bool on = true) { var mi = new MenuItem { Header = t, IsEnabled = on }; mi.Click += (_, _) => a(); m.Items.Add(mi); }
        if (AppRef.S.PasteDirectly) Add(Loc.T("clip.paste"), () => AppRef.UseText(s.Text));
        Add(Loc.T("common.copy"), () => AppRef.UseText(s.Text, false));
        Add(Loc.T("snip.edit"), () => Edit(s));
        m.Items.Add(new Separator());
        int at = Store.Items.IndexOf(s);
        Add(Loc.T("snip.up"), () => { Store.Move(s, -1); Rebuild(); }, at > 0);
        Add(Loc.T("snip.down"), () => { Store.Move(s, 1); Rebuild(); }, at < Store.Items.Count - 1);
        row.ContextMenu = m;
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

        var (nameBox, name) = Ui.Input(s?.Title, Loc.T("snip.name"), 34);
        var (textBox, text) = Ui.Input(s?.Text, Loc.T("snip.text"), 130);
        (_name, _text) = (name, text);
        name.MaxLength = 80;
        text.AcceptsReturn = true;
        text.TextWrapping = TextWrapping.Wrap;
        text.VerticalContentAlignment = VerticalAlignment.Top;
        text.Margin = new Thickness(10, 8, 6, 8);
        text.MaxHeight = 230;
        var hint = (TextBlock)((Grid)textBox.Child).Children[0];
        hint.VerticalAlignment = VerticalAlignment.Top;
        hint.Margin = new Thickness(10, 8, 10, 0);
        textBox.Margin = new Thickness(0, 8, 0, 12);

        var save = Ui.Button(Loc.T("snip.save"), SaveForm, Ui.GCheck, accent: true, tip: "Ctrl+Enter", height: 30);
        var cancel = Ui.Button(Loc.T("snip.cancel"), CloseForm, tip: "Esc", height: 30);
        cancel.Margin = new Thickness(0, 0, 8, 0);
        var buttons = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(save, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        if (!isNew)
        {
            // a text that was written by hand is not thrown away with one click
            bool sure = false;
            Border del = null;
            del = Ui.Button(Loc.T("common.delete"), () =>
            {
                if (sure) { Store.Remove(_editing); CloseForm(); return; }
                sure = true;
                var label = ((StackPanel)del.Child).Children.OfType<TextBlock>().Last();
                label.Text = Loc.T("snip.delete.sure");
                label.Foreground = Ui.B("Danger");
            }, Ui.GDelete, height: 30);
            buttons.Children.Add(del);
        }
        _form.Children.Add(new StackPanel { Margin = new Thickness(16, 14, 16, 14), Children = { nameBox, textBox, buttons } });
        _form.Visibility = Visibility.Visible;
        _list.Visibility = Visibility.Collapsed; // the window is as tall as the form, not as a long list
        (string.IsNullOrEmpty(s?.Title) ? name : text).Focus();
        text.CaretIndex = text.Text.Length;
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
        _form.Visibility = Visibility.Collapsed;
        _form.Children.Clear();
        _list.Visibility = Visibility.Visible;
        Rebuild();
        _search.Focus();
    }

    // ---------- keyboard ----------

    public override void KeyDown(KeyEventArgs e)
    {
        if (_editing != null)
        {
            if (e.Key == WKey.Escape) { CloseForm(); e.Handled = true; }
            else if (e.Key == WKey.Enter && (Keyboard.Modifiers == ModifierKeys.Control || _name.IsKeyboardFocused))
            {
                if (_name.IsKeyboardFocused && _text.Text.Length == 0) _text.Focus(); else SaveForm();
                e.Handled = true;
            }
            return;
        }
        if (_visible.Count == 0) return;
        if (e.Key == WKey.Down) { _sel = Math.Min(_visible.Count - 1, _sel + 1); PaintSelection(true); e.Handled = true; }
        else if (e.Key == WKey.Up) { _sel = Math.Max(0, _sel - 1); PaintSelection(true); e.Handled = true; }
        else if (e.Key == WKey.Enter) { AppRef.UseText(_visible[Math.Max(0, _sel)].Item.Text, !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true; }
    }

    void PaintSelection(bool scroll = false)
    {
        for (int i = 0; i < _visible.Count; i++) _visible[i].View.BorderBrush = i == _sel ? Ui.B("Accent") : Brushes.Transparent;
        if (scroll && _sel >= 0) _visible[_sel].View.BringIntoView();
    }
}
