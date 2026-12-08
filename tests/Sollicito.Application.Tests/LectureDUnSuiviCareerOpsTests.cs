using System.Text;
using Sollicito.Application.Candidatures;

namespace Sollicito.Application.Tests;

/// <summary>
/// La lecture du suivi de career-ops (#64, ADR-0022 ; <c>docs/import-career-ops.md</c>) : l'encodage, l'en-tête et ses deux
/// formes, la séparation, les lignes du tableau, sa fin, et les bornes. Un refus ne cite jamais une cellule. Toutes les
/// données sont fictives, écrites pour ces tests ; les caractères invisibles s'écrivent par leur code.
/// </summary>
public sealed class LectureDUnSuiviCareerOpsTests
{
    private const string EnTeteCareerOps = "| # | Date | Company | Role | Score | Status | PDF | Report | Notes |";
    private const string Separation = "|---|------|---------|------|-------|--------|-----|--------|-------|";

    [Fact]
    public void Le_tableau_de_career_ops_se_lit_par_ses_quatre_colonnes_et_ses_lignes_gardent_leur_numero_de_fichier()
    {
        var suivi = Lu(
            "# Applications Tracker",
            "",
            EnTeteCareerOps,
            Separation,
            "| 1 | 2026-06-20 | Lumière Verte SA | Comptable | 4.2/5 | Applied | ✅ | [001](reports/001.md) | Note fictive |",
            "  | 2 | 2026-06-21 | Brasserie Lune Rousse | Brasseur | 3.9/5 | Interview | — | - | -",
            "");

        Assert.Equal([5, 6], suivi.Lignes.Select(ligne => ligne.Numero));
        var premiere = suivi.Lignes[0].Cellules!;
        Assert.Equal("2026-06-20", premiere[ColonneDuSuivi.Date]);
        Assert.Equal("Lumière Verte SA", premiere[ColonneDuSuivi.Entreprise]);
        Assert.Equal("Comptable", premiere[ColonneDuSuivi.Poste]);
        Assert.Equal("Applied", premiere[ColonneDuSuivi.Statut]);
        Assert.Equal(4, premiere.Count);

        // Blancs de tête permis, barre finale facultative.
        Assert.Equal("Interview", suivi.Lignes[1].Cellules![ColonneDuSuivi.Statut]);
        Assert.Equal(
            new Dictionary<ColonneDuSuivi, string>
            {
                [ColonneDuSuivi.Date] = "Date",
                [ColonneDuSuivi.Entreprise] = "Company",
                [ColonneDuSuivi.Poste] = "Role",
                [ColonneDuSuivi.Statut] = "Status",
            },
            suivi.NomsDesColonnes);
    }

    [Fact]
    public void Le_tiret_cadratin_et_le_trait_d_union_seuls_valent_une_cellule_vide()
    {
        var tiret = ((char)0x2014).ToString();
        var suivi = Lu("| Date | Company | Role | Status |", "|---|---|---|---|", $"| {tiret} | - | -- | Applied |");

        var cellules = suivi.Lignes[0].Cellules!;
        Assert.Equal("", cellules[ColonneDuSuivi.Date]);
        Assert.Equal("", cellules[ColonneDuSuivi.Entreprise]);
        Assert.Equal("--", cellules[ColonneDuSuivi.Poste]);
    }

    [Fact]
    public void L_en_tete_francais_et_le_melange_des_deux_formes_se_lisent_et_se_nomment_comme_l_ecrit_le_code()
    {
        // « Rôle » en forme décomposée (o puis l'accent circonflexe combinant), et en capitales : la normalisation NFC et
        // la casse libre le reconnaissent ; son nom rendu est celui du code, jamais la cellule.
        var roleDecompose = "RO" + (char)0x0302 + "LE";
        var suivi = Lu($"| statut | Date | Entreprise | {roleDecompose} | Notes |", "| :---: | --- | :-- | --: | --- |", "| Applied | 2026-06-20 | Lumière Verte SA | Comptable | — |");

        Assert.Equal("Comptable", suivi.Lignes[0].Cellules![ColonneDuSuivi.Poste]);
        Assert.Equal("Statut", suivi.NomsDesColonnes[ColonneDuSuivi.Statut]);
        Assert.Equal("Entreprise", suivi.NomsDesColonnes[ColonneDuSuivi.Entreprise]);
        Assert.Equal("Rôle", suivi.NomsDesColonnes[ColonneDuSuivi.Poste]);

        var melange = Lu("| Date | Company | Rôle | Status |", "|---|---|---|---|", "| 2026-06-20 | Lumière Verte SA | Comptable | Applied |");
        Assert.Equal("Company", melange.NomsDesColonnes[ColonneDuSuivi.Entreprise]);
        Assert.Equal("Rôle", melange.NomsDesColonnes[ColonneDuSuivi.Poste]);
    }

