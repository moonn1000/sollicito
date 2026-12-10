using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sollicito.Api.Sauvegardes;
using Sollicito.Api.Tests.Outils;
using Sollicito.Application.Candidatures;
using Sollicito.Domain.Entreprises;
using Sollicito.Domain.Offres;
using Sollicito.Infrastructure.Persistance;
using static Sollicito.Api.Tests.Outils.AppelsDeLImport;

namespace Sollicito.Api.Tests;

/// <summary>
/// La règle des journaux (ADR-0001, D9 ; modèle de menaces, « Règle des journaux ») sur l'import du suivi de career-ops
/// (#64, ADR-0022) : journaux au niveau Trace, une donnée fictive dans chaque cellule et dans chaque fichier ou corps
/// refusé ; sur tous les chemins, refus compris. Aucune entrée ne contient la donnée, ni le fichier en base64, ni la clé
/// d'une entreprise ou le poste normalisé d'une ligne : seulement des comptes, et la sorte d'un refus.
/// </summary>
public sealed class JournauxDeLImportDuSuiviTests
{
    private const string RouteDeLApercu = "/api/candidatures/import/apercu";
    private const string RouteDeLImport = "/api/candidatures/import";

    // Donnée personnelle fictive, dans chaque cellule et dans le texte qui précède le tableau.
    private const string Donnee = "Dupont-Fictif";

    private static readonly KeyValuePair<string, string?>[] LesPlusBavards =
    [
        new("Logging:LogLevel:Default", "Trace"),
        new("Logging:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics*", "Trace"),
        new("Logging:LogLevel:Microsoft.AspNetCore.Server.Kestrel.BadRequests*", "Trace"),
        new($"Logging:{typeof(CaptureDesJournaux).FullName}:LogLevel:Default", "Trace"),
    ];

    private static readonly string[] Entreprises = [$"Entreprise {Donnee}", $"Entreprise {Donnee} SA", $"ENTREPRISE {Donnee} SRL"];

    private static readonly string[] Postes = [$"Poste de {Donnee}", $"poste de {Donnee}"];

    // Un suivi qui passe par chaque sort, ligne par ligne :
    //  5 à importer, Hired ; 6 doublon possible de la ligne 5, gardé ; 7 doublon possible non gardé ; 8 en double de la
    //  ligne 5 ; 9 invalide ; 10 pas envoyée ; 11 mal formée.
    private static readonly byte[] Suivi = Encoding.UTF8.GetBytes(string.Join('\n',
        $"# Suivi de {Donnee}",
        "",
        $"| # | Date | Company | Role | Status | Notes de {Donnee} |",
        "|---|---|---|---|---|---|",
        $"| 1 | 2026-11-01 | {Entreprises[0]} | {Postes[0]} | Hired | Note de {Donnee} |",
        $"| 2 | 2026-11-02 | {Entreprises[1]} | {Postes[0]} | Applied | {Donnee} |",
        $"| 3 | 2026-11-03 | {Entreprises[2]} | {Postes[1]} | Interview | {Donnee} |",
        $"| 4 | 2026-11-01 | {Entreprises[0]} | {Postes[0]} | Applied | {Donnee} |",
        $"| 5 | {Donnee} | {Entreprises[0]} | {Postes[0]} | {Donnee} | {Donnee} |",
        $"| 6 | 2026-11-04 | {Entreprises[0]} | {Postes[0]} | Discarded | {Donnee} |",
        $"| {Donnee} | {Donnee} |",
        ""));

    private const string EnTete = "| Date | Company | Role | Status |\n|---|---|---|---|\n";

