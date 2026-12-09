using System.Globalization;

namespace Sollicito.Fenetre;

/// <summary>
/// Les arguments que la fenêtre donne toujours au navigateur intégré, en tête de ceux de la version de test. Ni la
/// politique de sécurité du contenu ni le filtre des requêtes ne voient ce qu'ils coupent (modèle de menaces,
/// « Navigations et requêtes ») :
/// <list type="bullet">
/// <item>le prérendu d'un lien (<c>&lt;link rel="prerender"&gt;</c>), par le préchargement sans état, que
/// <c>NoStatePrefetchHoldback</c> coupe (#155) ;</item>
/// <item>toute résolution d'un nom d'hôte, et toute adresse IP hors de 127.0.0.1, que la règle de résolution fait échouer
/// (#156) ;</item>
/// <item>toute autre connexion hors de l'origine de l'interface, autres ports de 127.0.0.1 compris : elle passe par un proxy
/// à 0.0.0.0, une adresse où rien ne peut répondre, et que la règle refuse déjà ; seule l'origine le contourne (#158).</item>
/// </list>
/// L'interface est servie depuis 127.0.0.1, que l'API est seule à écouter (<c>AdresseDEcoute</c>) : elle reste joignable.
/// Chromium ne garde que la dernière occurrence d'un même argument : la version de test n'en pose aucun de ceux-ci.
/// </summary>
internal static class ArgumentsDeLaFenetre
{
    /// <summary>
    /// Les arguments pour cette origine de l'interface, qui ne peut être qu'une adresse <c>http</c> sur 127.0.0.1 : toute
    /// autre lèverait une exception, et la fenêtre ne s'ouvrirait pas plutôt que de laisser le navigateur sortir.
    /// </summary>
    public static string Pour(Uri origine)
    {
        ArgumentNullException.ThrowIfNull(origine);
        if (origine.Scheme != Uri.UriSchemeHttp || origine.Host != "127.0.0.1")
        {
            throw new InvalidOperationException("L'origine de l'interface n'est pas une adresse http sur 127.0.0.1.");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"--enable-features=NoStatePrefetchHoldback --host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE 127.0.0.1\" --proxy-server=http://0.0.0.0:1 --proxy-bypass-list=\"<-loopback>;127.0.0.1:{origine.Port}\"");
    }
}