    [Fact]
    public void Le_tableau_lu_est_le_premier_qui_nomme_les_quatre_colonnes_et_le_texte_d_avant_n_est_pas_lu()
    {
        var suivi = Lu(
            "| Date | Company | Role |",
            "|---|---|---|",
            "| 2026-06-19 | Ligne d'une autre table | Fictive |",
            "",
            "Texte libre, avec | une barre, avant le tableau.",
            "| Date | Company | Role | Status |",
            "|---|---|---|---|",
            "| 2026-06-20 | Lumière Verte SA | Comptable | Applied |");

        Assert.Equal(8, Assert.Single(suivi.Lignes).Numero);
    }

    [Theory]
    [InlineData("| Date | Empresa | Puesto | Status |")]
    [InlineData("| Fecha | Company | Role | Status |")]
    [InlineData("| Date | Company | Role |")]
    [InlineData("Date | Company | Role | Status")]
    public void Un_en_tete_sans_les_quatre_colonnes_sous_leurs_deux_formes_n_est_pas_reconnu(string enTete)
    {
        AssertRefus(Lire(enTete, "|---|---|---|---|", "| 2026-06-20 | Lumière Verte SA | Comptable | Applied |"), SorteDeRefusDuSuivi.AucunTableau, LectureDUnSuiviCareerOps.MessageAucunTableau);
    }

    [Theory]
    [InlineData("| Date | Status | Company | Role | Status |", "Status")]
    [InlineData("| Date | Statut | Company | Role | Status |", "Statut")]
    [InlineData("| Date | Company | Entreprise | Role | Status |", "Company")]
    [InlineData("| Date | Company | Role | Status | DATE |", "Date")]
    public void Une_colonne_lue_repetee_refuse_le_fichier_sous_le_nom_de_sa_premiere_forme(string enTete, string nom)
    {
        AssertRefus(Lire(enTete, "|---|---|---|---|---|", "| 2026-06-20 | Applied | Lumière Verte SA | Comptable | Applied |"), SorteDeRefusDuSuivi.ColonneRepetee, LectureDUnSuiviCareerOps.MessageColonneRepetee(nom));
    }

    [Theory]
    [InlineData("|---|---|---|")]
    [InlineData("|---|---|---|---|---|")]
    [InlineData("|---|-x-|---|---|")]
    [InlineData("|---|::|---|---|")]
    [InlineData("|---| |---|---|")]
    [InlineData("| 2026-06-20 | Lumière Verte SA | Comptable | Applied |")]
    [InlineData("")]
    public void Une_ligne_sous_l_en_tete_qui_n_est_pas_une_separation_refuse_le_fichier(string separation)
    {
        AssertRefus(Lire("| Date | Company | Role | Status |", separation, "| 2026-06-20 | Lumière Verte SA | Comptable | Applied |"), SorteDeRefusDuSuivi.Separation, LectureDUnSuiviCareerOps.MessageSeparation);
        AssertRefus(Lire("| Date | Company | Role | Status |"), SorteDeRefusDuSuivi.Separation, LectureDUnSuiviCareerOps.MessageSeparation);
    }

    [Fact]
    public void Une_ligne_qui_porte_une_barre_apres_la_fin_du_tableau_le_dit_coupe_a_son_numero()
    {
        var coupe = Lire(
            "| Date | Company | Role | Status |",
            "|---|---|---|---|",
            "| 2026-06-20 | Lumière Verte SA | Comptable | Applied |",
            "2026-06-21 | Brasserie Lune Rousse | Brasseur | Applied |",
            "| 2026-06-22 | Brasserie Lune Rousse | Brasseur | Rejected |");

        AssertRefus(coupe, SorteDeRefusDuSuivi.TableauCoupe, LectureDUnSuiviCareerOps.MessageTableauCoupe(4));

        // Après la fin, un texte sans barre ne refuse rien.
        Assert.Single(Lu("| Date | Company | Role | Status |", "|---|---|---|---|", "| 2026-06-20 | Lumière Verte SA | Comptable | Applied |", "", "Fin du suivi.").Lignes);
    }

