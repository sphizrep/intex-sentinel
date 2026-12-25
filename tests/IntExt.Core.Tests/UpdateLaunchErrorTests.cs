using IntExt.Core.Updates;
using Xunit;

namespace IntExt.Core.Tests;

public class UpdateLaunchErrorTests
{
    [Fact]
    public void Solo_il_codice_1223_e_un_annullamento()
    {
        Assert.StartsWith("Installazione annullata", UpdateLaunchError.Describe(1223, "Operazione annullata dall'utente."));
        Assert.DoesNotContain("annullata", UpdateLaunchError.Describe(5, "Accesso negato."));
        Assert.DoesNotContain("annullata", UpdateLaunchError.Describe(4551, "Criterio."));
    }

    [Fact]
    public void Gli_altri_codici_mostrano_codice_messaggio_e_avvio_a_mano()
    {
        var text = UpdateLaunchError.Describe(225, "Operazione non completata perché il file contiene un virus.");
        Assert.Contains("antivirus", text);
        Assert.Contains("codice 225", text);
        Assert.Contains("Mostra l'installer scaricato", text);
        Assert.Contains("codice 2:", UpdateLaunchError.Describe(2, "File non trovato."));
    }

    [Fact]
    public void Con_Smart_App_Control_attivo_si_dice_quello_anche_col_codice_1223()
    {
        Assert.Equal(UpdateLaunchError.SmartAppControlBlocked, UpdateLaunchError.Describe(1223, "x", smartAppControlOn: true));
        Assert.Contains("Smart App Control", UpdateLaunchError.Describe(4551, "x", smartAppControlOn: true));
    }
}
