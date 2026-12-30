using System.Windows;
using IntExt.Core;
using Forms = System.Windows.Forms;

namespace IntExt.App;

/// <summary>
/// Icona nell'area di notifica: clic sinistro = mini pannello (1.2.5, <see cref="TrayPanel"/>), doppio clic = dashboard,
/// tasto destro = menu Apri dashboard / Esci.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly System.Drawing.Icon _image;

    public TrayIcon(Action openDashboard, Action togglePanel, Action exit)
    {
        _image = LoadIcon();

        var menu = new Forms.ContextMenuStrip();
        var open = menu.Items.Add(L.T("tray-icon.open-dashboard"), null, (_, _) => openDashboard());
        open.Font = new System.Drawing.Font(open.Font, System.Drawing.FontStyle.Bold);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(L.T("tray-icon.exit"), null, (_, _) => exit());

        _icon = new Forms.NotifyIcon
        {
            Icon = _image,
            Text = AppIdentity.DisplayName,
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                togglePanel();
        };
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                openDashboard();
        };
    }

    /// <summary>Breve avviso dall'icona (fumetto di Windows).</summary>
    public void ShowNotice(string title, string text)
    {
        try
        {
            _icon.ShowBalloonTip(8000, title, text, Forms.ToolTipIcon.Warning);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or ArgumentException)
        {
            // L'avviso è solo una cortesia: se non si può mostrare non importa.
        }
    }

    private static System.Drawing.Icon LoadIcon()
    {
        var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))
            ?? throw new InvalidOperationException("Icona dell'app non trovata nelle risorse.");
        using var stream = resource.Stream;
        return new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        // Nasconderla prima di liberarla evita l'icona "fantasma" che resta finché non ci passi sopra il mouse.
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        _image.Dispose();
    }
}
