using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WireMess.Core;

namespace WireMess.Ui;

public sealed record DialogButton(string Text, bool Primary = false);

/// <summary>Modal dialogs. Each returns the index of the button pressed (-1 when closed) and the checkbox state.</summary>
public static class Dialogs
{
    public static TextBlock T(string s, double size = 15, IBrush? fg = null, bool semi = false) => new()
    {
        Text = s, FontSize = size, Foreground = fg ?? Pal.Ink, TextWrapping = TextWrapping.Wrap,
        FontWeight = semi ? FontWeight.SemiBold : FontWeight.Normal,
    };

    /// <summary>A list item with a coloured left edge (bad, warn, info).</summary>
    public static Control Item(string s, IBrush edge) => new Border
    {
        BorderBrush = edge, BorderThickness = new Thickness(4, 1, 1, 1), CornerRadius = new CornerRadius(8),
        Padding = new Thickness(12, 8), Margin = new Thickness(0, 0, 0, 6), Child = T(s),
    };

    public static async Task<(int index, bool check, Window win)> Show(Window owner, string title, IEnumerable<Control> body, DialogButton[] buttons, string? checkbox = null)
    {
        var w = new Window
        {
            Title = title, Width = 600, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Pal.Bg, ShowInTaskbar = false,
        };
        var stack = new StackPanel { Margin = new Thickness(24, 20), Spacing = 6 };
        stack.Children.Add(T(title, 20, semi: true));
        foreach (var c in body) stack.Children.Add(c);
        CheckBox? cb = null;
        if (checkbox != null) { cb = new CheckBox { Content = checkbox, IsChecked = true, Margin = new Thickness(0, 8, 0, 0) }; stack.Children.Add(cb); }
        int result = -1;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10, Margin = new Thickness(0, 14, 0, 0) };
        for (int i = 0; i < buttons.Length; i++)
        {
            int k = i;
            var b = new Button { Content = buttons[i].Text, MinHeight = 40, Padding = new Thickness(16, 8) };
            if (buttons[i].Primary) b.Classes.Add("accent");
            b.Click += (_, _) => { result = k; w.Close(); };
            row.Children.Add(b);
        }
        stack.Children.Add(row);
        w.Content = new ScrollViewer { Content = stack, MaxHeight = 760 };
        await w.ShowDialog(owner);
        return (result, cb?.IsChecked == true, w);
    }

    /// <summary>The check shown before a proposed change is saved.</summary>
    public static async Task<(bool apply, bool confirmed)> ConfirmChange(Window owner, EvalResult ev)
    {
        bool blocked = ev.Blk.Count > 0, problems = ev.Bad.Count > 0;
        var body = new List<Control> { T($"{ev.From}  →  {ev.To}") };
        if (ev.Name.Length > 0 && !blocked) body.Add(T("Cable: " + ev.Name, 14, Pal.Mute));
        if (blocked) body.Add(T("This can't work:", 15, semi: true));
        body.AddRange(ev.Blk.Concat(ev.Bad).Select(s => Item(s, Pal.Bad)));
        body.AddRange(ev.Warn.Select(s => Item(s, Pal.Warn)));
        body.AddRange(ev.Info.Concat(ev.Note).Select(s => Item(s, Pal.Mute)));
        if (!blocked && !problems && ev.Warn.Count == 0) body.Add(T("No problems found.", 14, Pal.Mute));
        var buttons = blocked ? new[] { new DialogButton("Close", true) }
            : [new DialogButton("Cancel"), new DialogButton(problems ? "Do it anyway" : ev.Title.StartsWith("Add") ? "Add cable" : "Save", true)];
        var (i, chk, _) = await Show(owner, ev.Title, body, buttons, blocked ? null : "This is how it's actually plugged in (not a guess)");
        return (!blocked && i == 1, chk);
    }
}