    [Fact]
    public async Task Ni_le_fichier_ni_ses_cellules_n_apparaissent_dans_un_journal()
    {
        var capture = new CaptureDesJournaux();
        HttpStatusCode[] statuts;
        await using (var api = await ApiLancee.LancerAsync(builder =>
        {
            new HorlogeDeTest().Utiliser(builder);
            ToutJournaliser(builder, capture);
        }))
        {
            statuts =
            [
                // Aperçu, puis import qui garde la ligne 6 et pas la ligne 7, puis le même fichier réimporté.
                await StatutAsync(Examiner(api, Suivi)),
                await StatutAsync(Importer(api, Suivi, 6)),
                await StatutAsync(Importer(api, Suivi)),

                // Fichiers refusés : vide, trop gros, Windows-1252, aucun tableau, colonne répétée, séparation absente,
                // tableau coupé, trop de lignes, aucune ligne.
                await StatutAsync(Importer(api, [])),
                await StatutAsync(Importer(api, [.. Encoding.UTF8.GetBytes(Donnee), .. new byte[LectureDUnSuiviCareerOps.TailleMaximale]])),
                await StatutAsync(Examiner(api, [.. Encoding.UTF8.GetBytes(EnTete + $"| 2026-11-01 | {Donnee}"), 0xE9, .. Encoding.UTF8.GetBytes(" | Comptable | Applied |\n")])),
                await StatutAsync(Examiner(api, Encoding.UTF8.GetBytes($"| Date | {Donnee} | Role | Status |\n|---|---|---|---|\n| 2026-11-01 | {Donnee} | {Donnee} | Applied |\n"))),
                await StatutAsync(Importer(api, Encoding.UTF8.GetBytes($"| Date | Company | Role | Status | Statut |\n|---|---|---|---|---|\n| 2026-11-01 | {Donnee} | {Donnee} | Applied | Applied |\n"))),
                await StatutAsync(Examiner(api, Encoding.UTF8.GetBytes($"| Date | Company | Role | Status |\n| 2026-11-01 | {Donnee} | {Donnee} | Applied |\n"))),
                await StatutAsync(Importer(api, Encoding.UTF8.GetBytes(EnTete + $"| 2026-11-01 | {Donnee} | {Donnee} | Applied |\n{Donnee}\n{Donnee} | {Donnee}\n"))),
                await StatutAsync(Examiner(api, Encoding.UTF8.GetBytes(EnTete + string.Concat(Enumerable.Repeat($"| 2026-11-01 | {Donnee} | {Donnee} | Applied |\n", LectureDUnSuiviCareerOps.LignesMaximales + 1))))),
                await StatutAsync(Importer(api, Encoding.UTF8.GetBytes($"Suivi de {Donnee}\n" + EnTete))),

                // Lignes gardées mal désignées ; corps illisibles : champ inconnu, répété, type inattendu, base64 illisible ;
                // corps trop gros.
                await StatutAsync(Importer(api, Suivi, 99)),
                await StatutAsync(api.EcrireAsync(HttpMethod.Post, RouteDeLImport, $$"""{"contenu":"{{Convert.ToBase64String(Suivi)}}","{{Donnee}}":"{{Donnee}}"}""")),
                await StatutAsync(api.EcrireAsync(HttpMethod.Post, RouteDeLApercu, $$"""{"contenu":"{{Convert.ToBase64String(Suivi)}}","contenu":"{{Convert.ToBase64String(Suivi)}}"}""")),
                await StatutAsync(api.EcrireAsync(HttpMethod.Post, RouteDeLImport, $$"""{"contenu":"{{Convert.ToBase64String(Suivi)}}","garder":["{{Donnee}}"]}""")),
                await StatutAsync(api.EcrireAsync(HttpMethod.Post, RouteDeLApercu, $$"""{"contenu":"{{Donnee}}"}""")),
                await StatutAsync(Importer(api, [.. Encoding.UTF8.GetBytes(Donnee), .. new byte[4_800_000]])),

                // Une requête d'une autre origine.
                await StatutAsync(api.EnvoyerAsync(HttpMethod.Post, RouteDeLImport, jeton: true, requete =>
                {
                    requete.Headers.Add("Origin", "http://exemple.invalid");
                    requete.Content = new StringContent(Corps(Suivi), Encoding.UTF8, "application/json");
                })),
            ];

            // Porte fermée, pendant une restauration : refusé par 503.
            var porte = api.Services.GetRequiredService<PorteDeLaBase>();
            Assert.True(await porte.FermerAsync(TimeSpan.FromSeconds(10), TimeProvider.System, TestContext.Current.CancellationToken));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, await StatutAsync(Importer(api, Suivi)));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, await StatutAsync(Examiner(api, Suivi)));
            porte.Ouvrir();

