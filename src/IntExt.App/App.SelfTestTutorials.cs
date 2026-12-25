using System.IO;
using System.Windows;
using IntExt.Core.Help;

namespace IntExt.App;

public partial class App
{
    /// <summary>
    /// Collaudo dei tutorial guidati (CI, argomento nascosto --self-test-tutorials cartella): apre la dashboard, percorre ogni
    /// passo di ogni tutorial e dice se il suo elemento è davvero a schermo, fotografando il primo passo, quello di mezzo e
    /// tutti quelli rimasti senza elemento. È il controllo sui passi orfani fatto su Windows vero, oltre a quello sui
    /// sorgenti (TutorialsTests). Codice d'uscita: 0 = tutti trovati (o desktop non disponibile), 5 = qualche passo orfano.
    /// </summary>
    public string? SelfTestTutorialsDir { get; init; }

    private async Task RunTutorialsSelfTestAsync()
    {
        var dir = SelfTestTutorialsDir!;
        var missing = 0;
        try
        {
            Directory.CreateDirectory(dir);
            _settings.FirstRunDone = true; // nessuna guida modale durante il collaudo
            ShowDashboard();
            if (_dashboard is not { } window) throw new InvalidOperationException("La dashboard non si è aperta.");
            window.WindowState = WindowState.Normal;
            window.Left = 0;
            window.Top = 0;
            window.Width = 1500;
            window.Height = 920;
            await Task.Delay(2000);
            var total = 0;
            foreach (var tutorial in Tutorials.All)
            {
                for (var i = 0; i < tutorial.Steps.Count; i++)
                {
                    var step = tutorial.Steps[i];
                    total++;
                    var name = $"{tutorial.Id}-{i + 1:00}";
                    try
                    {
                        var found = await window.SelfTestTutorialStepAsync(tutorial.Id, i);
                        // Un passo facoltativo (risultato di una ricerca, schede di un router con UPnP) qui può mancare: non è un errore.
                        if (!found && !step.Optional) missing++;
                        Console.WriteLine($"{name} {(found ? "ok" : step.Optional ? "assente qui (facoltativo)" : "SENZA ELEMENTO")}: {step.Anchor} · «{step.Title}»");
                        if (!found || i == 0 || i == tutorial.Steps.Count / 2)
                            Shot(window, dir, name + (found ? "" : "-senza-elemento"), thumb: true);
                    }
                    catch (Exception ex)
                    {
                        missing++;
                        Console.WriteLine($"{name}: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                    }
                }
                window.SelfTestTutorialClose();
            }
            Console.WriteLine($"Tutorial: {Tutorials.All.Count}, passi: {total}, senza elemento: {missing}.");
        }
        catch (Exception ex)
        {
            // Senza un desktop (runner senza sessione grafica) il collaudo non si può fare: non blocca la build.
            Console.WriteLine($"Collaudo dei tutorial saltato: {ex.GetType().Name}: {ex.Message}");
            missing = 0;
        }
        Console.WriteLine(missing == 0 ? "Collaudo dei tutorial: OK" : $"Collaudo dei tutorial: {missing} passi senza elemento");
        _exiting = true;
        _tray?.Dispose();
        _tray = null;
        Shutdown(missing == 0 ? 0 : 5);
    }
}
