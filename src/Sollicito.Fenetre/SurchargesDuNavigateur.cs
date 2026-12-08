namespace Sollicito.Fenetre;

/// <summary>
/// Les variables d'environnement <c>WEBVIEW2_*</c>, que le runtime WebView2 lit à la création de l'environnement : elles
/// ajoutent des arguments au navigateur intégré (le débogage distant de la fenêtre, donc le jeton), ou remplacent son
/// runtime, son profil, son canal, l'accès des débogueurs (#121 ; ADR-0003, « Conséquences », « Surcharges externes »).
/// La fenêtre les efface du processus avant de créer l'environnement, et le navigateur, qui hérite de cet environnement,
/// ne les voit pas non plus. Les stratégies de Windows (<c>Software\Policies\Microsoft\Edge\WebView2</c>, sous
/// <c>HKEY_LOCAL_MACHINE</c> et <c>HKEY_CURRENT_USER</c>) restent : voir le modèle de menaces.
/// </summary>
internal static class SurchargesDuNavigateur
{
    private const string Prefixe = "WEBVIEW2_";

    // Chaque tour retire une entrée de chaque nom présent : la borne arrête un bloc qui porterait plus de mille fois le
    // même nom, ou un effacement que Windows refuserait.
    public const int ToursAuPlus = 1_000;

    /// <summary>Vrai si la variable est une surcharge de WebView2 : son nom commence par <c>WEBVIEW2_</c>, casse ignorée, comme Windows lit les noms.</summary>
    public static bool EstUneSurcharge(string nom) => nom.StartsWith(Prefixe, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Efface du processus toute variable <c>WEBVIEW2_*</c> ; les autres restent. Le programme qui lance l'exe écrit son
    /// bloc d'environnement comme il veut, le même nom plusieurs fois compris, et Windows n'en retire qu'une entrée par
    /// effacement : le bloc se relit jusqu'à n'en plus porter aucune. S'il en porte encore une après le dernier tour,
    /// l'exception arrête l'ouverture de la fenêtre plutôt que de créer le navigateur avec une surcharge.
    /// </summary>
    public static void Effacer()
    {
        for (var tour = 0; ; tour++)
        {
            var surcharges = Environment.GetEnvironmentVariables().Keys.OfType<string>().Where(EstUneSurcharge).ToList();
            if (surcharges.Count == 0)
            {
                return;
            }

            if (tour == ToursAuPlus)
            {
                throw new InvalidOperationException("Des variables WEBVIEW2_* restent dans le processus.");
            }

            foreach (var nom in surcharges)
            {
                Environment.SetEnvironmentVariable(nom, null);
            }
        }
    }
}
