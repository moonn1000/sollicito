using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Sollicito.Api.Tests.Outils;
using Sollicito.Application.Candidatures;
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
        var (api, _) = await LancerAsync();
        await using var __ = api;

        var compteRendu = await ImporterAvecSuccesAsync(api, Suivi, 11);

        Assert.Equal("importee", Sorts(compteRendu)[7]);
        Assert.Equal("importee", Sorts(compteRendu)[11]);
        Assert.Equal("doublonPossible", Sorts(compteRendu)[6]);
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
}
