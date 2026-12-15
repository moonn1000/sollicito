using System.Globalization;
using Sollicito.Api.Sauvegardes;
using Sollicito.Application.Relances;
using Sollicito.Domain.Relances;

namespace Sollicito.Api.Relances;

/// <summary>
/// Le rappel des relances échues (#31, ADR-0023) : au plus une notification par jour local, quand le jour change pendant
/// que Sollicito est ouvert, s'il y a au moins une relance échue. Rien au lancement : le tableau de bord les montre déjà.
/// <list type="bullet">
/// <item>Un seul état, le dernier jour traité. Une vérification qui ne voit pas un jour plus récent ne fait rien, sans lire
/// la base ; plusieurs jours de veille donnent une seule notification, et une horloge reculée, aucune.</item>
/// <item>L'état n'avance qu'après une lecture réussie : notification envoyée, aucune relance échue, ou réglage coupé. Porte
/// de la base fermée, pendant une restauration, ou erreur : la vérification suivante réessaie.</item>
/// <item>La notification ne porte qu'un nombre, jamais un poste, une entreprise ni un contact. La page n'en choisit ni le
/// moment ni le texte : c'est la fenêtre qui l'affiche, par <see cref="IAvisDesRelances"/>.</item>
/// </list>
/// Limite : une horloge avancée par erreur rend le rappel muet jusqu'à ce jour-là, ou jusqu'au lancement suivant.
/// </summary>
public sealed class RappelDesRelances(
    IServiceScopeFactory portees,
    TimeProvider horloge,
    PorteDeLaBase porte,
    ReglageDesRelances reglage,
    IAvisDesRelances avis)
{
    /// <summary>Le temps entre deux vérifications du jour.</summary>
    public static readonly TimeSpan PeriodeDesVerifications = TimeSpan.FromMinutes(1);

    private readonly Lock _verrou = new();
    private DateOnly? _dernierJourTraite;
    private int _verifications;

    /// <summary>Le dernier jour traité, ou rien avant le départ.</summary>
    public DateOnly? DernierJourTraite
    {
        get
        {
            lock (_verrou)
            {
                return _dernierJourTraite;
            }
        }
    }

    /// <summary>Le nombre de vérifications menées à leur fin, quelle qu'en soit l'issue : les tests l'attendent.</summary>
    public int Verifications => Volatile.Read(ref _verifications);

    /// <summary>
    /// Pose le dernier jour traité au départ : le jour du lancement, ou celui que donne la version de test. Une
    /// vérification ne notifie qu'un jour plus récent.
    /// </summary>
    public void Partir(DateOnly? dernierJourTraite = null)
    {
        lock (_verrou)
        {
            _dernierJourTraite = dernierJourTraite ?? Aujourdhui();
        }
    }

    /// <summary>
    /// Une vérification : si le jour local est plus récent que le dernier traité, lit le réglage puis, s'il est activé, les
    /// relances échues, et prévient s'il y en a. Une erreur se lève vers l'appelant, qui la note ; l'état reste alors.
    /// </summary>
    public async Task VerifierAsync(CancellationToken annulation)
    {
        try
        {
            var aujourdhui = Aujourdhui();
            if (DernierJourTraite is not { } dernier || aujourdhui <= dernier)
            {
                return;
            }

            if (!reglage.Lire().NotificationsActivees)
            {
                Avancer(aujourdhui);
                return;
            }

            if (!porte.EssayerDEntrer())
            {
                return;
            }

            int echues;
            try
            {
                await using var portee = portees.CreateAsyncScope();
                var relances = portee.ServiceProvider.GetRequiredService<RelancesDesCandidatures>();
                echues = (await relances.ListerAsync(annulation)).Echues.Count;
            }
            finally
            {
                porte.Sortir();
            }

            if (echues > 0)
            {
                avis.Prevenir(echues);
            }

            Avancer(aujourdhui);
        }
        finally
        {
            Interlocked.Increment(ref _verifications);
        }
    }

    private DateOnly Aujourdhui() => DelaiDeRelance.JourLocal(horloge.GetUtcNow().UtcDateTime, horloge.LocalTimeZone);

    private void Avancer(DateOnly jour)
    {
        lock (_verrou)
        {
            if (_dernierJourTraite is not { } dernier || jour > dernier)
            {
                _dernierJourTraite = jour;
            }
        }
    }
}

/// <summary>
/// Ce qui affiche la notification d'une relance échue (#31) : la fenêtre hôte, par une notification de Windows. Sans
/// fenêtre, l'API seule, rien ne s'affiche.
/// </summary>
public interface IAvisDesRelances
{
    /// <summary>Prévient que <paramref name="echues"/> relances, une au moins, sont échues. Ne lève pas.</summary>
    void Prevenir(int echues);
}

/// <summary>Aucun avis : l'API lancée sans fenêtre.</summary>
public sealed class AucunAvis : IAvisDesRelances
{
    /// <summary>L'unique instance.</summary>
    public static AucunAvis Instance { get; } = new();

    private AucunAvis()
    {
    }

    public void Prevenir(int echues)
    {
    }
}

/// <summary>Les textes de la notification d'une relance échue, validés mot pour mot par le mainteneur (#31).</summary>
public static class TextesDuRappel
{
    /// <summary>Le titre de la notification.</summary>
    public const string Titre = "Relances à faire";

    /// <summary>L'infobulle de l'icône de Sollicito dans la zone de notification.</summary>
    public const string Infobulle = "Sollicito";

    /// <summary>Le corps de la notification, au singulier ou au pluriel ; aucun nom, un nombre seulement.</summary>
    /// <param name="echues">Le nombre de relances échues, un au moins.</param>
    public static string Corps(int echues)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(echues, 1);
        return echues == 1
            ? "Une relance est échue. Retrouvez-la dans le tableau de bord de Sollicito."
            : $"{echues.ToString(CultureInfo.InvariantCulture)} relances sont échues. Retrouvez-les dans le tableau de bord de Sollicito.";
    }
}
