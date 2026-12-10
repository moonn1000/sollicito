using Sollicito.Application.Candidatures;
using Sollicito.Domain.Candidatures;
using Sollicito.Domain.Entreprises;
using Sollicito.Domain.Temps;

namespace Sollicito.Application.Tests;

/// <summary>
/// Le jugement d'une ligne du suivi de career-ops (#64, ADR-0022, « Ce que devient une ligne » et « Les statuts ») : le
/// nombre de cellules, puis le statut, puis les quatre cellules ensemble. Données fictives.
/// </summary>
public sealed class JugementDUneLigneDuSuiviTests
{
    private static readonly TimeZoneInfo Bruxelles = TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time");

    // Le 24 novembre 2026, 09:00 UTC (10:00 à Bruxelles).
    private static readonly DateTime Maintenant = new(2026, 11, 24, 9, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("Applied", StatutDeCandidature.Envoyee)]
    [InlineData("responded", StatutDeCandidature.Envoyee)]
    [InlineData("ASSESSMENT", StatutDeCandidature.Envoyee)]
    [InlineData("Interview", StatutDeCandidature.Entretien)]
    [InlineData("offer", StatutDeCandidature.Proposition)]
    [InlineData("Hired", StatutDeCandidature.Acceptee)]
    [InlineData("Rejected", StatutDeCandidature.Refusee)]
    public void Un_statut_de_la_table_mene_a_son_statut_de_sollicito_a_la_casse_pres(string statut, StatutDeCandidature attendu)
    {
        var admise = Admise(Juger("2026-06-20", "Lumière Verte SA", "Comptable", statut));

        Assert.Equal(attendu, admise.Statut);
    }

    [Fact]
    public void Une_ligne_admise_porte_l_envoi_a_00_00_heure_du_poste_et_ce_qui_la_compare()
    {
        var admise = Admise(Juger("2026-06-20", "  Lumière Verte SA  ", "Comptable", "Applied"));

        // 00:00 à Bruxelles, à l'heure d'été (UTC+2).
        Assert.Equal(new DateTime(2026, 6, 19, 22, 0, 0, DateTimeKind.Utc), admise.EnvoyeeLe);
        Assert.Equal(new DateOnly(2026, 6, 20), admise.Jour);
        Assert.Equal("Lumière Verte SA", admise.NomDeLEntreprise);
        Assert.Equal(CleDEntreprise.De("Lumière Verte SA"), admise.Cle);
        Assert.Equal("comptable", admise.PosteNormalise);
    }

    [Fact]
    public void Une_ligne_du_jour_est_admise_a_00_00()
    {
        Assert.Equal(new DateOnly(2026, 11, 24), Admise(Juger("2026-11-24", "Lumière Verte SA", "Comptable", "Applied")).Jour);
    }

    [Theory]
    [InlineData("Evaluated")]
    [InlineData("skip")]
    [InlineData("SKIP")]
    [InlineData("Discarded")]
    public void Une_ligne_pas_envoyee_n_est_pas_jugee_plus_loin(string statut)
    {
        Assert.IsType<SortDUneLigneDuSuivi.PasEnvoyee>(Juger("pas une date", "?", "", statut));
    }

