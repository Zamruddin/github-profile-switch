using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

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
        var message = (TextBlock)win.FindName("Message");
        ((TextBlock)win.FindName("Intro")).Text =
            "Projects in these folders always use " + profile.Label + ", wherever the roller is set.";
        var changed = false;
        Action fill = () => list.ItemsSource = profile.Folders.ToList();
        fill();

        list.SelectionChanged += (s, e) => remove.IsEnabled = list.SelectedItem != null;
        ((Button)win.FindName("Done")).Click += (s, e) => win.Close();
        remove.Click += (s, e) =>
        {
            profile.Folders.Remove((string)list.SelectedItem);
            changed = true;
            fill();
        };
        ((Button)win.FindName("Add")).Click += (s, e) =>
        {
            using (var pick = new Forms.FolderBrowserDialog { Description = "Choose a project, or a folder that holds projects." })
            {
                if (pick.ShowDialog() != Forms.DialogResult.OK) return;
                var before = Folders.Link(all, profile, pick.SelectedPath);
                message.Text = before != null ? "Moved here from " + before.Label + "." : "";
                changed = true;
                fill();
            }
        };
        win.ShowDialog();
        return changed;
    }
}
