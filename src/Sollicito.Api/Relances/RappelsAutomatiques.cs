namespace Sollicito.Api.Relances;

/// <summary>
/// Le moment du rappel des relances échues (#31, ADR-0023), dans le processus de l'API, comme les copies du jour : une fois
/// le lancement réussi, le dernier jour traité se pose, puis une minuterie vérifie le jour chaque minute. Aucune exception
/// n'en sort : l'hôte l'écrirait en entier et s'arrêterait (ADR-0008) ; une erreur est notée par son type, et la
/// vérification suivante réessaie.
/// </summary>
internal sealed partial class RappelsAutomatiques(
    RappelDesRelances rappel,
    DepartDuRappel depart,
    TimeProvider horloge,
    IHostApplicationLifetime cycleDeVie,
    ILogger<RappelsAutomatiques> journal) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await AttendreLeLancementAsync(stoppingToken);
            rappel.Partir(depart.DernierJourTraite);
            using var minuterie = new PeriodicTimer(RappelDesRelances.PeriodeDesVerifications, horloge);
            while (await minuterie.WaitForNextTickAsync(stoppingToken))
            {
                await VerifierAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // La fermeture.
        }
    }

    // Comme pour les copies du jour : la suite ne se fait jamais sur le fil du lancement, et un lancement manqué ne part pas.
    private async Task AttendreLeLancementAsync(CancellationToken stoppingToken)
    {
        var lance = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var quandLance = cycleDeVie.ApplicationStarted.Register(static etat => ((TaskCompletionSource)etat!).TrySetResult(), lance);
        await lance.Task.WaitAsync(stoppingToken);
    }

    private async Task VerifierAsync(CancellationToken stoppingToken)
    {
        try
        {
            await rappel.VerifierAsync(stoppingToken);
        }
        catch (Exception erreur) when (erreur is not OperationCanceledException)
        {
            Interrompu(journal, erreur.GetType().Name);
        }
    }

    [LoggerMessage(EventId = 61, Level = LogLevel.Error, Message = "Rappel des relances interrompu ({TypeDErreur}) : la vérification suivante réessaiera.")]
    private static partial void Interrompu(ILogger journal, string typeDErreur);
}

/// <summary>
/// Le dernier jour traité au départ du rappel : rien, le jour du lancement, dans la version publiée ; la version de test
/// peut donner la veille, pour que le changement de jour parte à la première vérification (#31).
/// </summary>
/// <param name="DernierJourTraite">Le jour à poser, ou rien pour celui du lancement.</param>
public sealed record DepartDuRappel(DateOnly? DernierJourTraite)
{
    /// <summary>Le départ de la version publiée : le jour du lancement.</summary>
    public static DepartDuRappel AuLancement { get; } = new(DernierJourTraite: null);
}
