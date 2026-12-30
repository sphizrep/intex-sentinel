using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using IntExt.Core;
using IntExt.Core.Preferences;
using static IntExt.App.UiParts;
using Forms = System.Windows.Forms;

namespace IntExt.App;

/// <summary>
/// Mini pannello dall'icona vicino all'orologio (1.2.5): un clic sinistro sull'icona mostra i numeri essenziali senza aprire
/// la dashboard. Stato della protezione e pulsanti «Apri dashboard» e «Avvisi» sempre; fino a sei valori scelti dal menu «⋯»
/// (le prime tre voci come riquadri, le altre come righe). Si chiude cliccando altrove o con Esc.
/// Vive solo mentre è aperto e non si aggancia a eventi dell'app: legge i valori con un timer, così non resta niente in
/// memoria dopo la chiusura (regole di UiScope).
/// </summary>
internal sealed class TrayPanel : Window
{
    private readonly DashboardModel _model;
    private readonly UiSettings _settings;
    private readonly Action _openDashboard;
    private readonly Action _openAlerts;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly StackPanel _body = new();
    private readonly Ellipse _dot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _state = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<(string Id, TextBlock Value)> _values = new();

    public TrayPanel(DashboardModel model, UiSettings settings, Action openDashboard, Action openAlerts)
    {
        _model = model;
        _settings = settings;
        _openDashboard = openDashboard;
        _openAlerts = openAlerts;
        Title = AppIdentity.DisplayName;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 340;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10000; // fuori schermo finché non si conosce la sua altezza (niente lampo nel posto sbagliato)
        Top = -10000;
        BorderThickness = new Thickness(1);
        SetResourceReference(BackgroundProperty, "AppCardBrush");
        SetResourceReference(BorderBrushProperty, "AppHairlineBrush");

        var header = new DockPanel { LastChildFill = false };
        header.Children.Add(new TextBlock { Text = AppIdentity.DisplayName, FontWeight = FontWeights.Bold, FontSize = 15, VerticalAlignment = VerticalAlignment.Center });
        var more = new Button { Content = "⋯", Padding = new Thickness(8, 0, 8, 2), Margin = new Thickness(8, 0, 0, 0), ToolTip = L.T("tray.choose-what-this-panel-shows") };
        System.Windows.Automation.AutomationProperties.SetName(more, L.T("tray.choose-what-to-show"));
        more.Click += (_, _) => ShowChoices(more);
        DockPanel.SetDock(more, Dock.Right);
        header.Children.Add(more);
        var state = new StackPanel { Orientation = Orientation.Horizontal };
        state.Children.Add(_dot);
        state.Children.Add(_state);
        DockPanel.SetDock(state, Dock.Right);
        header.Children.Add(state);

        var open = Button(L.T("tray.open-dashboard"), () => { Close(); _openDashboard(); }, accent: true);
        open.Margin = new Thickness(0, 0, 8, 0);
        var alerts = Button(L.T("tray.alerts"), () => { Close(); _openAlerts(); });
        alerts.Margin = new Thickness(0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(open);
        buttons.Children.Add(alerts);

        var root = new StackPanel { Margin = new Thickness(18, 16, 18, 18) };
        root.Children.Add(header);
        root.Children.Add(_body);
        root.Children.Add(buttons);
        Content = root;
        ContextMenuOpening += (_, e) => { e.Handled = true; ShowChoices(this); };

        BuildBody();
        Refresh();
        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { PlaceNearCursor(); _timer.Start(); };
        Deactivated += (_, _) => { if (IsVisible) Close(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) => _timer.Stop();
    }

    // ---------------- Contenuto ----------------

    private List<string> Items => TrayPanelItems.Effective(_settings.TrayPanelItems);

    private void BuildBody()
    {
        _body.Children.Clear();
        _values.Clear();
        var items = Items;
        var tiles = items.Take(3).ToList();
        var grid = new Grid { Margin = new Thickness(0, 14, 0, 6) };
        for (var i = 0; i < tiles.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var label = Caption(LabelOf(tiles[i]));
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var value = new TextBlock { FontSize = 19, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
            var stack = new StackPanel();
            stack.Children.Add(label);
            stack.Children.Add(value);
            var tile = new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 9, 8, 9), BorderThickness = new Thickness(1), Child = stack,
                Margin = new Thickness(i == 0 ? 0 : 4, 0, i == tiles.Count - 1 ? 0 : 4, 0), ToolTip = TipOf(tiles[i]),
            };
            tile.SetResourceReference(Border.BackgroundProperty, "AppPageBrush");
            tile.SetResourceReference(Border.BorderBrushProperty, "AppHairlineBrush");
            grid.Children.Add(At(tile, 0, i));
            _values.Add((tiles[i], value));
        }
        _body.Children.Add(grid);
        foreach (var id in items.Skip(3))
        {
            var row = new DockPanel { Margin = new Thickness(0, 7, 0, 0), ToolTip = TipOf(id) };
            var value = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold };
            DockPanel.SetDock(value, Dock.Right);
            row.Children.Add(value);
            var label = new TextBlock { Text = LabelOf(id), FontSize = 14 };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            row.Children.Add(label);
            _body.Children.Add(row);
            _values.Add((id, value));
        }
    }