    [Fact]
    public void Une_ligne_qui_n_a_pas_autant_de_cellules_que_l_en_tete_est_lue_sans_ses_cellules()
    {
        var suivi = Lu(
            "| Date | Company | Role | Status |",
            "|---|---|---|---|",
            "| 2026-06-20 | Lumière Verte SA / Namur | Comptable | Applied |",
            "| 2026-06-20 | Lumière Verte SA | Namur | Comptable | Applied |",
            "| 2026-06-20 | Comptable | Applied |");

        Assert.NotNull(suivi.Lignes[0].Cellules);
        Assert.Null(suivi.Lignes[1].Cellules);
        Assert.Null(suivi.Lignes[2].Cellules);
    }

    [Fact]
    public void Un_tableau_sans_ligne_est_refuse()
    {
        AssertRefus(Lire("| Date | Company | Role | Status |", "|---|---|---|---|"), SorteDeRefusDuSuivi.AucuneLigne, LectureDUnSuiviCareerOps.MessageAucuneLigne);
        AssertRefus(Lire("| Date | Company | Role | Status |", "|---|---|---|---|", "", "| 2026-06-20 | Lumière Verte SA | Comptable | Applied |"), SorteDeRefusDuSuivi.TableauCoupe, LectureDUnSuiviCareerOps.MessageTableauCoupe(4));
    }

    [Fact]
    public void Le_tableau_porte_5_000_lignes_au_plus()
    {
        var lignes = Enumerable.Repeat("| 2026-06-20 | Lumière Verte SA | Comptable | Applied |", LectureDUnSuiviCareerOps.LignesMaximales);
        Assert.Equal(LectureDUnSuiviCareerOps.LignesMaximales, Lu(["| Date | Company | Role | Status |", "|---|---|---|---|", .. lignes]).Lignes.Count);

        AssertRefus(Lire(["| Date | Company | Role | Status |", "|---|---|---|---|", .. lignes, "| 2026-06-20 | Lumière Verte SA | Comptable | Applied |"]), SorteDeRefusDuSuivi.Lignes, LectureDUnSuiviCareerOps.MessageLignes);
    }

    [Fact]
    public void Le_fichier_fait_4_Mo_au_plus()
    {
        var debut = Encoding.UTF8.GetBytes("| Date | Company | Role | Status |\n|---|---|---|---|\n| 2026-06-20 | Lumière Verte SA | Comptable | Applied |\n");
        byte[] plein = [.. debut, .. Enumerable.Repeat((byte)'\n', LectureDUnSuiviCareerOps.TailleMaximale - debut.Length)];

        Assert.IsType<LectureDuSuivi.Lu>(LectureDUnSuiviCareerOps.Lire(plein));
        AssertRefus(LectureDUnSuiviCareerOps.Lire([.. plein, (byte)'\n']), SorteDeRefusDuSuivi.Taille, LectureDUnSuiviCareerOps.MessageTaille);
    }

    [Fact]
    public void Un_fichier_vide_ou_qui_ne_porte_que_le_bom_est_refuse()
    {
        AssertRefus(LectureDUnSuiviCareerOps.Lire([]), SorteDeRefusDuSuivi.Vide, LectureDUnSuiviCareerOps.MessageVide);
        AssertRefus(LectureDUnSuiviCareerOps.Lire([0xEF, 0xBB, 0xBF]), SorteDeRefusDuSuivi.Vide, LectureDUnSuiviCareerOps.MessageVide);
    }

