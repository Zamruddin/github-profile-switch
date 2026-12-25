using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

public class FolderRow
{
    public string Path { get; set; }
    public string Name { get { var n = System.IO.Path.GetFileName(Path.TrimEnd('\\')); return n == "" ? Path : n; } }
    public override string ToString() { return Path; } // what screen readers say
}

// Edits the folders linked to one profile. Returns true if anything changed.
public static class FoldersDialog
{
    public static bool Show(Window owner, List<Profile> all, Profile profile)
    {
        var win = (Window)App.LoadXaml("folders.xaml");
        win.Owner = owner;
        win.Title = "Folders for " + profile.Label;
        var list = (ListBox)win.FindName("List");
        var remove = (Button)win.FindName("Remove");
        var drop = (Border)win.FindName("Drop");
        ((TextBlock)win.FindName("Intro")).Text =
            "Projects in these folders always use " + profile.Label + ", wherever the roller is set.";
        var changed = false;

        Action fill = () =>
        {
            list.ItemsSource = profile.Folders.OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).Select(f => new FolderRow { Path = f }).ToList();
            ((StackPanel)win.FindName("Empty")).Visibility = profile.Folders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        Action<IEnumerable<string>> add = folders =>
        {
            var moved = new List<string>();
            foreach (var folder in folders)
            {
                var before = Folders.Link(all, profile, folder);
                if (before != null) moved.Add(new FolderRow { Path = folder }.Name + " moved here from " + before.Label + ".");
                changed = true;
            }
            ((TextBlock)win.FindName("Message")).Text = string.Join(" ", moved);
            fill();
        };
        Action removeSelected = () =>
        {
            if (list.SelectedItems.Count == 0) return;
            foreach (FolderRow row in list.SelectedItems) profile.Folders.Remove(row.Path);
            changed = true;
            fill();
        };
        Action<bool> highlight = on =>
        {
            drop.BorderBrush = new SolidColorBrush(on ? Color.FromRgb(0x25, 0x63, 0xC9) : Color.FromRgb(0x7C, 0x87, 0x8E));
            drop.Background = new SolidColorBrush(on ? Color.FromRgb(0xE3, 0xEC, 0xFA) : Color.FromRgb(0xF3, 0xF5, 0xF6));
        };

        list.SelectionChanged += (s, e) => remove.IsEnabled = list.SelectedItem != null;
        list.KeyDown += (s, e) => { if (e.Key == Key.Delete) removeSelected(); };
        remove.Click += (s, e) => removeSelected();
        ((Button)win.FindName("Done")).Click += (s, e) => win.Close();
        ((Button)win.FindName("Add")).Click += (s, e) =>
            add(FolderPicker.Pick(new WindowInteropHelper(win).Handle, "Choose folders for " + profile.Label));

        win.PreviewDragOver += (s, e) =>
        {
            var ok = Dropped(e).Any();
            e.Effects = ok ? DragDropEffects.Link & e.AllowedEffects : DragDropEffects.None;
            if (ok && e.Effects == DragDropEffects.None) e.Effects = DragDropEffects.Copy & e.AllowedEffects;
            highlight(ok);
            e.Handled = true;
        };
        win.PreviewDragLeave += (s, e) => highlight(false);
        win.PreviewDrop += (s, e) =>
        {
            highlight(false);
            add(Dropped(e));
            e.Handled = true;
        };
        fill();
        win.ShowDialog();
        return changed;
    }

    static List<string> Dropped(DragEventArgs e)
    {
        return ((e.Data.GetData(DataFormats.FileDrop) as string[]) ?? new string[0]).Where(Directory.Exists).ToList();
    }
}
