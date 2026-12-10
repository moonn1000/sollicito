using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Sollicito.Api.Tests.Outils;
using Sollicito.Application.Candidatures;
using Sollicito.Application.Contacts;
using Sollicito.Application.Relances;
using Sollicito.Application.Sauvegardes;
using Sollicito.Domain.Candidatures;
using Sollicito.Domain.Contacts;
using Sollicito.Domain.Entreprises;
using Sollicito.Infrastructure.Persistance;
using static Sollicito.Api.Tests.Outils.AppelsDeLImport;

namespace Sollicito.Api.Tests;

/// <summary>
/// L'import du suivi de career-ops (#64, ADR-0022), par l'API sur une vraie base SQLite : l'aperçu qui n'écrit rien,
/// l'import en une seule transaction, les statuts rejoués par les passages permis, le doublon contre la base et dans le
/// fichier, l'accord ligne par ligne, les refus du fichier et du corps. Toutes les données sont fictives.
/// </summary>
public sealed class ImportDuSuiviCareerOpsTests
{
    private const string RouteDeLApercu = "/api/candidatures/import/apercu";
    private const string RouteDeLImport = "/api/candidatures/import";

    // L'horloge des tests : le 18 novembre 2026, 13:30 UTC. Une candidature déjà en base : Comptable chez Lumière Verte SA,
    // envoyée le 10 novembre.
    //  ligne 5 déjà enregistrée ; 6 doublon possible de la base (même entreprise, même poste, autre jour) ; 7 à importer,
    //  Hired ; 8 pas envoyée ; 9 invalide (date et statut) ; 10 en double de la ligne 7 ; 11 doublon possible de la
    //  ligne 7 ; 12 mal formée ; 13 à importer, Rejected, entreprise neuve sous sa forme en capitales.
    private static readonly byte[] Suivi = Encoding.UTF8.GetBytes(string.Join('\n',
        "# Applications Tracker",
        "",
        "| # | Date | Company | Role | Score | Status | PDF | Report | Notes |",
        "|---|------|---------|------|-------|--------|-----|--------|-------|",
        "| 1 | 2026-11-10 | LUMIÈRE VERTE | comptable | 4.1/5 | Applied | ✅ | — | Note fictive |",
        "| 2 | 2026-11-12 | Lumière Verte SA | Comptable | 4.0/5 | Responded | — | — | — |",
        "| 3 | 2026-11-01 | Brasserie Lune Rousse | Brasseur | 4.5/5 | Hired | — | — | — |",
        "| 4 | 2026-11-02 | Atelier Fictif | Soudeur | 2.0/5 | Discarded | — | — | — |",
        "| 5 | 20/11/2026 | Atelier Fictif | Soudeur | 3.0/5 | Entrevista | — | — | — |",
        "| 6 | 2026-11-01 | Brasserie Lune Rousse SRL | brasseur | 4.4/5 | Interview | — | — | — |",
        "| 7 | 2026-11-03 | Brasserie Lune Rousse | Brasseur | 4.4/5 | Offer | — | — | — |",
        "| 8 | 2026-11-04 | Garage Fictif | Mécanicien |",
        "| 9 | 2026-11-05 | GARAGE DU PONT FICTIF | Mécanicien | 3.5/5 | rejected | — | — | — |",
        ""));

    private static async Task<(ApiLancee Api, int Enregistree)> LancerAsync()
    {
        var api = await ApiLancee.LancerAsync(new HorlogeDeTest().Utiliser);
        var enregistree = AppelsDuSuivi.IdDe(await api.EnregistrerAvecSuccesAsync("Lumière Verte SA", "Comptable", "2026-11-10T10:00"));
        return (api, enregistree);
    }