    [Fact]
    public void L_utf8_se_lit_avec_ou_sans_bom_et_tout_autre_encodage_est_refuse()
    {
        var texte = "| Date | Company | Role | Status |\n|---|---|---|---|\n| 2026-06-20 | Lumière Verte SA | Comptable | Applied |\n";
        var avecBom = Assert.IsType<LectureDuSuivi.Lu>(LectureDUnSuiviCareerOps.Lire([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(texte)])).Suivi;
        Assert.Equal("Lumière Verte SA", avecBom.Lignes[0].Cellules![ColonneDuSuivi.Entreprise]);

        // « Lumière » en Windows-1252 : l'octet E8 seul n'est pas de l'UTF-8.
        byte[] ansi = [.. Encoding.ASCII.GetBytes("| Date | Company | Role | Status |\n|---|---|---|---|\n| 2026-06-20 | Lumi"), 0xE8, .. Encoding.ASCII.GetBytes("re | Comptable | Applied |\n")];
        AssertRefus(LectureDUnSuiviCareerOps.Lire(ansi), SorteDeRefusDuSuivi.Encodage, LectureDUnSuiviCareerOps.MessageEncodage);
        AssertRefus(LectureDUnSuiviCareerOps.Lire([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(texte)]), SorteDeRefusDuSuivi.Encodage, LectureDUnSuiviCareerOps.MessageEncodage);
        AssertRefus(LectureDUnSuiviCareerOps.Lire(Encoding.Unicode.GetBytes(texte)), SorteDeRefusDuSuivi.Encodage, LectureDUnSuiviCareerOps.MessageEncodage);

        // Une moitié isolée de paire (ED A0 80) ne s'écrit pas en UTF-8 valide.
        byte[] moitie = [.. Encoding.ASCII.GetBytes("| Date | Company | Role | Status |\n|---|---|---|---|\n| 2026-06-20 | A"), 0xED, 0xA0, 0x80, .. Encoding.ASCII.GetBytes(" | Comptable | Applied |\n")];
        AssertRefus(LectureDUnSuiviCareerOps.Lire(moitie), SorteDeRefusDuSuivi.Encodage, LectureDUnSuiviCareerOps.MessageEncodage);
    }

    [Fact]
    public void Un_non_caractere_unicode_ne_fait_pas_echouer_la_lecture()
    {
        // U+FFFE (EF BF BE) est de l'UTF-8 valide : la normalisation de l'en-tête le lit sans lever, avant l'en-tête comme
        // dans une cellule de l'en-tête.
        var nonCaractere = ((char)0xFFFE).ToString();
        var suivi = Lu($"| {nonCaractere} |", $"| Date | Company | Role | Status | {nonCaractere} |", "|---|---|---|---|---|", $"| 2026-06-20 | A{nonCaractere} | Comptable | Applied | x |");

        Assert.Equal(4, Assert.Single(suivi.Lignes).Numero);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void Les_fins_de_ligne_crlf_lf_ou_cr_numerotent_les_lignes_de_meme(string fin)
    {
        var texte = string.Join(fin, "Titre", "| Date | Company | Role | Status |", "|---|---|---|---|", "| 2026-06-20 | Lumière Verte SA | Comptable | Applied |") + fin;

        Assert.Equal(4, Assert.Single(Assert.IsType<LectureDuSuivi.Lu>(LectureDUnSuiviCareerOps.Lire(Encoding.UTF8.GetBytes(texte))).Suivi.Lignes).Numero);
    }

    [Fact]
    public void Un_refus_ne_cite_jamais_une_cellule()
    {
        const string Fictif = "Dupont-Fictif";
        LectureDuSuivi[] refus =
        [
            Lire($"| {Fictif} |"),
            Lire("| Date | Company | Role | Status |", $"| {Fictif} |"),
            Lire("| Date | Company | Role | Status |", "|---|---|---|---|", "| 2026-06-20 | A | B | Applied |", $"{Fictif} | x"),
            Lire($"| Date | Company | Role | Status | Status |", "|---|---|---|---|---|", $"| {Fictif} | A | B | C | D |"),
        ];

        foreach (var lecture in refus)
        {
            Assert.DoesNotContain(Fictif, Assert.IsType<LectureDuSuivi.Refuse>(lecture).Message, StringComparison.Ordinal);
        }
    }

    private static LectureDuSuivi Lire(params string[] lignes) => LectureDUnSuiviCareerOps.Lire(Encoding.UTF8.GetBytes(string.Join('\n', lignes)));

    private static SuiviCareerOps Lu(params string[] lignes) => Assert.IsType<LectureDuSuivi.Lu>(Lire(lignes)).Suivi;

    private static void AssertRefus(LectureDuSuivi lecture, SorteDeRefusDuSuivi sorte, string message)
    {
        var refus = Assert.IsType<LectureDuSuivi.Refuse>(lecture);
        Assert.Equal(sorte, refus.Sorte);
        Assert.Equal(message, refus.Message);
    }
}
