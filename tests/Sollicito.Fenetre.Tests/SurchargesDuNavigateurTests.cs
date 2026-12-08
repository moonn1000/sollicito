namespace Sollicito.Fenetre.Tests;

/// <summary>
/// Les variables <c>WEBVIEW2_*</c> s'effacent du processus avant la création du navigateur intégré (#121), et les autres
/// variables restent. La vraie fenêtre lancée avec deux d'entre elles se teste par Playwright
/// (<c>interface/tests-fenetre/surcharges.test.ts</c>).
/// </summary>
public sealed class SurchargesDuNavigateurTests
{
    [Theory]
    [InlineData("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", true)]
    [InlineData("WEBVIEW2_USER_DATA_FOLDER", true)]
    [InlineData("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", true)]
    [InlineData("webview2_release_channel_preference", true)]
    [InlineData("WebView2_Pipe_For_Script_Debugger", true)]
    [InlineData("WEBVIEW2_", true)]
    [InlineData("WEBVIEW2", false)]
    [InlineData("WEBVIEW2USER_DATA_FOLDER", false)]
    [InlineData("X_WEBVIEW2_USER_DATA_FOLDER", false)]
    [InlineData("SOLLICITO_TEST_DOSSIER_DONNEES", false)]
    [InlineData("", false)]
    public void Une_surcharge_est_une_variable_dont_le_nom_commence_par_WEBVIEW2_casse_ignoree(string nom, bool attendu)
    {
        Assert.Equal(attendu, SurchargesDuNavigateur.EstUneSurcharge(nom));
    }

    [Fact]
    public void Effacer_retire_du_processus_chaque_surcharge_et_garde_les_autres_variables()
    {
        // Des noms marqués, qu'aucune autre variable du processus ne porte, retirés à la fin quoi qu'il arrive.
        var marque = Guid.NewGuid().ToString("N");
        string[] surcharges = ["WEBVIEW2_SOLLICITO_ESSAI_" + marque, "webview2_sollicito_essai_minuscules_" + marque];
        string[] autres = ["SOLLICITO_ESSAI_" + marque, "X_WEBVIEW2_SOLLICITO_ESSAI_" + marque];
        try
        {
            foreach (var nom in surcharges.Concat(autres))
            {
                Environment.SetEnvironmentVariable(nom, "valeur");
            }

            SurchargesDuNavigateur.Effacer();

            Assert.All(surcharges, nom => Assert.Null(Environment.GetEnvironmentVariable(nom)));
            Assert.All(autres, nom => Assert.Equal("valeur", Environment.GetEnvironmentVariable(nom)));
            Assert.DoesNotContain(Environment.GetEnvironmentVariables().Keys.OfType<string>(), SurchargesDuNavigateur.EstUneSurcharge);
        }
        finally
        {
            foreach (var nom in surcharges.Concat(autres))
            {
                Environment.SetEnvironmentVariable(nom, null);
            }
        }
    }
}