    [Fact]
    public void Les_quatre_cellules_se_jugent_ensemble_et_chaque_refus_donne_son_motif_sous_sa_colonne()
    {
        var refus = Assert.IsType<SortDUneLigneDuSuivi.Invalide>(Juger("20/06/2026", "?", "", "Entrevista")).Refus;

        Entreprise.EssayerDeLireLeNom("?", out _, out var refusDuNom);
        Candidature.EssayerDeLireLePoste("", out _, out var refusDuPoste);
        Assert.Equal(["company", "date", "role", "status"], refus.Keys.Order(StringComparer.Ordinal));
        Assert.Equal([JugementDUneLigneDuSuivi.DateIllisible], refus["date"]);
        Assert.Equal([refusDuNom!], refus["company"]);
        Assert.Equal([refusDuPoste!], refus["role"]);
        Assert.Equal([JugementDUneLigneDuSuivi.StatutSansEquivalent], refus["status"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("**Applied**")]
    [InlineData("Aplicado")]
    [InlineData("Applied Interview")]
    public void Un_statut_hors_de_la_table_rend_la_ligne_invalide_sans_reprendre_son_texte(string statut)
    {
        var refus = Assert.IsType<SortDUneLigneDuSuivi.Invalide>(Juger("2026-06-20", "Lumière Verte SA", "Comptable", statut)).Refus;

        Assert.Equal([JugementDUneLigneDuSuivi.StatutSansEquivalent], Assert.Single(refus).Value);
    }

    [Theory]
    [InlineData("2026-6-20")]
    [InlineData("02026-06-20")]
    [InlineData("2026-06-20T10:00")]
    [InlineData("2026-02-30")]
    [InlineData("20/06/2026")]
    [InlineData("")]
    public void Une_date_qui_ne_s_ecrit_pas_aaaa_mm_jj_rend_la_ligne_invalide(string date)
    {
        var refus = Assert.IsType<SortDUneLigneDuSuivi.Invalide>(Juger(date, "Lumière Verte SA", "Comptable", "Applied")).Refus;

        Assert.Equal([JugementDUneLigneDuSuivi.DateIllisible], refus["date"]);
    }

    [Fact]
    public void Une_date_future_ou_d_avant_2000_suit_les_regles_de_la_saisie()
    {
        Assert.Equal([DateDEnvoi.DansLeFutur], Assert.IsType<SortDUneLigneDuSuivi.Invalide>(Juger("2026-11-25", "Lumière Verte SA", "Comptable", "Applied")).Refus["date"]);

        DateDEnvoi.EssayerDeLire(new DateTime(1999, 12, 31), Bruxelles, Maintenant, out _, out var avant2000);
        Assert.Equal([avant2000!], Assert.IsType<SortDUneLigneDuSuivi.Invalide>(Juger("1999-12-31", "Lumière Verte SA", "Comptable", "Applied")).Refus["date"]);
    }

    [Fact]
    public void Une_date_dont_minuit_n_existe_pas_dans_le_fuseau_du_poste_rend_la_ligne_invalide()
    {
        // Un fuseau fictif dont l'horloge avance d'une heure à 00:00, le 29 mars 2026.
        var regle = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2026, 1, 1),
            new DateTime(2026, 12, 31),
            TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 3, 29),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 10, 25));
        var fuseau = TimeZoneInfo.CreateCustomTimeZone("Fictif", TimeSpan.Zero, "Fictif", "Fictif", "Fictif été", [regle]);

        var refus = Assert.IsType<SortDUneLigneDuSuivi.Invalide>(JugementDUneLigneDuSuivi.Juger(Ligne("2026-03-29", "Lumière Verte SA", "Comptable", "Applied"), fuseau, Maintenant)).Refus;

        Assert.Equal([HeureLocale.HeureInexistante], refus["date"]);
    }

    [Fact]
    public void Une_ligne_sans_ses_cellules_est_invalide_sous_ligne()
    {
        var refus = Assert.IsType<SortDUneLigneDuSuivi.Invalide>(JugementDUneLigneDuSuivi.Juger(new LigneDuSuivi(7, null), Bruxelles, Maintenant)).Refus;

        Assert.Equal([JugementDUneLigneDuSuivi.LigneMalFormee], refus[JugementDUneLigneDuSuivi.ChampDeLaLigne]);
    }

    [Fact]
    public void Un_non_caractere_dans_l_entreprise_ou_le_poste_ne_fait_pas_echouer_le_jugement()
    {
        var nonCaractere = ((char)0xFFFE).ToString();

        var sort = Juger("2026-06-20", "Lumière" + nonCaractere + " Verte SA", "Compta" + nonCaractere + "ble", "Applied");

        Assert.True(sort is SortDUneLigneDuSuivi.AImporter or SortDUneLigneDuSuivi.Invalide);
    }

    [Fact]
    public void Les_passages_rejoues_menent_d_envoyee_a_chaque_statut_par_les_seuls_passages_permis()
    {
        foreach (var statut in new[] { StatutDeCandidature.Envoyee, StatutDeCandidature.Entretien, StatutDeCandidature.Proposition, StatutDeCandidature.Acceptee, StatutDeCandidature.Refusee })
        {
            var actuel = StatutDeCandidature.Envoyee;
            foreach (var suivant in ImportDuSuiviCareerOps.PassagesVers(statut))
            {
                Assert.True(PassagesDeStatut.EstPermis(actuel, suivant));
                actuel = suivant;
            }

            Assert.Equal(statut, actuel);
        }

        Assert.Equal([StatutDeCandidature.Entretien, StatutDeCandidature.Proposition, StatutDeCandidature.Acceptee], ImportDuSuiviCareerOps.PassagesVers(StatutDeCandidature.Acceptee));
    }

    private static SortDUneLigneDuSuivi Juger(string date, string entreprise, string poste, string statut) =>
        JugementDUneLigneDuSuivi.Juger(Ligne(date, entreprise, poste, statut), Bruxelles, Maintenant);

    private static LigneDuSuivi Ligne(string date, string entreprise, string poste, string statut) =>
        new(5, new Dictionary<ColonneDuSuivi, string>
        {
            [ColonneDuSuivi.Date] = date,
            [ColonneDuSuivi.Entreprise] = entreprise,
            [ColonneDuSuivi.Poste] = poste,
            [ColonneDuSuivi.Statut] = statut,
        });

    private static LigneAdmise Admise(SortDUneLigneDuSuivi sort) => Assert.IsType<SortDUneLigneDuSuivi.AImporter>(sort).Ligne;
}
