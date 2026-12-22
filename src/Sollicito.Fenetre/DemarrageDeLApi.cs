using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Sollicito.Api.Sauvegardes;
using Sollicito.Application.Sauvegardes;

namespace Sollicito.Fenetre;

/// <summary>
/// Le démarrage de l'API, avant la fenêtre. Quand la base est abîmée et ne s'ouvre plus (#96, ADR-0024), Sollicito cherche
/// la copie la plus récente qui se vérifie, et demande à l'utilisateur s'il la restaure : sur son oui, la base se remplace,
/// et l'API redémarre une seule fois ; sinon, rien ne change.
/// </summary>
internal static class DemarrageDeLApi
{
    /// <summary>
    /// Démarre l'API que <paramref name="construire"/> construit, et la rend ; <c>null</c> si le lancement s'arrête sur une
    /// base abîmée, une fois l'utilisateur prévenu par <paramref name="signaler"/>, sauf s'il a lui-même annulé. Toute autre
    /// erreur du premier démarrage se lève telle quelle.
    /// </summary>
    public static WebApplication? Demarrer(Func<WebApplication> construire, IConfirmationDeLaRestauration confirmation, Action<string> signaler)
    {
        var api = construire();
        try
        {
            Attendre(() => api.StartAsync());
            return api;
        }
        catch (Exception erreur) when (MessagesDuLancement.EstUneBaseAbimee(erreur))
        {
            // L'API n'a pas démarré, mais ses services répondent, et elle tient encore le verrou du dossier.
        }

        bool restauree;
        string? message;
        try
        {
            (restauree, message) = Proposer(api.Services.GetRequiredService<RestaurationDeLaBase>(), confirmation);
        }
        finally
        {
            // Libérée avant le second démarrage, à qui son verrou du dossier dirait « déjà ouvert », et avant tout message,
            // qui demande de relancer Sollicito. Sans l'arrêter : elle n'a pas démarré, et rien ne doit copier la base.
            Attendre(() => api.DisposeAsync().AsTask());
        }

        if (restauree)
        {
            return Redemarrer(construire, signaler);
        }

        if (message is not null)
        {
            signaler(message);
        }

        return null;
    }

    // Une seule fois : un second échec se dit, sans jamais reposer la question.
    private static WebApplication? Redemarrer(Func<WebApplication> construire, Action<string> signaler)
    {
        var api = construire();
        try
        {
            Attendre(() => api.StartAsync());
            return api;
        }
        catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Attendre(() => api.DisposeAsync().AsTask());
            signaler(MessagesDuLancement.RestaureeSansOuverture);
            return null;
        }
    }

    // Vrai si la base est restaurée ; sinon, ce qu'il faut dire à l'utilisateur, ou rien s'il a annulé.
    private static (bool Restauree, string? Message) Proposer(RestaurationDeLaBase restauration, IConfirmationDeLaRestauration confirmation)
    {
        var recherche = Attendre(() => restauration.ChercherUneCopieAsync(CancellationToken.None));
        if (recherche.Demande is not { } demande)
        {
            return (false, MessagesDuLancement.AvecLeDossierChoisi(
                recherche.CopiesNonLues ? MessagesDuLancement.RestaurationImpossible : MessagesDuLancement.AucuneCopieUtilisable,
                recherche.DossierChoisiIllisible));
        }

        var question = TextesDeLaRestauration.QuestionDuLancement(demande, TimeZoneInfo.Local, recherche.CopiesNonLues, recherche.DossierChoisiIllisible);
        if (!confirmation.Confirmer(null, question))
        {
            return (false, null);
        }

        var issue = Attendre(() => restauration.RestaurerAsync(demande, CancellationToken.None));
        return issue is IssueDeLaRestauration.Restauree or IssueDeLaRestauration.RestaureeDepuisUneBaseAbimee
            ? (true, null)
            : (false, MessagesDuLancement.RestaurationImpossible);
    }

    // Sur un autre fil : le dialogue pose sur celui-ci le contexte de synchronisation de WinForms, qui bloquerait l'attente.
    private static void Attendre(Func<Task> action) => Task.Run(action).GetAwaiter().GetResult();

    private static T Attendre<T>(Func<Task<T>> action) => Task.Run(action).GetAwaiter().GetResult();
}
