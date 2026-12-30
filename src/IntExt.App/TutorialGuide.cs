using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using IntExt.Core.Help;

namespace IntExt.App;

/// <summary>
/// Il riquadro dei tutorial guidati: sobrio, senza schermo scurito né animazioni, si mette accanto all'elemento di cui parla
/// (sotto, sopra o dentro, dove c'è posto) e lo segue se la pagina si muove. Avanti, Indietro, Salta; nei passi «prova tu»
/// avanza da solo quando l'elemento viene premuto davvero. Vive su un livello trasparente sopra la finestra: tutto ciò che
/// sta sotto resta usabile. I passi sono dati (<see cref="Tutorials"/>): qui non c'è nulla che conosca le singole pagine.
/// </summary>
internal sealed class TutorialGuide
{
    private const double PanelWidth = 340;
    private const double Gap = 12;
    private const double Edge = 8;

    private readonly Grid _root;
    private readonly Func<TutorialAnchor, FrameworkElement?> _resolve;
    private readonly Action<string> _openNav;
    private readonly Func<string?> _currentNav;

    private readonly Canvas _layer = new() { ClipToBounds = true, Visibility = Visibility.Collapsed };
    private readonly Border _ring = new() { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(6), IsHitTestVisible = false, SnapsToDevicePixels = true };
    private readonly Border _panel = new() { Width = PanelWidth, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 13, 16, 12), SnapsToDevicePixels = true };
    private readonly Grid _panelLayers; // il riquadro con la sua ombra: è questo che si misura e si sposta
    private readonly Canvas _arrow = new() { Width = 16, Height = 9, IsHitTestVisible = false };
    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _count;
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), LineHeight = 20 };
    private readonly TextBlock _hint;
    private readonly TextBlock _absent;
    private readonly TextBlock _termLink = new() { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _termMeaning;
    private readonly Button _back;
    private readonly Button _next;

    private Tutorial? _tutorial;
    private int _index;
    private TutorialAnchor _anchor;
    private FrameworkElement? _target;
    private Action? _detachClick;
    private DispatcherTimer? _retry;
    private int _tries;
    private (Rect? Bounds, Size Layer, double PanelHeight) _placed;
    private bool _placing;

    public TutorialGuide(Grid root, Func<TutorialAnchor, FrameworkElement?> resolve, Action<string> openNav, Func<string?> currentNav)
    {
        _root = root;
        _resolve = resolve;
        _openNav = openNav;
        _currentNav = currentNav;

        _count = UiParts.Caption("");
        _count.Margin = new Thickness(10, 0, 0, 0);
        _count.VerticalAlignment = VerticalAlignment.Bottom;
        _hint = UiParts.Caption(L.T("tutorial-guide.click-highlighted-item-or-press-next"), wrap: true);
        _hint.Margin = new Thickness(0, 6, 0, 0);
        _absent = UiParts.Caption(L.T("tutorial-guide.this-part-isnt-on-screen-right"), wrap: true);
        _absent.Margin = new Thickness(0, 6, 0, 0);
        _absent.Visibility = Visibility.Collapsed;
        _termMeaning = UiParts.Caption("", wrap: true);
        _termMeaning.Margin = new Thickness(0, 4, 0, 0);
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);

        var head = new DockPanel();
        DockPanel.SetDock(_count, Dock.Right);
        head.Children.Add(_count);
        head.Children.Add(_title);

        var skip = new Button { Content = L.T("tutorial-guide.skip"), Padding = new Thickness(8, 4, 8, 4), VerticalAlignment = VerticalAlignment.Center, ToolTip = L.T("tutorial-guide.closes-tutorial-esc-reopen-it-with") };
        skip.Click += (_, _) => Close();
        _back = UiParts.Button(L.T("tutorial-guide.back"), () => Go(_index - 1));
        _next = UiParts.Button(L.T("tutorial-guide.next"), () => Go(_index + 1), accent: true);
        var buttons = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        DockPanel.SetDock(skip, Dock.Left);
        DockPanel.SetDock(_next, Dock.Right);
        DockPanel.SetDock(_back, Dock.Right);
        buttons.Children.Add(skip);
        buttons.Children.Add(_next);
        buttons.Children.Add(_back);

        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(_text);
        stack.Children.Add(_hint);
        stack.Children.Add(_absent);
        stack.Children.Add(_termLink);
        stack.Children.Add(_termMeaning);
        stack.Children.Add(buttons);
        _panel.Child = stack;
        _panel.SetResourceReference(Border.BackgroundProperty, "AppCardBrush");
        _panel.SetResourceReference(Border.BorderBrushProperty, "AppAccentBrush");
        _panelLayers = UiParts.Shadowed(_panel, new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.45, Color = Colors.Black });
        _panel.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
        AutomationProperties.SetName(_panel, "Tutorial");
        _ring.SetResourceReference(Border.BorderBrushProperty, "AppAccentBrush");

        // Freccia: un triangolo pieno del colore del riquadro con i due lati inclinati tracciati, così si fonde con il bordo.
        var fill = new Polygon { Points = [new Point(0, 9), new Point(8, 0), new Point(16, 9)] };
        fill.SetResourceReference(Shape.FillProperty, "AppCardBrush");
        var edge = new Polyline { Points = [new Point(0, 9), new Point(8, 0), new Point(16, 9)], StrokeThickness = 1 };
        edge.SetResourceReference(Shape.StrokeProperty, "AppAccentBrush");
        _arrow.Children.Add(fill);
        _arrow.Children.Add(edge);
        _arrow.RenderTransformOrigin = new Point(0.5, 0.5);

        _layer.Children.Add(_ring);
        _layer.Children.Add(_panelLayers);
        _layer.Children.Add(_arrow);
        Grid.SetRowSpan(_layer, Math.Max(1, root.RowDefinitions.Count));
        Grid.SetColumnSpan(_layer, Math.Max(1, root.ColumnDefinitions.Count));
        Panel.SetZIndex(_layer, 90); // sopra le pagine, sotto la sfumatura d'allarme (che non prende il mouse)
        root.Children.Add(_layer);
        _layer.LayoutUpdated += (_, _) => Follow();
    }

    public bool IsOpen => _tutorial is not null;

    /// <summary>Tutorial aperto e passo attuale (da 0), per il collaudo.</summary>
    public (Tutorial Tutorial, int Index)? Current => _tutorial is { } t ? (t, _index) : null;

    /// <summary>True se l'elemento del passo attuale è stato trovato ed è a schermo.</summary>
    public bool TargetFound => _target is { IsVisible: true };

    public void Start(Tutorial tutorial)
    {
        Close();
        _tutorial = tutorial;
        _layer.Visibility = Visibility.Visible;
        if (tutorial.Page is { } page && _currentNav() != page) _openNav(page);
        Go(0);
    }

    public void Close()
    {
        Detach();
        _tutorial = null;
        _target = null;
        _layer.Visibility = Visibility.Collapsed;
    }

    /// <summary>Va al passo <paramref name="index"/>; oltre l'ultimo il tutorial si chiude.</summary>
    public void Go(int index)
    {
        if (_tutorial is not { } tutorial) return;
        if (index >= tutorial.Steps.Count)
        {
            Close();
            return;
        }
        Detach();
        _index = Math.Max(0, index);
        var step = tutorial.Steps[_index];
        _anchor = TutorialAnchor.Parse(step.Anchor) ?? new TutorialAnchor(TutorialAnchorKind.Page, "");
        if (tutorial.PageAt(_index) is { } page && _currentNav() != page) _openNav(page);

        _title.Text = step.Title;
        _count.Text = L.T("tutorial-guide.text", _index + 1, tutorial.Steps.Count);
        _text.Text = step.Text;
        _hint.Visibility = step.Advance == TutorialAdvance.Click ? Visibility.Visible : Visibility.Collapsed;
        _back.Visibility = _index > 0 ? Visibility.Visible : Visibility.Collapsed;
        _next.Content = _index == tutorial.Steps.Count - 1 ? L.T("tutorial-guide.finish") : L.T("tutorial-guide.next");
        ShowTerm(step.Term);

        _absent.Visibility = Visibility.Collapsed;
        _target = null;
        _tries = 0;
        _placed = default;
        Place(); // subito, in un angolo: il testo si legge anche mentre la pagina si apre
        _layer.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Resolve);
    }

    /// <summary>La voce di glossario del passo: un collegamento che apre la spiegazione dentro il riquadro.</summary>
    private void ShowTerm(string? term)
    {
        _termLink.Inlines.Clear();
        _termMeaning.Visibility = Visibility.Collapsed;
        var entry = term is null ? null : Glossary.Entries.FirstOrDefault(e => e.Term == term);
        if (entry is null)
        {
            _termLink.Visibility = Visibility.Collapsed;
            return;
        }
        var link = new Hyperlink(new Run(L.T("tutorial-guide.what-does-mean", entry.Term))) { ToolTip = L.T("tutorial-guide.from-glossary-settings-guide-and-glossary") };
        link.SetResourceReference(TextElement.ForegroundProperty, "AppAccentBrush");
        link.Click += (_, _) =>
        {
            _termMeaning.Text = entry.Meaning;
            _termMeaning.Visibility = _termMeaning.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        };
        _termLink.Inlines.Add(link);
        _termLink.Visibility = Visibility.Visible;
    }

    /// <summary>Cerca l'elemento del passo; una pagina appena aperta si costruisce dopo, quindi riprova per un paio di secondi.</summary>
    private void Resolve()
    {
        if (_tutorial is not { } tutorial) return;
        var found = _resolve(_anchor);
        if (found is not { IsVisible: true } && _tries++ < 12)
        {
            _retry ??= UiScope.Track(new DispatcherTimer(DispatcherPriority.Background, _layer.Dispatcher) { Interval = TimeSpan.FromMilliseconds(160) });
            _retry.Tick -= RetryTick;
            _retry.Tick += RetryTick;
            _retry.Start();
            return;
        }
        _target = found;
        if (found is not { IsVisible: true })
        {
            _absent.Visibility = Visibility.Visible;
            _placed = default;
            Place();
            return;
        }
        if (_anchor.Kind != TutorialAnchorKind.Page) found.BringIntoView();
        if (tutorial.Steps[_index].Advance == TutorialAdvance.Click) AttachClick(found);
        _placed = default;
        _layer.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Place);
    }

    private void RetryTick(object? sender, EventArgs e)
    {
        _retry?.Stop();
        Resolve();
    }

    /// <summary>Passo «prova tu»: l'uso vero dell'elemento (clic, tastiera) porta al passo seguente.</summary>
    private void AttachClick(FrameworkElement target)
    {
        var index = _index;
        void Advance() => _layer.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_tutorial is not null && _index == index) Go(index + 1);
        });
        switch (target)
        {
            case ToggleButton toggle:
                RoutedEventHandler onChecked = (_, _) => Advance();
                toggle.Checked += onChecked;
                _detachClick = () => toggle.Checked -= onChecked;
                break;
            case ButtonBase button:
                RoutedEventHandler onClick = (_, _) => Advance();
                button.Click += onClick;
                _detachClick = () => button.Click -= onClick;
                break;
            default:
                MouseButtonEventHandler onUp = (_, _) => Advance();
                target.PreviewMouseLeftButtonUp += onUp;
                _detachClick = () => target.PreviewMouseLeftButtonUp -= onUp;
                break;
        }
    }

    private void Detach()
    {
        _retry?.Stop();
        _detachClick?.Invoke();
        _detachClick = null;
    }

    /// <summary>Dove sta adesso l'elemento del passo, nelle coordinate della finestra; null se non c'è o non si vede.</summary>
    private Rect? TargetBounds()
    {
        if (_target is not { IsVisible: true } target || !target.IsDescendantOf(_root)) return null;
        if (target.ActualWidth <= 0 || target.ActualHeight <= 0) return null;
        Rect bounds;
        try
        {
            bounds = target.TransformToAncestor(_root).TransformBounds(new Rect(new Size(target.ActualWidth, target.ActualHeight)));
        }
        catch (InvalidOperationException)
        {
            return null; // l'elemento è uscito dalla finestra mentre si misurava
        }
        bounds.Intersect(new Rect(0, 0, _layer.ActualWidth, _layer.ActualHeight));
        return bounds.IsEmpty || bounds.Width < 2 || bounds.Height < 2 ? null : bounds;
    }

    /// <summary>A ogni cambio di disposizione: se l'elemento si è spostato (scorrimento, finestra ridimensionata) il riquadro lo segue.</summary>
    private void Follow()
    {
        if (_tutorial is null || _placing) return;
        var now = (TargetBounds(), new Size(_layer.ActualWidth, _layer.ActualHeight), _panelLayers.DesiredSize.Height);
        if (now != _placed) Place();
    }

    private void Place()
    {
        if (_tutorial is null || _placing) return;
        _placing = true;
        try
        {
            var layer = new Size(_layer.ActualWidth, _layer.ActualHeight);
            _panelLayers.Measure(new Size(PanelWidth, double.PositiveInfinity));
            var height = _panelLayers.DesiredSize.Height;
            var bounds = TargetBounds();
            double x, y;
            var arrow = 0; // 0 nessuna, 1 in alto (riquadro sotto l'elemento), -1 in basso (riquadro sopra)
            if (bounds is not { } b)
            {
                // Elemento non a schermo (pagina cambiata, parte non presente su questo PC): il testo resta leggibile in basso a destra.
                x = layer.Width - PanelWidth - 20;
                y = layer.Height - height - 48;
                _ring.Visibility = Visibility.Collapsed;
            }
            else if (_anchor.Kind == TutorialAnchorKind.Page)
            {
                x = b.Right - PanelWidth - 16;
                y = b.Top + 12;
                _ring.Visibility = Visibility.Collapsed;
            }
            else
            {
                _ring.Visibility = Visibility.Visible;
                _ring.Width = b.Width + 8;
                _ring.Height = b.Height + 8;
                Canvas.SetLeft(_ring, b.Left - 4);
                Canvas.SetTop(_ring, b.Top - 4);
                if (b.Bottom + Gap + height <= layer.Height - Edge)
                {
                    y = b.Bottom + Gap;
                    arrow = 1;
                }
                else if (b.Top - Gap - height >= Edge)
                {
                    y = b.Top - Gap - height;
                    arrow = -1;
                }
                else
                {
                    y = b.Top + 16; // elemento alto quanto la pagina: il riquadro sta di fianco se c'è posto, altrimenti dentro in alto a destra
                }
                if (arrow != 0) x = b.Left + (b.Width > PanelWidth ? 16 : 0);
                else if (b.Left - Gap - PanelWidth >= Edge) x = b.Left - Gap - PanelWidth;
                else if (b.Right + Gap + PanelWidth <= layer.Width - Edge) x = b.Right + Gap;
                else x = b.Right - PanelWidth - 16;
            }
            x = Math.Max(Edge, Math.Min(x, layer.Width - PanelWidth - Edge));
            y = Math.Max(Edge, Math.Min(y, layer.Height - height - Edge));
            Canvas.SetLeft(_panelLayers, x);
            Canvas.SetTop(_panelLayers, y);

            if (arrow != 0 && bounds is { } t)
            {
                var point = Math.Min(t.Left + t.Width / 2, t.Left + 70);
                var center = Math.Max(x + 22, Math.Min(point, x + PanelWidth - 22));
                _arrow.Visibility = Visibility.Visible;
                _arrow.RenderTransform = arrow == 1 ? Transform.Identity : new ScaleTransform(1, -1);
                Canvas.SetLeft(_arrow, center - 8);
                Canvas.SetTop(_arrow, arrow == 1 ? y - 8 : y + height - 1);
            }
            else
            {
                _arrow.Visibility = Visibility.Collapsed;
            }
            _placed = (bounds, layer, height);
        }
        finally
        {
            _placing = false;
        }
    }
}
