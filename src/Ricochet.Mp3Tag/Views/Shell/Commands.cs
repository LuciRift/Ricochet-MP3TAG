using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Ricochet.Mp3Tag.Services;
using Ricochet.Mp3Tag.Views.Sheets;
using Windows.System;
using Launcher = Ricochet.Mp3Tag.Services.Launcher;

namespace Ricochet.Mp3Tag.Views.Shell;

/// <summary>
/// The menus the menu bar, the command bar and the rail share: Convert,
/// Actions, Tag sources and Export.
/// </summary>
/// <remarks>
/// Each is written once and filled into whichever menu shows it. Only the
/// menu bar registers the keyboard shortcuts (<c>keys: true</c>); the other
/// copies show the same key as text, so a shortcut never fires twice.
/// </remarks>
internal static class Commands
{
    public static KeyboardAccelerator Key(VirtualKey key, VirtualKeyModifiers modifiers = VirtualKeyModifiers.None) =>
        new() { Key = key, Modifiers = modifiers };

    public static MenuFlyoutItem Item(string text, Action run, KeyboardAccelerator? accelerator = null, string? keyText = null, string? glyph = null)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => run();
        if (accelerator is not null) item.KeyboardAccelerators.Add(accelerator);
        if (keyText is not null) item.KeyboardAcceleratorTextOverride = keyText;
        if (glyph is not null) item.Icon = new FontIcon { Glyph = glyph };
        return item;
    }

    public static MenuFlyoutItem ItemAsync(string text, Func<Task> run, KeyboardAccelerator? accelerator = null, string? keyText = null, string? glyph = null) =>
        Item(text, () => _ = run(), accelerator, keyText, glyph);

    /// <summary>An item with its shortcut: registered when <paramref name="keys"/>
    /// is true, shown as text otherwise.</summary>
    private static MenuFlyoutItem Keyed(string text, Func<Task> run, bool keys, VirtualKey key, VirtualKeyModifiers modifiers, string keyText) =>
        keys ? ItemAsync(text, run, Key(key, modifiers)) : ItemAsync(text, run, keyText: keyText);

    public static void FillConvert(IList<MenuFlyoutItemBase> items, MainWindow w, bool keys)
    {
        const VirtualKeyModifiers A = VirtualKeyModifiers.Menu;
        items.Clear();
        items.Add(Keyed("Tag - Filename…", () => ConverterSheets.TagToFilenameAsync(w), keys, VirtualKey.Number1, A, "Alt+1"));
        items.Add(Keyed("Filename - Tag…", () => ConverterSheets.FilenameToTagAsync(w), keys, VirtualKey.Number2, A, "Alt+2"));
        items.Add(Keyed("Filename - Filename…", () => ConverterSheets.FilenameToFilenameAsync(w), keys, VirtualKey.Number3, A, "Alt+3"));
        items.Add(Keyed("Text file - Tag…", () => ConverterSheets.TextToTagAsync(w), keys, VirtualKey.Number4, A, "Alt+4"));
        items.Add(Keyed("Tag - Tag…", () => ConverterSheets.TagToTagAsync(w), keys, VirtualKey.Number5, A, "Alt+5"));
        items.Add(new MenuFlyoutSeparator());
        items.Add(Keyed("Auto-numbering wizard…", () => ConverterSheets.AutoNumberAsync(w), keys, VirtualKey.K, VirtualKeyModifiers.Control, "Ctrl+K"));
    }

    /// <summary>Actions and Quick, then the enabled groups, nested by the
    /// '#' in their names.</summary>
    public static void FillActions(IList<MenuFlyoutItemBase> items, MainWindow w, bool keys)
    {
        const VirtualKeyModifiers A = VirtualKeyModifiers.Menu;
        items.Clear();
        items.Add(Keyed("Actions…", () => ActionSheets.ManageAsync(w), keys, VirtualKey.Number6, A, "Alt+6"));
        items.Add(Keyed("Actions (Quick)…", () => ActionSheets.QuickAsync(w), keys, VirtualKey.Number7, A, "Alt+7"));
        items.Add(new MenuFlyoutSeparator());
        var groups = ActionGroups();
        foreach (var group in groups)
        {
            var target = items;
            foreach (var part in group.MenuPath)
            {
                var name = part.Replace("&", string.Empty);
                var sub = target.OfType<MenuFlyoutSubItem>().FirstOrDefault(s => s.Text == name);
                if (sub is null)
                {
                    sub = new MenuFlyoutSubItem { Text = name };
                    target.Add(sub);
                }
                target = sub.Items;
            }
            var g = group;
            target.Add(ItemAsync(group.DisplayName, () => ActionSheets.RunGroupAsync(w, g)));
        }
        if (groups.Count == 0) items.Add(new MenuFlyoutItem { Text = "No action groups yet", IsEnabled = false });
    }

    public static List<Core.Actions.ActionGroup> ActionGroups() =>
        Core.Actions.ActionStore.Load(AppPaths.Actions).Where(g => g.Enabled).ToList();

    /// <summary>The built-in sources, then the web source scripts, nested by
    /// the '#' in their names.</summary>
    public static void FillSources(IList<MenuFlyoutItemBase> items, MainWindow w, bool keys)
    {
        items.Clear();
        items.Add(ItemAsync("MusicBrainz", () => SourceSheets.RunAsync(w, SourceSheets.MusicBrainz())));
        items.Add(ItemAsync("Discogs", () => SourceSheets.RunAsync(w, SourceSheets.Discogs(w))));
        items.Add(ItemAsync("freedb (GnuDB)", () => SourceSheets.RunAsync(w, SourceSheets.Freedb(w, local: false))));
        items.Add(Keyed("freedb (local)", () => SourceSheets.RunAsync(w, SourceSheets.Freedb(w, local: true)), keys, VirtualKey.L, VirtualKeyModifiers.Control, "Ctrl+L"));
        var scripts = SourceSheets.LoadScripts();
        if (scripts.Count > 0) items.Add(new MenuFlyoutSeparator());
        foreach (var def in scripts)
        {
            var target = items;
            var parts = def.Name.Split('#');
            foreach (var part in parts[..^1])
            {
                var sub = target.OfType<MenuFlyoutSubItem>().FirstOrDefault(s => s.Text == part);
                if (sub is null)
                {
                    sub = new MenuFlyoutSubItem { Text = part };
                    target.Add(sub);
                }
                target = sub.Items;
            }
            var d = def;
            target.Add(ItemAsync(parts[^1], () => SourceSheets.RunAsync(w, SourceSheets.Script(d))));
        }
        items.Add(new MenuFlyoutSeparator());
        items.Add(Item("Open the sources folder", () => Launcher.Open(AppPaths.Sources)));
        items.Add(Item("Reload sources", w.FillSourcesMenu));
    }

    public static void FillExport(IList<MenuFlyoutItemBase> items, MainWindow w)
    {
        items.Clear();
        items.Add(ItemAsync("Export…", () => ExportSheets.ExportAsync(w), keyText: "Ctrl+E"));
        items.Add(ItemAsync("Create playlist…", () => ExportSheets.PlaylistAsync(w), keyText: "Ctrl+Shift+P"));
    }
}