    [Fact]
    public async Task L_apercu_dit_le_sort_de_chaque_ligne_sans_rien_ecrire()
    {
        var (api, enregistree) = await LancerAsync();
        await using var _ = api;

        var apercu = await ExaminerAvecSuccesAsync(api, Suivi);

        Assert.Equal(
            new Dictionary<int, string>
            {
                [5] = "dejaEnregistree", [6] = "doublonPossible", [7] = "aImporter", [8] = "pasEnvoyee", [9] = "invalide",
                [10] = "enDouble", [11] = "doublonPossible", [12] = "invalide", [13] = "aImporter",
            },
            Sorts(apercu));
        Assert.Equal(enregistree, Ligne(apercu, 5)["trouvee"]!["id"]!.GetValue<int>());
        Assert.Equal(enregistree, Ligne(apercu, 6)["doublons"]![0]!["id"]!.GetValue<int>());
        Assert.Equal("Acceptee", Ligne(apercu, 7)["statut"]!.GetValue<string>());
        Assert.Equal("2026-10-31T23:00:00Z", Ligne(apercu, 7)["envoyeeLe"]!.GetValue<string>());
        Assert.Null(Ligne(apercu, 8)["entreprise"]);
        Assert.Equal(["date", "status"], Ligne(apercu, 9)["refus"]!.AsObject().Select(paire => paire.Key).Order(StringComparer.Ordinal));
        Assert.Null(Ligne(apercu, 9)["entreprise"]);
        Assert.Equal(7, Ligne(apercu, 10)["ligneDOrigine"]!.GetValue<int>());
        Assert.Equal([7], Ligne(apercu, 11)["lignesDuFichier"]!.AsArray().Select(numero => numero!.GetValue<int>()));
        Assert.Equal([JugementDUneLigneDuSuivi.LigneMalFormee], Ligne(apercu, 12)["refus"]!["ligne"]!.AsArray().Select(motif => motif!.GetValue<string>()));
        Assert.Equal("Company", apercu["colonnes"]!["company"]!.GetValue<string>());
        Assert.Equal(2, apercu["comptes"]!["aImporter"]!.GetValue<int>());

        Assert.Single(await api.ListerAsync());
    }

    [Fact]
    public async Task L_import_enregistre_les_lignes_admises_et_le_doublon_garde_aux_statuts_rejoues_sans_relance()
    {
        var (api, enregistree) = await LancerAsync();
        await using var __ = api;

        var compteRendu = await ImporterAvecSuccesAsync(api, Suivi, 11);

        Assert.Equal("importee", Sorts(compteRendu)[7]);
        Assert.Equal("importee", Sorts(compteRendu)[11]);
        Assert.Equal("doublonPossible", Sorts(compteRendu)[6]);

        // Le doublon possible gardé garde ses doublons : la ligne 7 du fichier, aucune candidature en base.
        Assert.Equal([7], Ligne(compteRendu, 11)["lignesDuFichier"]!.AsArray().Select(numero => numero!.GetValue<int>()));
        Assert.Empty(Ligne(compteRendu, 11)["doublons"]!.AsArray());
        Assert.Equal(3, compteRendu["comptes"]!["importees"]!.GetValue<int>());
        Assert.Equal(4, (await api.ListerAsync()).Count);

        var embauchee = await api.FicheAsync(Ligne(compteRendu, 7)["candidature"]!.GetValue<int>());
        Assert.Equal("Acceptee", embauchee["statut"]!.GetValue<string>());
        Assert.Equal("Brasserie Lune Rousse", embauchee["entreprise"]!["nom"]!.GetValue<string>());
        Assert.Equal("2026-10-31T23:00:00Z", embauchee["envoyeeLe"]!.GetValue<string>());
        Assert.Equal(3, embauchee["historique"]!.AsArray().Count);
        Assert.Empty(embauchee["relances"]!.AsArray());

        var refusee = await api.FicheAsync(Ligne(compteRendu, 13)["candidature"]!.GetValue<int>());
        Assert.Equal("Refusee", refusee["statut"]!.GetValue<string>());
        Assert.Equal("GARAGE DU PONT FICTIF", refusee["entreprise"]!["nom"]!.GetValue<string>());

        // Réimporté, le même fichier n'ajoute rien.
        var reimport = await ImporterAvecSuccesAsync(api, Suivi, 6);
        Assert.Equal(1, reimport["comptes"]!["importees"]!.GetValue<int>());
        Assert.Equal("dejaEnregistree", Sorts(reimport)[7]);
        Assert.Equal("dejaEnregistree", Sorts(reimport)[11]);
        Assert.Equal("importee", Sorts(reimport)[6]);
        Assert.Equal(enregistree, Ligne(reimport, 6)["doublons"]![0]!["id"]!.GetValue<int>());
        Assert.Empty(Ligne(reimport, 6)["lignesDuFichier"]!.AsArray());
    }