            // Sans copie possible de la base avant l'import, refusé par 409 : le dossier des sauvegardes par défaut est
            // remplacé par un fichier.
            var parDefaut = api.Services.GetRequiredService<DossierDeLaBase>().DossierDesSauvegardes;
            await AppelsDesSauvegardes.DeplacerOuRetirerAsync(parDefaut, parDefaut + "-de-cote");
            await File.WriteAllBytesAsync(parDefaut, [], TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Conflict, await StatutAsync(Importer(api, Suivi)));
            await AppelsDesSauvegardes.DeplacerOuRetirerAsync(parDefaut, null);
            await AppelsDesSauvegardes.DeplacerOuRetirerAsync(parDefaut + "-de-cote", parDefaut);
        }

        Assert.Equal(
            [
                HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK,
                HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest,
                HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest,
                HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest,
                HttpStatusCode.RequestEntityTooLarge, HttpStatusCode.Forbidden,
            ],
            statuts);

        var entrees = capture.Entrees.ToArray();
        // Témoins : la capture a reçu les niveaux les plus bavards ; l'import et ses refus se sont notés, en comptes et en
        // sortes seulement.
        Assert.Contains(entrees, entree => entree.StartsWith(nameof(LogLevel.Trace) + " ", StringComparison.Ordinal));
        Assert.Contains(entrees, entree => entree.Contains("Suivi career-ops examiné : 7 lignes, 1 à importer, 2 doublons possibles, 1 écartées, 1 pas envoyées, 2 invalides.", StringComparison.Ordinal));
        Assert.Contains(entrees, entree => entree.Contains("Suivi career-ops importé : 2 candidatures importées, 2 écartées, 1 pas envoyées, 2 invalides.", StringComparison.Ordinal));
        Assert.Contains(entrees, entree => entree.Contains("Import d'un suivi career-ops : copie de la base faite avant lui.", StringComparison.Ordinal));
        Assert.Contains(entrees, entree => entree.Contains("Import du suivi refusé : lignes gardées mal désignées.", StringComparison.Ordinal));
        Assert.Contains(entrees, entree => entree.Contains("Import du suivi refusé : la copie de la base avant lui n'a pas pu se faire (IOException).", StringComparison.Ordinal));
        foreach (var sorte in Enum.GetNames<SorteDeRefusDuSuivi>())
        {
            Assert.Contains(entrees, entree => entree.Contains($"Suivi career-ops refusé ({sorte}).", StringComparison.Ordinal));
        }

        Assert.DoesNotContain(entrees, entree => entree.Contains(Donnee, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(entrees, entree => entree.Contains(Convert.ToBase64String(Suivi)[..40], StringComparison.Ordinal));
        foreach (var forme in FormesTirees())
        {
            Assert.DoesNotContain(entrees, entree => entree.Contains(forme, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Theory]
    [InlineData(RouteDeLApercu)]
    [InlineData(RouteDeLImport)]
    public async Task Une_exception_pendant_l_import_n_ecrit_que_son_type(string route)
    {
        var capture = new CaptureDesJournaux();
        await using (var api = await ApiLancee.LancerAsync(builder =>
        {
            ToutJournaliser(builder, capture);
            builder.ConfigureTestServices(services => services.AddScoped<IDepotDesCandidatures>(_ => new DepotEnPanne(Donnee)));
        }))
        {
            using var reponse = await api.EcrireAsync(HttpMethod.Post, route, Corps(Suivi));
            Assert.Equal(HttpStatusCode.InternalServerError, reponse.StatusCode);
        }

        var entrees = capture.Entrees.ToArray();
        Assert.Contains(entrees, entree => entree.Contains("Erreur inattendue pendant une requête (InvalidOperationException).", StringComparison.Ordinal));
        Assert.DoesNotContain(entrees, entree => entree.Contains(Donnee, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(entrees, entree => entree.Contains("Panne simulée", StringComparison.Ordinal));
    }

    // Ce que le cœur tire des lignes du suivi : la clé de leur entreprise et leur poste normalisé.
    private static IEnumerable<string> FormesTirees() =>
        [.. Entreprises.Select(CleDEntreprise.De), .. Postes.Select(PosteNormalise.De), PosteNormalise.De(Donnee)];

    private static Task<HttpResponseMessage> Examiner(ApiLancee api, byte[] contenu) =>
        api.EcrireAsync(HttpMethod.Post, RouteDeLApercu, Corps(contenu));

    private static Task<HttpResponseMessage> Importer(ApiLancee api, byte[] contenu, params int[] garder) =>
        api.EcrireAsync(HttpMethod.Post, RouteDeLImport, Corps(contenu, garder));

    private static void ToutJournaliser(IWebHostBuilder builder, CaptureDesJournaux capture) =>
        builder
            .ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(LesPlusBavards))
            .ConfigureLogging(journaux => journaux.AddProvider(capture));

    private static async Task<HttpStatusCode> StatutAsync(Task<HttpResponseMessage> envoi)
    {
        using var reponse = await envoi;
        return reponse.StatusCode;
    }
}
