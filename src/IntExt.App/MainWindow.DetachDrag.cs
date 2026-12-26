using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using IntExt.Core.Preferences;

namespace IntExt.App;

/// <summary>
/// Finestre a parte col mouse, come le schede di un browser: una scheda trascinata fuori dalla sua riga si stacca,
/// una finestra a parte trascinata sulla barra delle schede della finestra principale rientra.
/// </summary>
public partial class MainWindow
{
    private const int WmEnterSizeMove = 0x0231;
    private const int WmExitSizeMove = 0x0232;
    private const int WmMoving = 0x0216;

    private RadioButton? _pulledTab;
    private Point _pullStart;
    private Border? _dropHint;
    private TextBlock? _dropHintText;

    /// <summary>All'avvio: le schede delle pagine che si possono staccare si staccano anche trascinandole fuori dalla riga.</summary>
    private void SetupTabDrag()
    {
        foreach (var (name, label) in Preferences.Pages)
        {
            if (DetachablePage(name) is null || FindName(name) is not RadioButton tab) continue;
            tab.PreviewMouseLeftButtonDown += (_, e) =>
            {
                _pulledTab = tab;
                _pullStart = e.GetPosition(this);
            };
            tab.PreviewMouseLeftButtonUp += (_, _) => _pulledTab = null;
            tab.PreviewMouseMove += (_, e) =>
            {
                if (!ReferenceEquals(_pulledTab, tab)) return;
                if (e.LeftButton != MouseButtonState.Pressed) { _pulledTab = null; return; }
                var now = e.GetPosition(this);
                if (!DetachGesture.PulledOut(now.Y - _pullStart.Y, tab.ActualHeight)) return;
                _pulledTab = null;
                if (_editing || _detached.ContainsKey(name)) return;
                tab.ReleaseMouseCapture();
                DetachPage(tab, name, label, under: ToUnits(PointToScreen(now)));
                e.Handled = true;
            };
        }
    }

    /// <summary>Punto dello schermo (pixel) nelle unità di WPF, per posizionare una finestra.</summary>
    private Point ToUnits(Point screen) =>
        PresentationSource.FromVisual(this)?.CompositionTarget is { } target ? target.TransformFromDevice.Transform(screen) : screen;

    /// <summary>
    /// La finestra appena staccata con il trascinamento continua a seguire il mouse finché il tasto resta premuto,
    /// come se la si stesse tenendo per la barra del titolo.
    /// </summary>
    private void KeepDragging(Window window) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () =>
    {
        try
        {
            if (Mouse.LeftButton == MouseButtonState.Pressed) window.DragMove();
        }
        catch (InvalidOperationException)
        {
            // Il tasto è stato lasciato nel frattempo: la finestra resta dov'è.
        }
    });

    /// <summary>
    /// Segue gli spostamenti della finestra a parte: mentre la si trascina sopra la barra delle schede della finestra
    /// principale compare l'invito a rilasciarla, e al rilascio la pagina rientra.
    /// </summary>
    private void WatchDragBack(Window window, string label, Action onDrop)
    {
        var moved = false;
        window.SourceInitialized += (_, _) =>
        {
            if (HwndSource.FromHwnd(new WindowInteropHelper(window).Handle) is not { } source) return;
            source.AddHook(Hook);
        };
        window.Closed += (_, _) => ShowDropHint(null);

        IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            switch (message)
            {
                case WmEnterSizeMove:
                    moved = false;
                    break;
                case WmMoving:
                    moved = true;
                    ShowDropHint(PointerOverTabBar() ? label : null);
                    break;
                case WmExitSizeMove:
                    ShowDropHint(null);
                    if (moved && PointerOverTabBar())
                        Dispatcher.BeginInvoke(onDrop);
                    moved = false;
                    break;
            }
            return IntPtr.Zero;
        }
    }

    /// <summary>Il puntatore è sopra la parte alta della finestra principale (barra delle sezioni e righe di schede)?</summary>
    private bool PointerOverTabBar()
    {
        if (!IsVisible || WindowState == WindowState.Minimized || PagesHost.Parent is not FrameworkElement root) return false;
        if (PresentationSource.FromVisual(root) is null || !GetCursorPos(out var cursor)) return false;
        var topLeft = root.PointToScreen(new Point(0, 0));
        var bottomRight = root.PointToScreen(new Point(root.ActualWidth, PagesHost.TranslatePoint(new Point(0, 0), root).Y));
        return DetachGesture.InZone(cursor.X, cursor.Y, topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
    }

    /// <summary>Invito a rilasciare la finestra, disegnato sopra la barra delle schede; null lo toglie.</summary>
    private void ShowDropHint(string? label)
    {
        if (label is null)
        {
            if (_dropHint is not null) _dropHint.Visibility = Visibility.Collapsed;
            return;
        }
        if (_dropHint is null)
        {
            if (PagesHost.Parent is not Grid root) return;
            _dropHintText = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var fill = new Border { Opacity = 0.9 };
            fill.SetResourceReference(Border.BackgroundProperty, "AppPageBrush");
            var layers = new Grid();
            layers.Children.Add(fill);
            layers.Children.Add(_dropHintText);
            _dropHint = new Border { Child = layers, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Margin = new Thickness(8, 6, 8, 6), IsHitTestVisible = false, ClipToBounds = true };
            _dropHint.SetResourceReference(Border.BorderBrushProperty, "AppAccentBrush");
            Grid.SetRow(_dropHint, 0); // la riga della barra, sopra le pagine
            Panel.SetZIndex(_dropHint, 1000);
            root.Children.Add(_dropHint);
        }
        _dropHintText!.Text = $"Rilascia qui per riportare «{label}» nella finestra principale";
        _dropHint.Visibility = Visibility.Visible;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out CursorPoint point);
}