    [Fact]
    public async Task Les_passages_rejoues_se_corrigent_un_a_un_jusqu_a_envoyee()
    {
        await using var api = await ApiLancee.LancerAsync(new HorlogeDeTest().Utiliser);
        var suivi = Encoding.UTF8.GetBytes("| Date | Entreprise | Rôle | Statut |\n|---|---|---|---|\n| 2026-11-01 | Lumière Verte SA | Comptable | Hired |\n");

        var id = Ligne(await ImporterAvecSuccesAsync(api, suivi), 3)["candidature"]!.GetValue<int>();

        Assert.Equal("Proposition", (await api.CorrigerAvecSuccesAsync(id))["statut"]!.GetValue<string>());
        Assert.Equal("Entretien", (await api.CorrigerAvecSuccesAsync(id))["statut"]!.GetValue<string>());
        var fiche = await api.CorrigerAvecSuccesAsync(id);
        Assert.Equal("Envoyee", fiche["statut"]!.GetValue<string>());
        Assert.Null(fiche["correction"]);
    }

    [Fact]
    public async Task Les_passages_de_plusieurs_candidatures_d_un_meme_import_se_corrigent_chacune_jusqu_a_envoyee()
    {
        // Tous les passages d'un import s'enregistrent ensemble : chaque candidature doit pourtant les garder dans leur
        // ordre, sur lequel compte la correction du dernier changement.
        await using var api = await ApiLancee.LancerAsync(new HorlogeDeTest().Utiliser);
        var suivi = Encoding.UTF8.GetBytes(string.Join('\n',
            "| Date | Company | Role | Status |",
            "|---|---|---|---|",
            "| 2026-11-01 | Alpha Fictif | Comptable | Hired |",
            "| 2026-11-02 | Beta Fictif | Comptable | Offer |",
            "| 2026-11-03 | Gamma Fictif | Comptable | Rejected |",
            "| 2026-11-04 | Delta Fictif | Comptable | Hired |",
            "| 2026-11-05 | Alpha Fictif | Brasseur | Interview |",
            "| 2026-11-06 | Epsilon Fictif | Comptable | Hired |",
            ""));

        var compteRendu = await ImporterAvecSuccesAsync(api, suivi);

        foreach (var (numero, statuts) in new (int, string[])[]
        {
            (8, ["Proposition", "Entretien", "Envoyee"]),
            (7, ["Envoyee"]),
            (6, ["Proposition", "Entretien", "Envoyee"]),
            (5, ["Envoyee"]),
            (4, ["Entretien", "Envoyee"]),
            (3, ["Proposition", "Entretien", "Envoyee"]),
        })
        {
            var id = Ligne(compteRendu, numero)["candidature"]!.GetValue<int>();
            foreach (var statut in statuts)
            {
                Assert.Equal(statut, (await api.CorrigerAvecSuccesAsync(id))["statut"]!.GetValue<string>());
            }
        }
    }

    [Fact]
    public async Task Un_fichier_hors_du_format_est_refuse_en_entier_sans_rien_importer()
    {
        var (api, _) = await LancerAsync();
        await using var __ = api;

        using var reponse = await api.EcrireAsync(HttpMethod.Post, RouteDeLImport, Corps(Encoding.UTF8.GetBytes("| Date | Empresa | Puesto | Status |\n|---|---|---|---|\n| 2026-11-01 | A | B | Applied |\n")));

        Assert.Equal(HttpStatusCode.BadRequest, reponse.StatusCode);
        var probleme = await AppelsDesCandidatures.LireAsync(reponse);
        Assert.Equal("Le fichier n'est pas importé : il ne suit pas le format.", probleme["title"]!.GetValue<string>());
        Assert.Equal([LectureDUnSuiviCareerOps.MessageAucunTableau], probleme["errors"]!["contenu"]!.AsArray().Select(motif => motif!.GetValue<string>()));
        Assert.Single(await api.ListerAsync());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(7, 7)]
    [InlineData(14)]
    public async Task Des_lignes_gardees_mal_designees_refusent_l_import(params int[] garder)
    {
        var (api, _) = await LancerAsync();
        await using var __ = api;

        using var reponse = await api.EcrireAsync(HttpMethod.Post, RouteDeLImport, Corps(Suivi, garder));

        Assert.Equal(HttpStatusCode.BadRequest, reponse.StatusCode);
        Assert.NotNull((await AppelsDesCandidatures.LireAsync(reponse))["errors"]!["garder"]);
        Assert.Single(await api.ListerAsync());
    }

