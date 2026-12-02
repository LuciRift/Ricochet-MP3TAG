using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Ricochet.Mp3Tag.Core.Actions;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Services;
using Ricochet.Mp3Tag.Views.Controls;

namespace Ricochet.Mp3Tag.Views.Sheets;

/// <summary>
/// Actions: groups of tag changes run in one go. The manager edits groups
/// and their actions side by side in one sheet; Quick runs one action once.
/// </summary>
internal static class ActionSheets
{
    public static ActionServices Services(MainWindow w) => new()
    {
        Covers = CoverProcessor.Instance,
        ExportTemplate = name =>
        {
            var path = Path.Combine(AppPaths.Export, name.EndsWith(".mte", StringComparison.OrdinalIgnoreCase) ? name : name + ".mte");
            return File.Exists(path) ? ActionRunner.ReadText(path) : null;
        },
        Playlists = w.Vm.Settings.Playlists,
        ExportWriteBom = w.Vm.Settings.Export.WriteBom,
    };

    public static async Task RunGroupAsync(MainWindow w, ActionGroup group) =>
        await RunAsync(w, group.Actions.Where(a => a.Enabled).ToList(), group.DisplayName);

    private static async Task RunAsync(MainWindow w, IReadOnlyList<ActionItem> actions, string name)
    {
        var files = w.Vm.Selected;
        if (files.Count == 0)
        {
            await w.Dialogs.MessageAsync("ACTIONS", "Select files first", "Select the files to run the action on.");
            return;
        }
        var services = Services(w);
        await w.Vm.OperateAsync(name, "changed", files, (p, c) => ActionRunner.Run(w.Vm.Session, files, actions, services, name, p, c));
        if (services.Written.Count > 0) w.Vm.Message += " · wrote " + string.Join(", ", services.Written.Select(Path.GetFileName));
    }