    private static string LabelOf(string id) => TrayPanelItems.All.FirstOrDefault(i => i.Id == id)?.Label ?? id;

    private static string TipOf(string id) => TrayPanelItems.All.FirstOrDefault(i => i.Id == id)?.Tip ?? "";

    private void Refresh()
    {
        var (color, text) = ProtectionStatus.Of(_model.ServiceConnected, _model.Last);
        _dot.Fill = new SolidColorBrush(color);
        _state.Text = text;
        foreach (var (id, block) in _values)
        {
            var (value, tint) = Read(id);
            block.Text = value;
            if (tint is { } c) block.Foreground = new SolidColorBrush(c);
            else block.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        }
    }

    /// <summary>Valore di una voce adesso, con un colore quando conta (temperatura alta, avvisi da leggere).</summary>
    private (string Text, Color? Tint) Read(string id)
    {
        try
        {
            switch (id)
            {
                case "net.now":
                    var sys = SystemPanel.Shared;
                    return ($"↓ {ByteFormat.Rate(sys.NetReceived.Last)} · ↑ {ByteFormat.Rate(sys.NetSent.Last)}", null);
                case "net.blocked":
                    return (_model.Last is { } s ? s.BlockedAttemptsLastDay.ToString("N0") : "—", null);
                case "net.pending":
                    var pending = _model.Last?.Alerts.Count(a => a.Status == IntExt.Core.Ipc.VettedStatus.Pending) ?? 0;
                    return (pending.ToString(), pending > 0 ? AlertColor : null);
                case "alerts.unread":
                    var fresh = AlertLog.Shared.CountSince(_settings.AlertsSeenAt);
                    return (fresh > 99 ? "99+" : fresh.ToString(), fresh > 0 ? WarnColor : null);
                case "sys.temp":
                    var v = MyPage.Resolve(id)?.Read();
                    return (v?.Text ?? "—", v?.Text is null or "—" ? null : v.Color);
                default:
                    return (MyPage.Resolve(id)?.Read()?.Text ?? "—", null);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException)
        {
            return ("—", null); // una lettura non disponibile non deve chiudere il pannello
        }
    }

    // ---------------- Scelta delle voci ----------------

    private void ShowChoices(UIElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var current = Items;
        menu.Items.Add(new MenuItem { Header = L.T("tray.what-to-show-up-to-first", TrayPanelItems.Max), IsEnabled = false });
        foreach (var item in TrayPanelItems.All)
        {
            var on = current.Contains(item.Id);
            var entry = new MenuItem { Header = item.Label, IsCheckable = true, IsChecked = on, StaysOpenOnClick = true, ToolTip = item.Tip };
            if (!on && current.Count >= TrayPanelItems.Max) { entry.IsEnabled = false; entry.ToolTip = L.T("tray.items-at-most-remove-one-first", TrayPanelItems.Max); }
            if (on && current.Count == 1) { entry.IsEnabled = false; entry.ToolTip = L.T("tray.at-least-one-has-to-stay"); }
            var id = item.Id;
            entry.Click += (_, _) =>
            {
                if (TrayPanelItems.Toggle(_settings.TrayPanelItems, id, entry.IsChecked) is not { } next) return;
                _settings.TrayPanelItems = next;
                _settings.Save();
                menu.IsOpen = false;
                BuildBody();
                Refresh();
            };
            menu.Items.Add(entry);
        }
        menu.Items.Add(new Separator());
        var reset = new MenuItem { Header = L.T("tray.restore-default-items") };
        reset.Click += (_, _) =>
        {
            _settings.TrayPanelItems = new();
            _settings.Save();
            BuildBody();
            Refresh();
        };
        menu.Items.Add(reset);
        menu.IsOpen = true;
    }

    // ---------------- Posizione ----------------

    /// <summary>Vicino al puntatore (cioè all'icona), dentro l'area di lavoro dello schermo, sopra o sotto la barra delle applicazioni.</summary>
    private void PlaceNearCursor()
    {
        if (PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;
        var m = target.TransformFromDevice;
        var cursor = Forms.Cursor.Position;
        var area = Forms.Screen.FromPoint(cursor).WorkingArea;
        var topLeft = m.Transform(new Point(area.Left, area.Top));
        var bottomRight = m.Transform(new Point(area.Right, area.Bottom));
        var at = m.Transform(new Point(cursor.X, cursor.Y));
        const double gap = 10;
        Left = Math.Clamp(at.X - ActualWidth / 2, topLeft.X + gap, Math.Max(topLeft.X + gap, bottomRight.X - ActualWidth - gap));
        Top = at.Y > (topLeft.Y + bottomRight.Y) / 2 ? bottomRight.Y - ActualHeight - gap : topLeft.Y + gap;
        Activate();
    }
}