    [Fact]
    public async Task Un_corps_de_plus_de_6_mio_est_refuse_avant_d_etre_lu()
    {
        var (api, _) = await LancerAsync();
        await using var __ = api;

        using var reponse = await api.EcrireAsync(HttpMethod.Post, RouteDeLImport, Corps(new byte[4_800_000]));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, reponse.StatusCode);
        Assert.Single(await api.ListerAsync());
    }

    [Fact]
    public async Task Une_ligne_ne_montre_que_ses_dix_doublons_les_plus_proches_et_leur_nombre()
    {
        await using var api = await ApiLancee.LancerAsync(new HorlogeDeTest().Utiliser);
        static byte[] Comptable(params int[] jours) => Encoding.UTF8.GetBytes(
            "| Date | Company | Role | Status |\n|---|---|---|---|\n"
            + string.Concat(jours.Select(jour => $"| 2026-11-{jour:D2} | Lumière Verte SA | Comptable | Applied |\n")));

        // Douze lignes, du 1er au 12 novembre (lignes 3 à 14) : la dernière a onze doublons possibles plus haut, dont elle
        // ne montre que les dix plus proches, les lignes 4 à 13.
        var douze = Comptable([.. Enumerable.Range(1, 12)]);
        var derniere = Ligne(await ExaminerAvecSuccesAsync(api, douze), 14);
        Assert.Equal(Enumerable.Range(4, 10), derniere["lignesDuFichier"]!.AsArray().Select(numero => numero!.GetValue<int>()));
        Assert.Equal(11, derniere["nombreDeLignesDuFichier"]!.GetValue<int>());
        Assert.Empty(derniere["doublons"]!.AsArray());
        Assert.Equal(0, derniere["nombreDeDoublons"]!.GetValue<int>());

        // Les douze importées, une ligne du 17 novembre montre les dix plus proches en base, du 3 au 12, dans leur ordre.
        var importees = await ImporterAvecSuccesAsync(api, douze, [.. Enumerable.Range(4, 11)]);
        var ligne = Ligne(await ExaminerAvecSuccesAsync(api, Comptable(17)), 3);
        Assert.Equal(
            Enumerable.Range(5, 10).Select(numero => Ligne(importees, numero)["candidature"]!.GetValue<int>()),
            ligne["doublons"]!.AsArray().Select(doublon => doublon!["id"]!.GetValue<int>()));
        Assert.Equal(12, ligne["nombreDeDoublons"]!.GetValue<int>());
        Assert.Equal(0, ligne["nombreDeLignesDuFichier"]!.GetValue<int>());
    }

    private static readonly string Petit =Convert.ToBase64String(Encoding.UTF8.GetBytes("| Date | Company | Role | Status |\n|---|---|---|---|\n| 2026-11-01 | Lumière Verte SA | Comptable | Applied |\n"));

    public static TheoryData<string, string> CorpsEtrangers => new()
    {
        { RouteDeLApercu, $$"""{"contenu":"{{Petit}}","nom":"applications.md"}""" },
        { RouteDeLApercu, $$"""{"contenu":"{{Petit}}","garder":[3]}""" },
        { RouteDeLImport, $$"""{"contenu":"{{Petit}}","chemin":"C:\\applications.md"}""" },
        { RouteDeLImport, $$"""{"contenu":"{{Petit}}","contenu":"{{Petit}}"}""" },
        { RouteDeLImport, $$"""{"contenu":"{{Petit}}","Contenu":"{{Petit}}"}""" },
        { RouteDeLImport, """{"contenu":42}""" },
        { RouteDeLImport, """{"contenu":"pas du base64 !"}""" },
        { RouteDeLImport, $$"""{"contenu":"{{Petit}}","garder":"3"}""" },
        { RouteDeLImport, $$"""{"contenu":"{{Petit}}","garder":["3"]}""" },
    };

    [Theory]
    [MemberData(nameof(CorpsEtrangers))]
    public async Task Un_corps_etranger_est_illisible_et_n_importe_rien(string route, string corps)
    {
        var (api, _) = await LancerAsync();
        await using var __ = api;

        using var reponse = await api.EcrireAsync(HttpMethod.Post, route, corps);

        Assert.Equal(HttpStatusCode.BadRequest, reponse.StatusCode);
        Assert.Single(await api.ListerAsync());
    }

    [Fact]
    public async Task L_import_seul_est_precede_d_une_copie_de_la_base_et_sans_elle_rien_n_est_ecrit()
    {
        var (api, _) = await LancerAsync();
        await using var __ = api;
        await api.AttendreLaPremiereVerificationAsync();
        var parDefaut = api.Services.GetRequiredService<DossierDeLaBase>().DossierDesSauvegardes;

        // L'aperçu, un fichier refusé et un accord mal formé ne font aucune copie.
        await ExaminerAvecSuccesAsync(api, Suivi);
        Assert.Equal(HttpStatusCode.BadRequest, await StatutAsync(api.EcrireAsync(HttpMethod.Post, RouteDeLImport, Corps(Encoding.UTF8.GetBytes("Aucun tableau.\n")))));
        Assert.Equal(HttpStatusCode.BadRequest, await StatutAsync(api.EcrireAsync(HttpMethod.Post, RouteDeLImport, Corps(Suivi, [2]))));
        Assert.DoesNotContain(api.Sauvegardes().Etat.Copies, gardee => gardee.Sorte == SorteDeCopie.AvantRestauration);

        // Le dossier des sauvegardes par défaut remplacé par un fichier : la copie ne peut pas s'y écrire, rien n'est importé.
        await AppelsDesSauvegardes.DeplacerOuRetirerAsync(parDefaut, parDefaut + "-de-cote");
        await File.WriteAllBytesAsync(parDefaut, [], TestContext.Current.CancellationToken);
        using (var reponse = await api.EcrireAsync(HttpMethod.Post, RouteDeLImport, Corps(Suivi)))
        {
            Assert.Equal(HttpStatusCode.Conflict, reponse.StatusCode);
            Assert.Equal("L'import n'est pas fait : la copie de la base, avant lui, n'a pas pu se faire.", (await AppelsDesCandidatures.LireAsync(reponse))["title"]!.GetValue<string>());
        }

        Assert.Single(await api.ListerAsync());
        Assert.Equal(["Lumière Verte SA"], await api.EntreprisesEnBaseAsync());

        // Le dossier revenu, l'import se fait, précédé de sa copie : elle porte la base d'avant lui.
        await AppelsDesSauvegardes.DeplacerOuRetirerAsync(parDefaut, null);
        await AppelsDesSauvegardes.DeplacerOuRetirerAsync(parDefaut + "-de-cote", parDefaut);
        await ImporterAvecSuccesAsync(api, Suivi);
        var copie = Assert.Single(api.Sauvegardes().Etat.Copies, gardee => gardee.Sorte == SorteDeCopie.AvantRestauration);
        Assert.Equal(["Comptable"], AppelsDesSauvegardes.PostesDe(Path.Combine(parDefaut, copie.Nom)));
        Assert.Equal(3, (await api.ListerAsync()).Count);
    }

    [Fact]
    public async Task Si_la_base_a_change_depuis_l_apercu_l_import_fait_foi()
    {
        await using var api = await ApiLancee.LancerAsync(new HorlogeDeTest().Utiliser);
        var suivi = Encoding.UTF8.GetBytes("| Date | Company | Role | Status |\n|---|---|---|---|\n| 2026-11-10 | Lumière Verte SA | Comptable | Applied |\n| 2026-11-12 | Lumière Verte SA | Chauffeur | Applied |\n");
        Assert.Equal(["aImporter", "aImporter"], Sorts(await ExaminerAvecSuccesAsync(api, suivi)).Values);

        // Entre l'aperçu et l'import, la ligne 3 est saisie à la main, et une autre candidature fait de la ligne 4 un
        // doublon possible : sans accord, elle est écartée.
        await api.EnregistrerAvecSuccesAsync("Lumière Verte SA", "Comptable", "2026-11-10T10:00");
        await api.EnregistrerAvecSuccesAsync("Lumière Verte SA", "Chauffeur", "2026-11-05T10:00");
        var compteRendu = await ImporterAvecSuccesAsync(api, suivi);

        Assert.Equal("dejaEnregistree", Sorts(compteRendu)[3]);
        Assert.Equal("doublonPossible", Sorts(compteRendu)[4]);
        Assert.Equal(2, (await api.ListerAsync()).Count);
    }

    [Fact]
    public async Task Deux_imports_simultanes_du_meme_fichier_n_importent_chaque_ligne_qu_une_fois()
    {
        var (api, _) = await LancerAsync();
        await using var __ = api;

        var reponses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => api.EcrireAsync(HttpMethod.Post, RouteDeLImport, Corps(Suivi, [6, 11]))));

        Assert.All(reponses, reponse => Assert.Equal(HttpStatusCode.OK, reponse.StatusCode));
        foreach (var reponse in reponses)
        {
            reponse.Dispose();
        }

        // La candidature enregistrée, puis les lignes 6, 7, 11 et 13 : une seule fois chacune.
        Assert.Equal(5, (await api.ListerAsync()).Count);
        Assert.Equal(["Brasserie Lune Rousse", "GARAGE DU PONT FICTIF", "Lumière Verte SA"], await api.EntreprisesEnBaseAsync());
    }

    [Fact]
    public async Task Une_panne_au_milieu_de_l_import_ne_laisse_ni_candidature_ni_entreprise()
    {
        await using var api = await ApiLancee.LancerAsync(builder =>
        {
            new HorlogeDeTest().Utiliser(builder);
            builder.ConfigureTestServices(DepotQuiTombeAvantDeValider.Remplacer);
        });
        await api.EnregistrerAvecSuccesAsync("Lumière Verte SA", "Comptable", "2026-11-10T10:00");

        using var reponse = await api.EcrireAsync(HttpMethod.Post, RouteDeLImport, Corps(Suivi, [6]));

        Assert.Equal(HttpStatusCode.InternalServerError, reponse.StatusCode);
        Assert.Single(await api.ListerAsync());
        Assert.Equal(["Lumière Verte SA"], await api.EntreprisesEnBaseAsync());
    }

    private static async Task<HttpStatusCode> StatutAsync(Task<HttpResponseMessage> envoi)
    {
        using var reponse = await envoi;
        return reponse.StatusCode;
    }

    private static async Task<JsonObject> ExaminerAvecSuccesAsync(ApiLancee api, byte[] contenu)
    {
        using var reponse = await api.EcrireAsync(HttpMethod.Post, RouteDeLApercu, Corps(contenu));
        Assert.Equal(HttpStatusCode.OK, reponse.StatusCode);
        return (await AppelsDesCandidatures.LireAsync(reponse)).AsObject();
    }

    private static async Task<JsonObject> ImporterAvecSuccesAsync(ApiLancee api, byte[] contenu, params int[] garder)
    {
        using var reponse = await api.EcrireAsync(HttpMethod.Post, RouteDeLImport, Corps(contenu, garder));
        Assert.Equal(HttpStatusCode.OK, reponse.StatusCode);
        return (await AppelsDesCandidatures.LireAsync(reponse)).AsObject();
    }

    /// <summary>
    /// Le vrai dépôt des candidatures, dont l'écriture tombe en panne après avoir ajouté les candidatures d'un lot, avant
    /// d'être validée : entreprises neuves, candidatures et passages sont écrits dans la transaction, puis abandonnés.
    /// </summary>
    private sealed class DepotQuiTombeAvantDeValider(IDepotDesCandidatures reel) : IDepotDesCandidatures
    {
        public static void Remplacer(IServiceCollection services)
        {
            var origine = services.Last(service => service.ServiceType == typeof(IDepotDesCandidatures));
            services.AddScoped<IDepotDesCandidatures>(fournisseur =>
                new DepotQuiTombeAvantDeValider((IDepotDesCandidatures)ActivatorUtilities.CreateInstance(fournisseur, origine.ImplementationType!)));
        }

        public async Task<IEcritureDesCandidatures> CommencerUneEcritureAsync(CancellationToken annulation) =>
            new Ecriture(await reel.CommencerUneEcritureAsync(annulation));

        public Task<IReadOnlyList<CandidatureListee>> ListerAsync(CancellationToken annulation) => reel.ListerAsync(annulation);

        public Task<IReadOnlyList<EntrepriseConnue>> ListerLesEntreprisesAsync(CancellationToken annulation) => reel.ListerLesEntreprisesAsync(annulation);

        public Task<CandidatureSuivie?> TrouverAsync(int id, CancellationToken annulation) => reel.TrouverAsync(id, annulation);

        public Task<IReadOnlyList<ContactConnu>?> ListerLesContactsAsync(int entrepriseId, CancellationToken annulation) => reel.ListerLesContactsAsync(entrepriseId, annulation);

        public Task<IReadOnlyList<RelanceSignalee>> ListerLesRelancesAFaireAsync(DateOnly auPlusTardLe, CancellationToken annulation) => reel.ListerLesRelancesAFaireAsync(auPlusTardLe, annulation);

        public Task<RelancePourLeBrouillon?> LireLaRelancePourLeBrouillonAsync(int relanceId, CancellationToken annulation) => reel.LireLaRelancePourLeBrouillonAsync(relanceId, annulation);

        private sealed class Ecriture(IEcritureDesCandidatures reelle) : IEcritureDesCandidatures
        {
            private bool _lotAjoute;

            public Task<Entreprise?> TrouverLEntrepriseAsync(string cle, CancellationToken annulation) => reelle.TrouverLEntrepriseAsync(cle, annulation);

            public Task<bool> EntrepriseExisteAsync(int entrepriseId, CancellationToken annulation) => reelle.EntrepriseExisteAsync(entrepriseId, annulation);

            public Task<int> CompterLesCandidaturesAsync(int entrepriseId, CancellationToken annulation) => reelle.CompterLesCandidaturesAsync(entrepriseId, annulation);

            public Task<int> CompterLesOffresAsync(int entrepriseId, CancellationToken annulation) => reelle.CompterLesOffresAsync(entrepriseId, annulation);

            public Task<IReadOnlyList<CandidatureDUneEntreprise>> ListerLesCandidaturesAsync(int entrepriseId, CancellationToken annulation) => reelle.ListerLesCandidaturesAsync(entrepriseId, annulation);

            public Task<OffreAPostuler?> TrouverLOffreAPostulerAsync(int offreId, CancellationToken annulation) => reelle.TrouverLOffreAPostulerAsync(offreId, annulation);

            public Task<CandidatureSuivie?> TrouverLaCandidatureAsync(int id, CancellationToken annulation) => reelle.TrouverLaCandidatureAsync(id, annulation);

            public Task<bool> SupprimerLaCandidatureAsync(int id, CancellationToken annulation) => reelle.SupprimerLaCandidatureAsync(id, annulation);

            public Task<Contact?> TrouverLeContactAsync(int id, CancellationToken annulation) => reelle.TrouverLeContactAsync(id, annulation);

            public Task<bool> SupprimerLeContactAsync(int id, CancellationToken annulation) => reelle.SupprimerLeContactAsync(id, annulation);

            public Task AjouterAsync(Entreprise entreprise, CancellationToken annulation) => reelle.AjouterAsync(entreprise, annulation);

            public Task AjouterAsync(Candidature candidature, CancellationToken annulation) => reelle.AjouterAsync(candidature, annulation);

            public async Task AjouterAsync(IReadOnlyList<Candidature> candidatures, CancellationToken annulation)
            {
                await reelle.AjouterAsync(candidatures, annulation);
                _lotAjoute = true;
            }

            public Task AjouterAsync(Contact contact, CancellationToken annulation) => reelle.AjouterAsync(contact, annulation);

            public Task ValiderAsync(CancellationToken annulation) =>
                _lotAjoute ? throw new InvalidOperationException("Panne simulée avant de valider l'import.") : reelle.ValiderAsync(annulation);

            public ValueTask DisposeAsync() => reelle.DisposeAsync();
        }
    }
}
