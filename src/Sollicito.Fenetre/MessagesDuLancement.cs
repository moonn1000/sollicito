using Sollicito.Infrastructure.Persistance;

namespace Sollicito.Fenetre;

/// <summary>Ce que la fenêtre dit d'un lancement qui a échoué, sans jamais reprendre le message d'une exception.</summary>
internal static class MessagesDuLancement
{
    /// <summary>Le message d'un lancement qui a échoué pour une autre raison qu'une mise à jour de la base.</summary>
    public const string ApiNonDemarree = "Sollicito n'a pas pu démarrer son API locale.";

    /// <summary>
    /// Le message d'un second lancement, quand un autre tient déjà le dossier de données (#125) : Sollicito tourne, ce
    /// n'est pas une panne.
    /// </summary>
    public const string DejaOuvert = "Sollicito est déjà ouvert. Passez à sa fenêtre, ou fermez-la avant de le relancer.";

    /// <summary>Le message d'une base abîmée dont aucune copie ne peut se restaurer (#96).</summary>
    public const string AucuneCopieUtilisable =
        "Votre base est abîmée et ne s'ouvre plus. Sollicito n'a trouvé aucune sauvegarde utilisable et n'a rien changé.";

    /// <summary>Le message d'une restauration du lancement qui n'a pas pu se faire, quelle qu'en soit la cause (#96).</summary>
    public const string RestaurationImpossible =
        "La restauration n'a pas pu se faire : votre base n'a pas changé. Si le disque est plein, libérez de la place, puis "
        + "relancez Sollicito.";

    /// <summary>Le message d'une base restaurée au lancement, quand le second démarrage échoue (#96).</summary>
    public const string RestaureeSansOuverture = "Votre base a été restaurée, mais Sollicito n'a pas pu s'ouvrir. Relancez-le.";

    /// <summary>Ce que la question et les messages du lancement ajoutent quand le dossier choisi ne se lit pas (#96).</summary>
    public const string DossierChoisiNonLu =
        "Le dossier que vous avez choisi pour vos sauvegardes n'a pas pu être lu : une copie plus récente s'y trouve peut-être.";

    /// <summary>Ce message, et la phrase du dossier choisi s'il n'a pas pu se lire (#96).</summary>
    public static string AvecLeDossierChoisi(string message, bool dossierChoisiIllisible) =>
        dossierChoisiIllisible ? $"{message}\n\n{DossierChoisiNonLu} Rebranchez son support, puis relancez Sollicito." : message;

    /// <summary>Vrai si le lancement a échoué sur une base abîmée, dont une copie peut se restaurer (#96).</summary>
    public static bool EstUneBaseAbimee(Exception erreur) => Chaine(erreur).OfType<BaseAbimee>().Any();

    /// <summary>
    /// Le message d'une mise à jour de la base ratée, qui dit que la base n'a pas changé et où se trouve la copie d'avant
    /// (#26) ; celui d'un second lancement (#125) ; pour toute autre erreur, le message général. Aucun ne cite de chemin
    /// du poste.
    /// </summary>
    public static string Pour(Exception erreur)
    {
        var chaine = Chaine(erreur).ToList();
        if (chaine.OfType<MiseAJourDeLaBaseEchouee>().FirstOrDefault() is { } echec)
        {
            return echec.Message;
        }

        return chaine.OfType<BaseDejaOuverte>().Any() ? DejaOuvert : ApiNonDemarree;
    }

    // L'erreur, ses erreurs intérieures, et celles d'un groupe : l'hôte en réunit plusieurs.
    private static IEnumerable<Exception> Chaine(Exception erreur)
    {
        for (Exception? courante = erreur; courante is not null; courante = courante.InnerException)
        {
            yield return courante;
            if (courante is AggregateException groupe)
            {
                foreach (var interieure in groupe.InnerExceptions.SelectMany(Chaine))
                {
                    yield return interieure;
                }
            }
        }
    }
}
