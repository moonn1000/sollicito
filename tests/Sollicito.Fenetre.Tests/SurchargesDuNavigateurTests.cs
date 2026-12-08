using System.Runtime.InteropServices;

namespace Sollicito.Fenetre.Tests;

/// <summary>
/// Les variables <c>WEBVIEW2_*</c> s'effacent du processus avant la création du navigateur intégré (#121), et les autres
/// variables restent. La vraie fenêtre lancée avec deux d'entre elles se teste par Playwright
/// (<c>interface/tests-fenetre/surcharges.test.ts</c>).
/// </summary>
[Collection(nameof(EnvironnementDuProcessus))]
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

    [Fact]
    public void Un_nom_present_plusieurs_fois_dans_le_bloc_d_environnement_s_efface_en_entier()
    {
        // Le programme qui lance l'exe écrit son bloc d'environnement comme il veut, le même nom plusieurs fois compris, et
        // Windows n'en retire qu'une entrée par effacement (sonde du 08/12). Le test pose un tel bloc, le bloc d'origine
        // plus trois entrées du même nom, dont une dans une autre casse, puis remet le bloc d'origine.
        var nom = "WEBVIEW2_SOLLICITO_DOUBLON_" + Guid.NewGuid().ToString("N");
        var origine = BlocDEnvironnement.Lire();
        try
        {
            BlocDEnvironnement.Poser([.. origine, nom + "=premiere", nom + "=seconde", nom.ToLowerInvariant() + "=casse"]);
            Assert.Equal("premiere", Environment.GetEnvironmentVariable(nom));

            SurchargesDuNavigateur.Effacer();

            Assert.Null(Environment.GetEnvironmentVariable(nom));
            Assert.DoesNotContain(BlocDEnvironnement.Lire(), entree => entree.StartsWith(nom + "=", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            BlocDEnvironnement.Poser(origine);
        }
    }

    [Fact]
    public void Un_nom_present_autant_de_fois_que_la_borne_compte_de_tours_s_efface_sans_arreter_l_ouverture()
    {
        // Chaque tour retire une entrée du nom : le dernier tour permis retire la dernière, et rien ne reste à refuser.
        var nom = "WEBVIEW2_SOLLICITO_BORNE_" + Guid.NewGuid().ToString("N");
        var origine = BlocDEnvironnement.Lire();
        try
        {
            BlocDEnvironnement.Poser([.. origine, .. Entrees(nom, SurchargesDuNavigateur.ToursAuPlus)]);

            SurchargesDuNavigateur.Effacer();

            Assert.DoesNotContain(BlocDEnvironnement.Lire(), entree => entree.StartsWith(nom + "=", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            BlocDEnvironnement.Poser(origine);
        }
    }

    [Fact]
    public void Un_nom_qui_reste_apres_le_dernier_tour_arrete_l_ouverture()
    {
        // Une entrée de plus que de tours : il en reste une, et l'exception arrête l'ouverture de la fenêtre plutôt que
        // de créer le navigateur avec une surcharge.
        var nom = "WEBVIEW2_SOLLICITO_BORNE_" + Guid.NewGuid().ToString("N");
        var origine = BlocDEnvironnement.Lire();
        try
        {
            BlocDEnvironnement.Poser([.. origine, .. Entrees(nom, SurchargesDuNavigateur.ToursAuPlus + 1)]);

            Assert.Throws<InvalidOperationException>(SurchargesDuNavigateur.Effacer);

            Assert.Single(BlocDEnvironnement.Lire(), entree => entree.StartsWith(nom + "=", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            BlocDEnvironnement.Poser(origine);
        }
    }

    private static IEnumerable<string> Entrees(string nom, int nombre) => Enumerable.Range(1, nombre).Select(numero => $"{nom}={numero}");

    /// <summary>Le bloc d'environnement du processus, lu et posé tel quel par Windows, entrées cachées et doublons compris.</summary>
    private static class BlocDEnvironnement
    {
        public static List<string> Lire()
        {
            var bloc = GetEnvironmentStringsW();
            Assert.NotEqual(IntPtr.Zero, bloc);
            try
            {
                var entrees = new List<string>();
                for (var position = bloc; ;)
                {
                    var entree = Marshal.PtrToStringUni(position)!;
                    if (entree.Length == 0)
                    {
                        return entrees;
                    }

                    entrees.Add(entree);
                    position += (entree.Length + 1) * sizeof(char);
                }
            }
            finally
            {
                FreeEnvironmentStringsW(bloc);
            }
        }

        public static void Poser(IEnumerable<string> entrees)
        {
            Assert.True(SetEnvironmentStringsW(string.Join('\0', entrees) + "\0\0"), $"SetEnvironmentStringsW : erreur {Marshal.GetLastPInvokeError()}");
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetEnvironmentStringsW();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FreeEnvironmentStringsW(IntPtr bloc);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetEnvironmentStringsW(string bloc);
    }
}

/// <summary>
/// Les tests qui changent l'environnement du processus, bloc entier compris, tournent seuls : un test d'une autre classe,
/// lancé en parallèle, perdrait une variable posée pendant qu'un bloc est remplacé puis remis.
/// </summary>
[CollectionDefinition(nameof(EnvironnementDuProcessus), DisableParallelization = true)]
public sealed class EnvironnementDuProcessus
{
}
