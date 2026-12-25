using System.Windows.Controls;

namespace IntExt.App;

/// <summary>
/// Menu A nella finestra: ogni menu del tasto destro segue le cinque fasce; le schede di navigazione hanno il loro menu
/// (apri, pagina iniziale, modifica la pagina).
/// </summary>
public partial class MainWindow
{
    private void SetupMenuGrammar()
    {
        MenuGrammar.Extend(this, menu =>
        {
            AddPageEditItems(menu);
            AddTutorialItem(menu);
        });
        foreach (var (name, label) in Preferences.Pages)
            if (FindName(name) is RadioButton tab) AttachTabMenu(tab, name, label);
    }

    /// <summary>In ogni tasto destro della finestra: Modalità modifica e layout pronti della pagina aperta.</summary>
    private void AddPageEditItems(ContextMenu menu)
    {
        const string edit = "Modifica questa pagina", leave = "Esci dalla Modalità modifica";
        if (MenuGrammar.Has(menu, edit) || MenuGrammar.Has(menu, leave) || MenuGrammar.Has(menu, "Modifica la pagina") || CurrentNav() is not { } nav) return;
        menu.Items.Add(MenuGrammar.Item(_editing ? leave : edit, ToggleEditMode, MenuBand.Customize, Shortcuts.MenuText("edit")));
        var current = _editing ? _editWorking.Preset : _settings.PageEdits.GetValueOrDefault(nav)?.Preset;
        var presets = MenuGrammar.Sub("Layout pronto", MenuBand.Page);
        var source = PresetMenu(current, SetPagePreset);
        foreach (var item in source.Items.Cast<object>().ToList())
        {
            source.Items.Remove(item);
            presets.Items.Add(item);
        }
        menu.Items.Add(presets);

        var density = MenuGrammar.Sub("Densità delle tabelle", MenuBand.Page);
        var currentDensity = _settings.PageEdits.GetValueOrDefault(nav)?.Density;
        density.Items.Add(MenuGrammar.Check("Come in Accessibilità", currentDensity is null, _ => SetPageDensity(null)));
        foreach (var (id, name) in PageEditor.Densities)
        {
            var d = id;
            density.Items.Add(MenuGrammar.Check(name, currentDensity == id, _ => SetPageDensity(d)));
        }
        menu.Items.Add(density);

        var units = MenuGrammar.Sub("Unità e orari (tutta l'app)", MenuBand.Page);
        units.Items.Add(MenuGrammar.Check("Byte in base 1000 (kB, MB)", _settings.ByteUnits == "decimal",
            on => SetUnits(() => _settings.ByteUnits = on ? "decimal" : "binary")));
        units.Items.Add(MenuGrammar.Check("Velocità in bit al secondo (Mbit/s)", _settings.RatesInBits,
            on => SetUnits(() => _settings.RatesInBits = on)));
        units.Items.Add(MenuGrammar.Check("Temperature in °F", _settings.TemperatureUnit == "F",
            on => SetUnits(() => _settings.TemperatureUnit = on ? "F" : "C")));
        units.Items.Add(MenuGrammar.Check("Orari come «oggi 14:32»", _settings.TimeStyle == "day",
            on => SetUnits(() => _settings.TimeStyle = on ? "day" : "date")));
        menu.Items.Add(units);
    }

    /// <summary>Densità delle tabelle della pagina aperta.</summary>
    private void SetPageDensity(string? density)
    {
        if (CurrentNav() is not { } nav || CurrentPage() is not { } page) return;
        var edit = _editing ? _editWorking : _settings.PageEdits.GetValueOrDefault(nav)?.Clone() ?? new PageEdit();
        edit.Density = density;
        if (!_editing) StorePageEdit(nav, edit);
        _editedPages.Add(page);
        PageEditor.Apply(page, edit);
    }

    /// <summary>Unità e orari dal tasto destro: le stesse scelte di Impostazioni › Generale, valgono subito.</summary>
    private void SetUnits(Action change)
    {
        change();
        _settings.Save();
        DisplayUnits.Apply(_settings);
        ChartLooks.RedrawAll();
    }

    private void AttachTabMenu(RadioButton tab, string name, string label)
    {
        tab.ContextMenu = new ContextMenu();
        tab.ContextMenuOpening += (_, _) =>
        {
            var menu = tab.ContextMenu;
            menu.Items.Clear();
            menu.Items.Add(MenuGrammar.Item($"Apri {label}", () => tab.IsChecked = true, bold: true));
            menu.Items.Add(StartPageChoice.Item(_settings, name));
            AddTabCustomItems(menu, tab, name, label);
            if (IntExt.Core.Help.Tutorials.ForPage(name) is { } tutorial)
                menu.Items.Add(MenuGrammar.Item(TutorialMenuHeader, () => StartTutorial(tutorial.Id), MenuBand.Customize));
            menu.Items.Add(MenuGrammar.Item(_editing && _editNav == name ? "Esci dalla Modalità modifica" : "Modifica la pagina", () =>
            {
                tab.IsChecked = true;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { if (!_editing) StartEdit(); else if (_editNav == name) FinishEdit(save: true); });
            }, MenuBand.Customize, Shortcuts.MenuText("edit")));
            MenuGrammar.Normalize(menu);
        };
    }
}
