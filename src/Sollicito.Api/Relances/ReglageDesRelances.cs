using Sollicito.Domain.Relances;
using Sollicito.Infrastructure.Persistance;
using Sollicito.Infrastructure.Sauvegardes;

namespace Sollicito.Api.Relances;

/// <summary>
/// Le délai par défaut des relances (#14, ADR-0011), deuxième réglage de l'application : il vit dans
/// <c>reglages.json</c>, à côté de la base et hors d'elle (ADR-0008), et se lit à part du dossier des sauvegardes. Il ne
/// sert qu'aux relances planifiées ensuite : le changer ne déplace aucune relance. La notification d'une relance échue
/// (#31, ADR-0023), quatrième réglage, se lit et s'écrit ici aussi, à part du délai.
/// </summary>
public sealed class ReglageDesRelances(DossierDeLaBase dossier)
{
    private readonly FichierDesReglages _fichier = new(dossier);

    /// <summary>Le délai qui s'applique, et ce qui ne se lisait pas.</summary>
    public ReglageDuDelai Lire()
    {
        var lecture = _fichier.Lire();
        return new ReglageDuDelai(
            lecture.Reglages.DelaiDesRelancesEnVigueur,
            lecture.DelaiLisible,
            lecture.FichierLisible,
            lecture.Reglages.NotificationsDesRelancesEnVigueur,
            lecture.NotificationsLisibles);
    }

    /// <summary>
    /// Active ou coupe la notification d'une relance échue (#31). Rend l'issue, comme pour le délai : changée, refusée sur
    /// un fichier illisible en entier, ou impossible à écrire.
    /// </summary>
    public async Task<IssueDuReglage> ChangerLesNotificationsAsync(bool activee)
    {
        try
        {
            return await _fichier.EcrireLesNotificationsDesRelancesAsync(activee) ? IssueDuReglage.Change : IssueDuReglage.FichierIllisible;
        }
        catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException)
        {
            return IssueDuReglage.Impossible;
        }
    }

    /// <summary>
    /// Change le délai par défaut, admis par <see cref="DelaiDeRelance.EstAdmis"/>. Rend l'issue : changé, refusé sur un
    /// fichier illisible en entier, que seul le choix d'un dossier des sauvegardes réécrit (ADR-0008), ou impossible à
    /// écrire.
    /// </summary>
    public async Task<IssueDuReglage> ChangerAsync(int jours)
    {
        if (!DelaiDeRelance.EstAdmis(jours))
        {
            throw new ArgumentOutOfRangeException(nameof(jours), jours, DelaiDeRelance.HorsBornes);
        }

        try
        {
            return await _fichier.EcrireLeDelaiDesRelancesAsync(jours) ? IssueDuReglage.Change : IssueDuReglage.FichierIllisible;
        }
        catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException)
        {
            return IssueDuReglage.Impossible;
        }
    }
}

/// <summary>
/// Les réglages des relances, tels que la section « Relances » des réglages les montre : le délai par défaut et la
/// notification d'une relance échue (#31).
/// </summary>
/// <param name="DelaiParDefaut">Le délai qui s'applique, en jours : celui du réglage, ou celui d'usine.</param>
/// <param name="DelaiLisible">Faux si le délai enregistré ne se lisait pas : celui d'usine s'applique alors.</param>
/// <param name="FichierLisible">Faux si le fichier des réglages ne se lisait pas en entier : aucun des deux ne s'y écrit.</param>
/// <param name="NotificationsActivees">Vrai si la notification d'une relance échue est activée : celle du réglage, ou activée.</param>
/// <param name="NotificationsLisibles">Faux si le choix enregistré ne se lisait pas : la notification est alors activée.</param>
public sealed record ReglageDuDelai(int DelaiParDefaut, bool DelaiLisible, bool FichierLisible, bool NotificationsActivees, bool NotificationsLisibles);

/// <summary>L'issue d'un changement du délai par défaut.</summary>
public enum IssueDuReglage
{
    /// <summary>Le réglage est enregistré.</summary>
    Change,

    /// <summary>Le fichier des réglages ne se lit pas en entier : rien n'est écrit.</summary>
    FichierIllisible,

    /// <summary>Le fichier n'a pas pu s'écrire : rien ne change.</summary>
    Impossible,
}