    public static async Task QuickAsync(MainWindow w)
    {
        var kinds = ActionCatalog.All;
        var picker = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var spec in kinds) picker.Items.Add(spec.Name);
        var last = w.Vm.Settings.Histories.TryGetValue("QuickAction", out var h) && h.Count > 0 ? h[0] : nameof(ActionKind.Replace);
        var index = Math.Max(0, Array.FindIndex(kinds, k => k.Kind.ToString() == last));
        var editorHost = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        ActionItem current = ActionCatalog.Create(kinds[index].Kind);
        void Pick()
        {
            current = ActionCatalog.Create(kinds[Math.Max(0, picker.SelectedIndex)].Kind);
            editorHost.Content = Editor(current, null);
        }
        picker.SelectionChanged += (_, _) => Pick();
        picker.SelectedIndex = index;
        Pick();
        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(Dialogs.Field("Action", picker));
        body.Children.Add(new ScrollViewer { Content = editorHost, MaxHeight = 460 });
        var count = w.Vm.Selected.Count;
        if (await w.Dialogs.ShowAsync(new SheetSpec("ACTIONS (QUICK)", $"Run one action on {(count == 1 ? "1 file" : count + " files")}", body,
            ("Cancel", "SecondaryButton"), ("Run", "PrimaryButton")) { Width = 620 }) != 1)
        {
            return;
        }
        SettingsStore.Remember(w.Vm.Settings, "QuickAction", current.Kind.ToString());
        w.Vm.SaveSettings();
        await RunAsync(w, [current], ActionCatalog.Spec(current.Kind).Name);
    }

    public static async Task ManageAsync(MainWindow w)
    {
        var groups = ActionStore.Load(AppPaths.Actions);
        var groupList = new ListView { SelectionMode = ListViewSelectionMode.Single, Height = 380 };
        var actionList = new ListView { SelectionMode = ListViewSelectionMode.Single, Height = 330, CanReorderItems = false };
        var groupName = Dialogs.TextField(string.Empty, "Group name; # makes submenus, & an access key");
        var groupEnabled = new CheckBox { Content = "Show in the Actions menu" };
        var editorHost = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var loading = false;

        ActionGroup? Group() => groupList.SelectedIndex >= 0 && groupList.SelectedIndex < groups.Count ? groups[groupList.SelectedIndex] : null;
        ActionItem? Action() => Group() is { } g && actionList.SelectedIndex >= 0 && actionList.SelectedIndex < g.Actions.Count ? g.Actions[actionList.SelectedIndex] : null;

        void FillGroups(int select)
        {
            loading = true;
            groupList.Items.Clear();
            foreach (var g in groups) groupList.Items.Add(Row(g.Name.Replace("#", " › "), g.Enabled));
            loading = false;
            groupList.SelectedIndex = groups.Count == 0 ? -1 : Math.Clamp(select, 0, groups.Count - 1);
            FillActions(0);
        }
        void FillActions(int select)
        {
            loading = true;
            actionList.Items.Clear();
            var g = Group();
            groupName.IsEnabled = groupEnabled.IsEnabled = g is not null;
            groupName.Text = g?.Name ?? string.Empty;
            groupEnabled.IsChecked = g?.Enabled ?? false;
            if (g is not null)
            {
                foreach (var a in g.Actions) actionList.Items.Add(Row(a.Describe(), a.Enabled));
            }
            loading = false;
            actionList.SelectedIndex = g is null || g.Actions.Count == 0 ? -1 : Math.Clamp(select, 0, g.Actions.Count - 1);
            ShowEditor();
        }
        void ShowEditor()
        {
            var a = Action();
            editorHost.Content = a is null
                ? Dialogs.Hint(Group() is null ? "Create a group to start." : "Add an action to this group.")
                : Editor(a, () =>
                {
                    // Keep the list line in step with the edit.
                    var i = actionList.SelectedIndex;
                    if (i >= 0 && i < actionList.Items.Count) actionList.Items[i] = Row(a.Describe(), a.Enabled);
                    actionList.SelectedIndex = i;
                });
        }
        groupList.SelectionChanged += (_, _) =>
        {
            if (!loading) FillActions(0);
        };
        actionList.SelectionChanged += (_, _) =>
        {
            if (!loading) ShowEditor();
        };
        groupName.TextChanged += (_, _) =>
        {
            if (loading || Group() is not { } g) return;
            g.Name = groupName.Text;
            var i = groupList.SelectedIndex;
            loading = true;
            groupList.Items[i] = Row(g.Name.Replace("#", " › "), g.Enabled);
            groupList.SelectedIndex = i;
            loading = false;
        };
        groupEnabled.Click += (_, _) =>
        {
            if (Group() is { } g) g.Enabled = groupEnabled.IsChecked == true;
        };

        // Group buttons.
        var groupButtons = Buttons(
            ("", "New group", () =>
            {
                groups.Add(new ActionGroup { Name = "New action group" });
                FillGroups(groups.Count - 1);
            }),
            ("", "Duplicate group", () =>
            {
                if (Group() is not { } g) return;
                var copy = g.Clone();
                copy.Name += " (copy)";
                groups.Insert(groupList.SelectedIndex + 1, copy);
                FillGroups(groupList.SelectedIndex + 1);
            }),
            ("", "Delete group", () =>
            {
                var i = groupList.SelectedIndex;
                if (i < 0) return;
                groups.RemoveAt(i);
                FillGroups(i);
            }),
            ("", "Move up", () => Move(groups, groupList.SelectedIndex, -1, FillGroups)),
            ("", "Move down", () => Move(groups, groupList.SelectedIndex, 1, FillGroups)));
        var import = new PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = "Import…" };
        import.Click += async (_, _) =>
        {
            var path = await w.Pickers.OpenFileAsync([".json", ".mta"]);
            if (path is null) return;
            var group = ActionStore.ImportGroup(ActionRunner.ReadText(path));
            if (group is null) return;
            groups.Add(group);
            FillGroups(groups.Count - 1);
        };
        var export = new PillButton { Style = Dialogs.FindStyle("GhostButtonSmall"), Content = "Export…" };
        export.Click += async (_, _) =>
        {
            if (Group() is not { } g) return;
            var path = await w.Pickers.SaveFileAsync(g.DisplayName + ".json");
            if (path is not null) await File.WriteAllTextAsync(path, ActionStore.ExportGroup(g));
        };
        groupButtons.Children.Add(import);
        groupButtons.Children.Add(export);

        // Action buttons.
        var add = new PillButton { Style = Dialogs.FindStyle("SecondaryButtonSmall"), Content = "Add action" };
        var addMenu = new MenuFlyout();
        foreach (var spec in ActionCatalog.All)
        {
            var item = new MenuFlyoutItem { Text = spec.Name };
            ToolTipService.SetToolTip(item, spec.Description);
            item.Click += (_, _) =>
            {
                if (Group() is not { } g) return;
                g.Actions.Add(ActionCatalog.Create(spec.Kind));
                FillActions(g.Actions.Count - 1);
            };
            addMenu.Items.Add(item);
        }
        add.Flyout = addMenu;
        var actionButtons = Buttons(
            ("", "Delete action", () =>
            {
                if (Group() is not { } g || actionList.SelectedIndex < 0) return;
                var i = actionList.SelectedIndex;
                g.Actions.RemoveAt(i);
                FillActions(i);
            }),
            ("", "Duplicate action", () =>
            {
                if (Group() is not { } g || Action() is not { } a) return;
                g.Actions.Insert(actionList.SelectedIndex + 1, a.Clone());
                FillActions(actionList.SelectedIndex + 1);
            }),
            ("", "Move up", () =>
            {
                if (Group() is { } g) Move(g.Actions, actionList.SelectedIndex, -1, FillActions);
            }),
            ("", "Move down", () =>
            {
                if (Group() is { } g) Move(g.Actions, actionList.SelectedIndex, 1, FillActions);
            }));
        actionButtons.Children.Insert(0, add);

        var groupsPane = new StackPanel { Spacing = 10 };
        groupsPane.Children.Add(Dialogs.Label("Action groups"));
        groupsPane.Children.Add(Inset(groupList));
        groupsPane.Children.Add(groupButtons);

        var actionsPane = new StackPanel { Spacing = 10 };
        actionsPane.Children.Add(Dialogs.Field("Name", groupName));
        actionsPane.Children.Add(groupEnabled);
        actionsPane.Children.Add(Inset(actionList));
        actionsPane.Children.Add(actionButtons);

        var editorPane = new StackPanel { Spacing = 10 };
        editorPane.Children.Add(Dialogs.Label("Action"));
        editorPane.Children.Add(new ScrollViewer { Content = editorHost, Height = 440 });

        var body = new Grid { ColumnSpacing = 20 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        body.Children.Add(groupsPane);
        Grid.SetColumn(actionsPane, 1);
        body.Children.Add(actionsPane);
        Grid.SetColumn(editorPane, 2);
        body.Children.Add(editorPane);
        FillGroups(0);

        var count = w.Vm.Selected.Count;
        var pick = await w.Dialogs.ShowAsync(new SheetSpec("ACTIONS", "Action groups", body,
            ("Close", "SecondaryButton"), (count == 0 ? "Run (select files first)" : $"Run on {(count == 1 ? "1 file" : count + " files")}", "PrimaryButton"))
        {
            Width = 1060,
            FooterLeft = Dialogs.Hint("Changes are kept when the sheet closes. Groups are stored in the data folder's actions.json."),
        });
        try
        {
            ActionStore.Save(AppPaths.Actions, groups);
        }
        catch (IOException error)
        {
            w.Vm.Message = "Actions could not be saved: " + error.Message;
        }
        w.FillActionsMenu();
        if (pick == 1 && Group() is { } chosen) await RunGroupAsync(w, chosen);
    }

    private static void Move<T>(List<T> list, int index, int delta, Action<int> refill)
    {
        var target = index + delta;
        if (index < 0 || target < 0 || target >= list.Count) return;
        (list[index], list[target]) = (list[target], list[index]);
        refill(target);
    }

    private static GlassPanel Inset(FrameworkElement content) =>
        new() { Style = Dialogs.FindStyle("InsetPanel"), Padding = new Thickness(4), Content = content };

    private static StackPanel Buttons(params (string Glyph, string Tip, Action Run)[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (glyph, tip, run) in buttons)
        {
            var b = new PillButton { Style = Dialogs.FindStyle("IconButtonSmall"), Content = new FontIcon { Glyph = glyph, FontSize = 12 } };
            ToolTipService.SetToolTip(b, tip);
            AutomationPropertiesHelper.SetName(b, tip);
            b.Click += (_, _) => run();
            row.Children.Add(b);
        }
        return row;
    }

    private static TextBlock Row(string text, bool enabled) => new()
    {
        Text = text,
        FontSize = 12.5,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Foreground = Dialogs.Find(enabled ? "FgBrush" : "Fg3Brush"),
    };

    /// <summary>The editor for one action, built from its parameter schema.</summary>
    public static FrameworkElement Editor(ActionItem action, Action? changed)
    {
        var spec = ActionCatalog.Spec(action.Kind);
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock { Style = Dialogs.FindStyle("CardTitleText"), Text = spec.Name });
        panel.Children.Add(Dialogs.Hint(spec.Description));
        var enabled = new CheckBox { Content = "Enabled", IsChecked = action.Enabled };
        enabled.Click += (_, _) =>
        {
            action.Enabled = enabled.IsChecked == true;
            changed?.Invoke();
        };
        if (changed is not null) panel.Children.Add(enabled);
        foreach (var p in spec.Params)
        {
            var value = action.Get(p.Key);
            void SetValue(string v)
            {
                action.Params[p.Key] = v;
                changed?.Invoke();
            }
            FrameworkElement control;
            switch (p.Kind)
            {
                case ParamKind.Bool:
                    {
                        var box = new CheckBox { Content = p.Label, IsChecked = value is "1" or "true" or "True" };
                        box.Click += (_, _) => SetValue(box.IsChecked == true ? "1" : "0");
                        panel.Children.Add(box);
                        if (p.Hint is not null) panel.Children.Add(Dialogs.Hint(p.Hint));
                        continue;
                    }
                case ParamKind.Choice:
                    {
                        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
                        foreach (var c in p.Choices ?? []) box.Items.Add(c);
                        box.SelectedItem = (p.Choices ?? []).Contains(value) ? value : (p.Choices ?? []).FirstOrDefault();
                        box.SelectionChanged += (_, _) => SetValue(box.SelectedItem as string ?? string.Empty);
                        control = box;
                        break;
                    }
                case ParamKind.Number:
                    {
                        var box = new NumberBox
                        {
                            Value = int.TryParse(value, out var n) ? n : 0,
                            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                            HorizontalAlignment = HorizontalAlignment.Left,
                            Width = 140,
                        };
                        box.ValueChanged += (_, _) => SetValue(double.IsNaN(box.Value) ? "0" : ((int)box.Value).ToString(System.Globalization.CultureInfo.InvariantCulture));
                        control = box;
                        break;
                    }
                case ParamKind.Field:
                    {
                        var box = new ComboBox { IsEditable = true, HorizontalAlignment = HorizontalAlignment.Stretch };
                        foreach (var f in SheetParts.CommonFields) box.Items.Add(f.ToUpperInvariant());
                        box.Items.Add("_FILENAME");
                        box.Text = value;
                        box.TextSubmitted += (_, _) => SetValue(box.Text);
                        box.KeyUp += (_, _) => SetValue(box.Text);
                        box.SelectionChanged += (_, _) =>
                        {
                            if (box.SelectedItem is string s) SetValue(s);
                        };
                        control = box;
                        break;
                    }
                case ParamKind.FormatString:
                case ParamKind.MatchingPattern:
                    {
                        var box = new ComboBox { IsEditable = true, HorizontalAlignment = HorizontalAlignment.Stretch, FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["MonoFont"] };
                        box.Text = value;
                        box.TextSubmitted += (_, _) => SetValue(box.Text);
                        box.KeyUp += (_, _) => SetValue(box.Text);
                        control = SheetParts.WithHelper(box, p.Kind == ParamKind.MatchingPattern);
                        box.SelectionChanged += (_, _) => SetValue(box.Text);
                        break;
                    }
                default:
                    {
                        var box = Dialogs.TextField(value, string.Empty, mono: p.Kind == ParamKind.Fields);
                        box.TextChanged += (_, _) => SetValue(box.Text);
                        control = box;
                        break;
                    }
            }
            panel.Children.Add(Dialogs.Field(p.Label, control, p.Hint));
        }
        return panel;
    }
}
