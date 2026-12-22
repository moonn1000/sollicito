using System.Collections.Concurrent;
using System.Globalization;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Sollicito.Api;
using Sollicito.Api.Sauvegardes;
using Sollicito.Api.Securite;
using Sollicito.Application.Sauvegardes;
using Sollicito.Infrastructure.Persistance;
using Sollicito.Infrastructure.Sauvegardes;
using IWin32Window = System.Windows.Forms.IWin32Window;

namespace Sollicito.Fenetre.Tests;

/// <summary>
/// Le démarrage de l'API sur une base abîmée (#96, ADR-0024), tel que la fenêtre le mène, avec l'API de la version publiée
/// et un faux dialogue : la question et sa date, la copie choisie, le oui, le non, l'absence de copie, les erreurs qui ne
/// sont pas une base abîmée, et les échecs. Chaque dossier de données est un dossier temporaire neuf, jamais celui de
/// l'utilisateur ; données fictives.
/// </summary>
public sealed class DemarrageDeLApiTests : IDisposable
{
    // Un nom de dossier qui imite un compte Windows : aucun texte ni aucun journal ne doit le porter.
    private const string Compte = "Compte.Fictif-Dupont";
    private const int TailleDePage = 4096;

    // L'instant de la copie qui se propose d'ordinaire.
    private static readonly DateTime EcriteLe = new(2026, 12, 21, 17, 42, 0, DateTimeKind.Utc);

    private readonly string _racine = Directory.CreateTempSubdirectory("sollicito-tests-").FullName;
    private readonly FauxDialogue _dialogue = new();
    private readonly EtapesEnPanne _etapes = new();
    private readonly CaptureDuJournal _journal = new();
    private readonly List<string> _messages = [];
    private readonly List<WebApplication> _construites = [];

    public DemarrageDeLApiTests()
    {
        Directory.CreateDirectory(ParDefaut);
        // La base a deux candidatures ; la copie, faite avant la seconde, n'en a qu'une.
        CreerUneBase(Fichier, migration: null, "Comptable A", "Chauffeur B");
        CreerUneBase(UneCopie, migration: null, "Comptable A");
        PoserLaCopie(DuJour(20), EcriteLe);
        _dialogue.Regarder = Empreintes;
    }

    private string Donnees => Path.Combine(_racine, Compte, "Sollicito");

    private string Fichier => new DossierDeLaBase(Donnees).Fichier;

    private string ParDefaut => new DossierDeLaBase(Donnees).DossierDesSauvegardes;

    private string UneCopie => Path.Combine(_racine, "copie.db");

    private string Installation => NomsDesCopies.Installation(Environment.MachineName, Donnees);

    public void Dispose()
    {
        // Un lancement qui échoue pour une autre raison ne libère pas son API : dans l'exe, le processus s'arrête aussitôt.
        // Ici, elle tiendrait le verrou du dossier, qui ne s'effacerait pas.
        foreach (var api in _construites)
        {
            Task.Run(async () => await api.DisposeAsync()).GetAwaiter().GetResult();
        }

        try
        {
            Directory.Delete(_racine, recursive: true);
        }
        catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException)
        {
            // Le dossier temporaire reste : le système le videra.
        }
    }

    [Theory]
    [InlineData(Panne.EnTeteEcrase)]
    [InlineData(Panne.Tronquee)]
    [InlineData(Panne.HistoriqueIllisible)]
    [InlineData(Panne.AbimeeAvantUneMiseAJour)]
    [InlineData(Panne.AutreTailleDePage)]
    [InlineData(Panne.FormatDuSchemaInconnu)]
    public void Une_base_abimee_pose_la_question_et_le_non_ne_change_rien_puis_la_question_revient(Panne panne)
    {
        Abimer(panne);
        var avant = Empreintes();

        Assert.Null(Demarrer());

        var question = Assert.Single(_dialogue.Questions);
        Assert.Equal($"Votre base ne s'ouvre plus. Restaurer la copie du {TextesDeLaRestauration.DateEtHeure(EcriteLe, TimeZoneInfo.Local)} ?", question.Titre);
        Assert.Equal(avant, _dialogue.PendantLaQuestion);
        Assert.Equal(avant, Empreintes());
        Assert.Empty(_messages);

        Assert.Null(Demarrer());
        Assert.Equal(2, _dialogue.Questions.Count);
        Assert.Equal(avant, Empreintes());
        RienNeFuit();
    }

    [Theory]
    [InlineData(Panne.EnTeteEcrase)]
    [InlineData(Panne.Tronquee)]
    [InlineData(Panne.HistoriqueIllisible)]
    [InlineData(Panne.AbimeeAvantUneMiseAJour)]
    [InlineData(Panne.AutreTailleDePage)]
    [InlineData(Panne.FormatDuSchemaInconnu)]
    public async Task Le_oui_restaure_la_copie_garde_les_fichiers_abimes_et_ouvre_Sollicito_dans_le_meme_lancement(Panne panne)
    {
        Abimer(panne);
        var abimee = await File.ReadAllBytesAsync(Fichier, TestContext.Current.CancellationToken);
        _dialogue.Reponse = true;

        var api = Demarrer();

        Assert.NotNull(api);
        await using (api)
        {
            // Démarrée : l'API écoute, sur la base restaurée.
            Assert.StartsWith("http://127.0.0.1:", api.Services.GetRequiredService<AdresseDEcoute>().Origine, StringComparison.Ordinal);
            Assert.Equal(["Comptable A"], Lire(Fichier, "SELECT Poste FROM Candidatures"));
            Assert.Equal(["ok"], Lire(Fichier, "PRAGMA integrity_check"));
            Assert.Equal(["wal"], Lire(Fichier, "PRAGMA journal_mode"));
            await api.StopAsync(TestContext.Current.CancellationToken);
        }

        Assert.Single(_dialogue.Questions);
        Assert.Empty(_messages);
        Assert.Equal(abimee, await File.ReadAllBytesAsync(Assert.Single(CopiesBrutes()), TestContext.Current.CancellationToken));
        SansReste();
        RienNeFuit();
    }

    [Fact]
    public async Task Les_donnees_validees_d_un_journal_en_attente_se_retrouvent_dans_la_copie_brute()
    {
        // Un arrêt brutal a laissé une écriture validée dans le journal WAL, que rien n'a reportée dans la base.
        const string Ecriture = "Magasinier du journal";
        var prise = Path.Combine(_racine, "prise.db");
        using (var connexion = Ouvrir(Fichier))
        {
            Executer(connexion, "PRAGMA wal_autocheckpoint = 0");
            Executer(connexion, $"UPDATE Candidatures SET Poste = '{Ecriture}' WHERE Id = 2");
            CopierOuvert(Fichier, prise);
            CopierOuvert(Fichier + "-wal", prise + "-wal");
        }

        File.Move(prise, Fichier, overwrite: true);
        File.Move(prise + "-wal", Fichier + "-wal", overwrite: true);
        Assert.False(Contient(Fichier, Ecriture));
        Ecraser(Fichier, 0, 100);
        _dialogue.Reponse = true;

        var api = Demarrer();

        Assert.NotNull(api);
        await api.DisposeAsync();
        // SQLite a pu reporter le journal dans la base avant la copie brute : les données sont dans l'un ou dans l'autre.
        var brute = Assert.Single(CopiesBrutes());
        Assert.True(Contient(brute, Ecriture) || (File.Exists(brute + "-wal") && Contient(brute + "-wal", Ecriture)));
    }

    [Fact]
    public void Une_copie_plus_recente_mais_inutilisable_ou_d_un_autre_poste_se_passe()
    {
        Abimer(Panne.EnTeteEcrase);
        // Toutes plus récentes que la copie attendue : un autre poste, une version à venir, un autre programme, une abîmée.
        PoserLaCopie(NomsDesCopies.DuJour(NomsDesCopies.Installation("AUTRE-POSTE", Donnees), new DateOnly(2026, 12, 25)), EcriteLe.AddDays(4));
        PoserLaCopie(DuJour(24), EcriteLe.AddDays(3), copie => Modifier(copie, "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('29991231000000_UneVersionAVenir', '10.0.15')"));
        PoserLaCopie(DuJour(23), EcriteLe.AddDays(2), copie => Modifier(copie, "CREATE TABLE Notes (Id INTEGER PRIMARY KEY)"));
        PoserLaCopie(DuJour(22), EcriteLe.AddDays(1), copie => Ecraser(copie, 0, TailleDePage));

        Assert.Null(Demarrer());

        Assert.Contains(TextesDeLaRestauration.DateEtHeure(EcriteLe, TimeZoneInfo.Local), Assert.Single(_dialogue.Questions).Titre, StringComparison.Ordinal);
        foreach (var motif in new[] { "PlusRecente", "Etrangere", "Abimee" })
        {
            Assert.Contains(_journal.Entrees, entree => entree.Contains($"une copie ne peut pas se proposer ({motif})", StringComparison.Ordinal));
        }

        SansReste();
        RienNeFuit();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Une_copie_plus_recente_qui_n_a_pas_pu_se_lire_se_dit_dans_la_question(bool dossierChoisiIllisible)
    {
        Abimer(Panne.EnTeteEcrase);
        if (dossierChoisiIllisible)
        {
            ChoisirLeDossier(Path.Combine(_racine, "Cle debranchee"));
        }

        PoserLaCopie(DuJour(22), EcriteLe.AddDays(1));
        _dialogue.Regarder = null;
        using (new FileStream(Path.Combine(ParDefaut, DuJour(22)), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(Demarrer());
        }

        var question = Assert.Single(_dialogue.Questions);
        Assert.Contains(TextesDeLaRestauration.DateEtHeure(EcriteLe, TimeZoneInfo.Local), question.Titre, StringComparison.Ordinal);
        Assert.Contains("Une copie plus récente n'a pas pu être lue.", question.Texte, StringComparison.Ordinal);
        Assert.Equal(dossierChoisiIllisible, question.Texte.Contains("Le dossier que vous avez choisi", StringComparison.Ordinal));

        // Lue cette fois, c'est elle qui se propose, sans cette phrase.
        Assert.Null(Demarrer());
        Assert.Contains(TextesDeLaRestauration.DateEtHeure(EcriteLe.AddDays(1), TimeZoneInfo.Local), _dialogue.Questions[1].Titre, StringComparison.Ordinal);
        Assert.DoesNotContain("Une copie plus récente n'a pas pu être lue.", _dialogue.Questions[1].Texte, StringComparison.Ordinal);
        RienNeFuit();
    }

    [Fact]
    public void Seule_la_copie_d_un_autre_poste_ne_se_propose_pas()
    {
        Abimer(Panne.EnTeteEcrase);
        File.Delete(Path.Combine(ParDefaut, DuJour(20)));
        PoserLaCopie(NomsDesCopies.DuJour(NomsDesCopies.Installation("AUTRE-POSTE", Donnees), new DateOnly(2026, 12, 25)), EcriteLe);

        Assert.Null(Demarrer());

        Assert.Empty(_dialogue.Questions);
        Assert.Equal([MessagesDuLancement.AucuneCopieUtilisable], _messages);
    }

    [Fact]
    public void Une_copie_d_avant_du_dossier_par_defaut_se_propose_mais_pas_celle_du_dossier_choisi()
    {
        Abimer(Panne.EnTeteEcrase);
        var cle = Path.Combine(_racine, "Cle USB");
        Directory.CreateDirectory(cle);
        ChoisirLeDossier(cle);
        PoserLaCopie(NomsDesCopies.AvantRestauration(new DateTimeOffset(EcriteLe.AddDays(1))), EcriteLe.AddDays(1));
        // Rien ne dit de quelle installation vient une copie d'avant rangée dans le dossier choisi.
        PoserLaCopie(NomsDesCopies.AvantRestauration(new DateTimeOffset(EcriteLe.AddDays(2))), EcriteLe.AddDays(2), dossier: cle);

        Assert.Null(Demarrer());

        var question = Assert.Single(_dialogue.Questions);
        Assert.Contains(TextesDeLaRestauration.DateEtHeure(EcriteLe.AddDays(1), TimeZoneInfo.Local), question.Titre, StringComparison.Ordinal);
        Assert.DoesNotContain("n'a pas pu être lu", question.Texte, StringComparison.Ordinal);
    }

    [Fact]
    public void La_copie_du_jour_du_dossier_choisi_se_propose_si_elle_est_la_plus_recente()
    {
        Abimer(Panne.EnTeteEcrase);
        var cle = Path.Combine(_racine, "Cle USB");
        Directory.CreateDirectory(cle);
        ChoisirLeDossier(cle);
        PoserLaCopie(DuJour(22), EcriteLe.AddDays(1), dossier: cle);

        Assert.Null(Demarrer());

        Assert.Contains(TextesDeLaRestauration.DateEtHeure(EcriteLe.AddDays(1), TimeZoneInfo.Local), Assert.Single(_dialogue.Questions).Titre, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Un_dossier_choisi_qui_ne_se_lit_pas_se_dit_dans_la_question_et_dans_le_message(bool reglagesIllisibles)
    {
        Abimer(Panne.EnTeteEcrase);
        if (reglagesIllisibles)
        {
            File.WriteAllText(new DossierDeLaBase(Donnees).FichierDesReglages, "{ \"dossierDesSauvegardes\": ");
        }
        else
        {
            ChoisirLeDossier(Path.Combine(_racine, "Cle debranchee"));
        }

        Assert.Null(Demarrer());
        Assert.Contains("Le dossier que vous avez choisi pour vos sauvegardes n'a pas pu être lu", Assert.Single(_dialogue.Questions).Texte, StringComparison.Ordinal);

        File.Delete(Path.Combine(ParDefaut, DuJour(20)));
        Assert.Null(Demarrer());
        Assert.Single(_dialogue.Questions);
        Assert.Equal([MessagesDuLancement.AvecLeDossierChoisi(MessagesDuLancement.AucuneCopieUtilisable, dossierChoisiIllisible: true)], _messages);
        RienNeFuit();
    }

    [Fact]
    public void Sans_aucune_copie_un_message_le_dit_et_rien_ne_change()
    {
        Abimer(Panne.Tronquee);
        Directory.Delete(ParDefaut, recursive: true);
        var avant = Empreintes();

        Assert.Null(Demarrer());

        Assert.Empty(_dialogue.Questions);
        Assert.Equal([MessagesDuLancement.AucuneCopieUtilisable], _messages);
        Assert.Equal(avant, Empreintes());
        RienNeFuit();
    }

    [Fact]
    public void Une_base_tenue_par_un_autre_programme_ne_pose_aucune_question()
    {
        var avant = Empreintes();
        Exception erreur;
        using (new FileStream(Fichier, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            erreur = Assert.ThrowsAny<Exception>(() => Demarrer());
        }

        AucuneQuestion(erreur, MessagesDuLancement.ApiNonDemarree, avant);
    }

    [Fact]
    public void Une_base_dont_la_lecture_est_refusee_ne_pose_aucune_question()
    {
        var avant = Empreintes();
        var fichier = new FileInfo(Fichier);
        var refus = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData | FileSystemRights.WriteData, AccessControlType.Deny);
        var droits = fichier.GetAccessControl();
        droits.AddAccessRule(refus);
        fichier.SetAccessControl(droits);
        Exception erreur;
        try
        {
            // Témoin : le fichier est bien là, et ne se lit plus.
            Assert.True(File.Exists(Fichier));
            Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllBytes(Fichier));
            erreur = Assert.ThrowsAny<Exception>(() => Demarrer());
        }
        finally
        {
            droits.RemoveAccessRule(refus);
            fichier.SetAccessControl(droits);
        }

        AucuneQuestion(erreur, MessagesDuLancement.ApiNonDemarree, avant);
    }

    [Theory]
    [InlineData("__EFMigrationsHistory")]
    // quick_check ne relit pas le contenu d'un index : il cite sa page dans son rapport, sans lever d'erreur.
    [InlineData("sqlite_autoindex___EFMigrationsHistory_1")]
    public void Une_page_que_le_disque_ne_rend_pas_ne_fait_pas_passer_la_base_pour_abimee(string objet)
    {
        var avant = Empreintes();
        var page = Racine(objet);
        Exception erreur;
        using (var tenue = new FileStream(Fichier, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            // Un autre programme verrouille les octets de cette page : SQLite reçoit une erreur de lecture, comme d'un
            // secteur en panne, et ne peut pas lire l'historique des migrations.
            tenue.Lock((page - 1) * TailleDePage, TailleDePage);
            erreur = Assert.ThrowsAny<Exception>(() => Demarrer());
            tenue.Unlock((page - 1) * TailleDePage, TailleDePage);
        }

        AucuneQuestion(erreur, MessagesDuLancement.ApiNonDemarree, avant);
    }

    [Fact]
    public async Task Sans_le_verrou_du_dossier_une_base_abimee_qui_s_ouvre_encore_ne_pose_aucune_question()
    {
        // Une page abîmée que le lancement ne lit pas : Sollicito s'ouvre tous les jours sur cette base.
        Ecraser(Fichier, (Racine("Candidatures") - 1) * TailleDePage, TailleDePage);
        var api = Demarrer();
        Assert.NotNull(api);
        await api.StopAsync(TestContext.Current.CancellationToken);
        await api.DisposeAsync();
        var avant = Empreintes();

        // Le fichier du verrou ne peut pas se créer : un dossier porte son nom. Un autre Sollicito pourrait donc écrire.
        Directory.CreateDirectory(Path.Combine(Donnees, VerrouDeLInstance.NomDuFichier));
        _dialogue.Reponse = true;

        AucuneQuestion(Assert.ThrowsAny<Exception>(() => Demarrer()), MessagesDuLancement.ApiNonDemarree, avant);
    }

    [Fact]
    public void Une_base_occupee_par_une_transaction_ne_pose_aucune_question()
    {
        Modifier(Fichier, "PRAGMA journal_mode = DELETE");
        var avant = Empreintes();
        Exception erreur;
        using (var occupante = Ouvrir(Fichier))
        {
            Executer(occupante, "BEGIN EXCLUSIVE");
            erreur = Assert.ThrowsAny<Exception>(() => Demarrer());
            Executer(occupante, "ROLLBACK");
        }

        AucuneQuestion(erreur, MessagesDuLancement.ApiNonDemarree, avant);
    }

    [Fact]
    public void Une_migration_ratee_sur_une_base_saine_ne_pose_aucune_question()
    {
        PoserUneBaseDe12();
        Modifier(Fichier, """CREATE INDEX "IX_EvenementsDeCandidature_EtapeCorrigeeId" ON "EvenementsDeCandidature" ("Type")""");
        var avant = File.ReadAllBytes(Fichier);

        var erreur = Assert.ThrowsAny<Exception>(() => Demarrer());

        Assert.Empty(_dialogue.Questions);
        Assert.Equal(MiseAJourDeLaBaseEchouee.MessageDeLaMigration, MessagesDuLancement.Pour(erreur));
        Assert.Equal(avant, File.ReadAllBytes(Fichier));
    }

    [Fact]
    public void Une_copie_d_avant_impossible_sur_une_base_saine_garde_son_message()
    {
        PoserUneBaseDe12();
        Directory.Delete(ParDefaut, recursive: true);
        File.WriteAllText(ParDefaut, "fictif");
        var avant = Empreintes();

        AucuneQuestion(Assert.ThrowsAny<Exception>(() => Demarrer()), MiseAJourDeLaBaseEchouee.MessageDeLaCopieDAvant, avant);
    }

    [Fact]
    public void Un_second_lancement_sur_une_base_abimee_dit_que_Sollicito_est_deja_ouvert()
    {
        Abimer(Panne.EnTeteEcrase);
        using var premier = VerrouDeLInstance.Prendre(new DossierDeLaBase(Donnees));

        var erreur = Assert.ThrowsAny<Exception>(() => Demarrer());

        Assert.Empty(_dialogue.Questions);
        Assert.Equal(MessagesDuLancement.DejaOuvert, MessagesDuLancement.Pour(erreur));
    }

    [Fact]
    public void Des_copies_qui_ne_se_lisent_pas_faute_de_place_ne_passent_pas_pour_absentes()
    {
        Abimer(Panne.EnTeteEcrase);
        var avant = Empreintes();
        _etapes.Panne = EtapeDeLaRestauration.CopieDeTravailEcrite;

        Assert.Null(Demarrer());

        Assert.Empty(_dialogue.Questions);
        Assert.Equal([MessagesDuLancement.RestaurationImpossible], _messages);
        Assert.Equal(avant, Empreintes());
    }

    [Theory]
    [InlineData(EtapeDeLaRestauration.CopieDAvantEcrite, 0)]
    [InlineData(EtapeDeLaRestauration.PendantLeRemplacement, 1)]
    public void La_place_qui_manque_apres_le_oui_laisse_la_base_telle_quelle_et_la_question_revient(EtapeDeLaRestauration etape, int brutes)
    {
        Abimer(Panne.EnTeteEcrase);
        var abimee = File.ReadAllBytes(Fichier);
        _dialogue.Reponse = true;
        _etapes.Panne = etape;

        Assert.Null(Demarrer());

        Assert.Equal([MessagesDuLancement.RestaurationImpossible], _messages);
        Assert.Equal(abimee, File.ReadAllBytes(Fichier));
        Assert.Equal(brutes, CopiesBrutes().Length);
        SansReste();

        _dialogue.Reponse = false;
        Assert.Null(Demarrer());
        Assert.Equal(2, _dialogue.Questions.Count);
        RienNeFuit();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Une_copie_disparue_ou_reecrite_pendant_la_question_ne_se_restaure_pas(bool disparue)
    {
        Abimer(Panne.EnTeteEcrase);
        var abimee = File.ReadAllBytes(Fichier);
        var copie = Path.Combine(ParDefaut, DuJour(20));
        _dialogue.Reponse = true;
        _dialogue.Regarder = () =>
        {
            if (disparue)
            {
                File.Delete(copie);
            }
            else
            {
                File.SetLastWriteTimeUtc(copie, EcriteLe.AddMinutes(1));
            }

            return [];
        };

        Assert.Null(Demarrer());

        Assert.Single(_dialogue.Questions);
        Assert.Equal([MessagesDuLancement.RestaurationImpossible], _messages);
        Assert.Equal(abimee, File.ReadAllBytes(Fichier));
        Assert.Empty(CopiesBrutes());
        SansReste();
    }

    [Fact]
    public void Des_echecs_repetes_n_empilent_pas_la_meme_copie_brute()
    {
        Abimer(Panne.EnTeteEcrase);
        _dialogue.Reponse = true;
        _etapes.Panne = EtapeDeLaRestauration.PendantLeRemplacement;

        Assert.Null(Demarrer());
        Assert.Null(Demarrer());
        var premiere = Assert.Single(CopiesBrutes());
        // Le journal dit une copie faite, puis une copie déjà gardée, jamais deux copies faites.
        Assert.Single(_journal.Entrees, entree => entree.Contains("Copie d'avant la restauration faite (brute)", StringComparison.Ordinal));
        Assert.Single(_journal.Entrees, entree => entree.Contains("une copie brute garde déjà cette base", StringComparison.Ordinal));
        Assert.Equal(File.ReadAllBytes(Fichier), File.ReadAllBytes(premiere));

        // Un octet de plus change, au bout de la base : ce n'est plus la même.
        Ecraser(Fichier, (int)new FileInfo(Fichier).Length - 1, 1);
        Assert.Null(Demarrer());
        Assert.Equal(2, CopiesBrutes().Length);
        Assert.Contains(CopiesBrutes(), copie => File.ReadAllBytes(copie).AsSpan().SequenceEqual(File.ReadAllBytes(Fichier)));

        // La plus récente, tenue par un autre programme, ne se compare pas : une copie neuve s'écrit. Le test ne la lit pas
        // non plus pendant la question.
        _dialogue.Regarder = null;
        using (new FileStream(CopiesBrutes().Max(StringComparer.Ordinal)!, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(Demarrer());
        }

        Assert.Equal(3, CopiesBrutes().Length);
        // Le journal d'un seul côté non plus.
        File.WriteAllText(CopiesBrutes().Max(StringComparer.Ordinal) + "-wal", "journal fictif");
        Assert.Null(Demarrer());
        Assert.Equal(4, CopiesBrutes().Length);
        Assert.Equal(5, _dialogue.Questions.Count);
        SansReste();
    }

    [Fact]
    public void Un_second_demarrage_rate_se_dit_sans_reposer_la_question()
    {
        Abimer(Panne.EnTeteEcrase);
        _dialogue.Reponse = true;
        // Le second démarrage tombe sur un dossier déjà tenu : il échoue, une fois la base restaurée.
        var tenu = Path.Combine(_racine, "Tenu");
        Directory.CreateDirectory(tenu);
        using var verrou = VerrouDeLInstance.Prendre(new DossierDeLaBase(tenu));
        var constructions = 0;

        Assert.Null(DemarrageDeLApi.Demarrer(() => Construire(++constructions == 1 ? Donnees : tenu), _dialogue, _messages.Add));

        Assert.Equal(2, constructions);
        Assert.Single(_dialogue.Questions);
        Assert.Equal([MessagesDuLancement.RestaureeSansOuverture], _messages);
        Assert.Equal(["Comptable A"], Lire(Fichier, "SELECT Poste FROM Candidatures"));
        // La première API est libérée : un autre lancement peut prendre le dossier.
        VerrouDeLInstance.Prendre(new DossierDeLaBase(Donnees)).Dispose();
    }

    /// <summary>Ce qui empêche la base de s'ouvrir.</summary>
    public enum Panne
    {
        EnTeteEcrase,
        Tronquee,
        HistoriqueIllisible,
        AbimeeAvantUneMiseAJour,
        AutreTailleDePage,
        FormatDuSchemaInconnu,
    }

    private WebApplication? Demarrer() => DemarrageDeLApi.Demarrer(() => Construire(Donnees), _dialogue, _messages.Add);

    private WebApplication Construire(string donnees)
    {
        var api = ApiLocale.ConstruirePourLaFenetre(new NullFileProvider(), donnees, _etapes);
        _construites.Add(api);
        // Les journaux au niveau le plus bavard : ce qu'un réglage du poste pourrait faire écrire.
        api.Configuration["Logging:LogLevel:Default"] = "Trace";
        ((IConfigurationRoot)api.Configuration).Reload();
        api.Services.GetRequiredService<ILoggerFactory>().AddProvider(_journal);
        return api;
    }

    private void AucuneQuestion(Exception erreur, string message, Dictionary<string, string> avant)
    {
        Assert.Empty(_dialogue.Questions);
        Assert.Empty(_messages);
        Assert.False(MessagesDuLancement.EstUneBaseAbimee(erreur));
        Assert.Equal(message, MessagesDuLancement.Pour(erreur));
        Assert.Equal(avant, Empreintes());
    }

    // Ni un texte de l'écran, ni une entrée de journal ne porte un chemin, un nom de copie ou une donnée.
    private void RienNeFuit()
    {
        Assert.Contains(_journal.Entrees, entree => entree.Contains("La base de données est abîmée", StringComparison.Ordinal));
        Assert.Contains(_journal.Entrees, entree => entree.Contains("Hosting failed to start", StringComparison.Ordinal));
        // Témoin : les entrées les plus bavardes sont bien dans la capture.
        Assert.True(_journal.EntreesDeDetail > 0);
        var textes = _messages.Concat(_dialogue.Questions.SelectMany(question => new[] { question.Titre, question.Texte })).ToArray();
        Assert.All(textes, texte =>
        {
            Assert.DoesNotContain(@":\", texte, StringComparison.Ordinal);
            Assert.DoesNotContain("%", texte, StringComparison.Ordinal);
            Assert.DoesNotContain(@"Sauvegardes\", texte, StringComparison.Ordinal);
        });
        Assert.All(textes.Concat(_journal.Entrees), texte =>
        {
            Assert.DoesNotContain(Compte, texte, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(_racine, texte, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sollicito-avant-", texte, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Installation, texte, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Comptable A", texte, StringComparison.Ordinal);
        });
    }

    private void SansReste()
    {
        Assert.DoesNotContain(Directory.EnumerateFiles(Donnees), fichier => fichier.Contains(".restauration", StringComparison.Ordinal) || fichier.Contains(".migration", StringComparison.Ordinal));
        Assert.DoesNotContain(Directory.EnumerateFiles(ParDefaut), fichier => fichier.EndsWith(".partielle", StringComparison.Ordinal));
    }

    private string[] CopiesBrutes() => [.. Directory.EnumerateFiles(ParDefaut).Where(fichier => fichier.EndsWith("-brute.db", StringComparison.Ordinal))];

    // Chaque fichier du dossier de données, copies comprises, et son empreinte ; sans le verrou, que tient l'API, ni le
    // journal WAL vide et l'index « -shm » qu'une simple lecture d'une base en WAL laisse à côté d'elle.
    private Dictionary<string, string> Empreintes() => Directory.EnumerateFiles(Donnees, "*", SearchOption.AllDirectories)
        .Where(fichier => Path.GetFileName(fichier) != VerrouDeLInstance.NomDuFichier
            && !fichier.EndsWith("-shm", StringComparison.Ordinal)
            && !(fichier.EndsWith("-wal", StringComparison.Ordinal) && new FileInfo(fichier).Length == 0))
        .ToDictionary(fichier => Path.GetRelativePath(Donnees, fichier), fichier => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fichier))));

    private void Abimer(Panne panne)
    {
        switch (panne)
        {
            case Panne.EnTeteEcrase:
                Ecraser(Fichier, 0, 100);
                break;
            case Panne.Tronquee:
                using (var flux = new FileStream(Fichier, FileMode.Open, FileAccess.Write))
                {
                    flux.SetLength(flux.Length / TailleDePage / 2 * TailleDePage);
                }

                break;
            case Panne.HistoriqueIllisible:
                Ecraser(Fichier, (Racine("__EFMigrationsHistory") - 1) * TailleDePage, TailleDePage);
                break;
            case Panne.AbimeeAvantUneMiseAJour:
                // L'historique se lit, une mise à jour attend, et la copie d'avant échoue sur la table abîmée.
                PoserUneBaseDe12();
                Ecraser(Fichier, (Racine("Candidatures") - 1) * TailleDePage, TailleDePage);
                break;
            case Panne.FormatDuSchemaInconnu:
                Ecraser(Fichier, 47, 1);
                break;
            case Panne.AutreTailleDePage:
                // L'en-tête annonce des pages de 8192 octets : la copie, saine, ne se compare pas à lui.
                using (var flux = new FileStream(Fichier, FileMode.Open, FileAccess.Write))
                {
                    flux.Position = 16;
                    flux.WriteByte(0x20);
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(panne));
        }
    }

    private int Racine(string objet) => int.Parse(Assert.Single(Lire(Fichier, $"SELECT rootpage FROM sqlite_master WHERE name = '{objet}'")), CultureInfo.InvariantCulture);

    // Une base arrêtée à la migration de #12 : plusieurs migrations de l'exe l'attendent.
    private void PoserUneBaseDe12()
    {
        File.Delete(Fichier);
        CreerUneBase(Fichier, "20261120135647_HistoriqueDesCandidatures", "Comptable A", "Chauffeur B");
    }

    private string DuJour(int jour) => NomsDesCopies.DuJour(Installation, new DateOnly(2026, 12, jour));

    private void PoserLaCopie(string nom, DateTime ecriteLe, Action<string>? modifier = null, string? dossier = null)
    {
        var copie = Path.Combine(dossier ?? ParDefaut, nom);
        File.Copy(UneCopie, copie);
        modifier?.Invoke(copie);
        File.SetLastWriteTimeUtc(copie, ecriteLe);
    }

    private void ChoisirLeDossier(string dossier) =>
        File.WriteAllText(new DossierDeLaBase(Donnees).FichierDesReglages, $$"""{ "dossierDesSauvegardes": {{JsonSerializer.Serialize(dossier)}} }""");

    private static void CreerUneBase(string fichier, string? migration, params string[] postes)
    {
        var options = new DbContextOptionsBuilder<BaseDeSollicito>().UseSqlite(CopieDeLaBase.ChaineDeConnexion(fichier, SqliteOpenMode.ReadWriteCreate)).Options;
        using (var baseDeSollicito = new BaseDeSollicito(options))
        {
            baseDeSollicito.GetService<IMigrator>().Migrate(migration);
        }

        using var connexion = Ouvrir(fichier);
        Executer(connexion, "INSERT INTO Entreprises (Id, Nom, Cle) VALUES (1, 'Atelier Azur fictif', 'atelier azur fictif')");
        foreach (var poste in postes)
        {
            Executer(connexion, $"INSERT INTO Candidatures (EntrepriseId, Poste, EnvoyeeLe, Statut) VALUES (1, '{poste}', '2026-11-02 09:00:00', 'Envoyee')");
        }
    }

    private static void Ecraser(string fichier, int position, int longueur)
    {
        using var flux = new FileStream(fichier, FileMode.Open, FileAccess.Write, FileShare.None);
        flux.Position = position;
        flux.Write([.. Enumerable.Repeat((byte)0x5A, longueur)]);
    }

    private static bool Contient(string fichier, string texte) => File.ReadAllBytes(fichier).AsSpan().IndexOf(Encoding.UTF8.GetBytes(texte)) >= 0;

    private static void CopierOuvert(string source, string destination)
    {
        using var lu = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ecrit = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        lu.CopyTo(ecrit);
    }

    private static SqliteConnection Ouvrir(string fichier, SqliteOpenMode mode = SqliteOpenMode.ReadWrite)
    {
        var connexion = new SqliteConnection(CopieDeLaBase.ChaineDeConnexion(fichier, mode));
        connexion.Open();
        return connexion;
    }

    private static void Modifier(string fichier, string instruction)
    {
        using var connexion = Ouvrir(fichier);
        Executer(connexion, instruction);
    }

    private static void Executer(SqliteConnection connexion, string instruction)
    {
        using var commande = connexion.CreateCommand();
        commande.CommandText = instruction;
        commande.ExecuteNonQuery();
    }

    private static string[] Lire(string fichier, string requete)
    {
        using var connexion = Ouvrir(fichier, SqliteOpenMode.ReadOnly);
        using var commande = connexion.CreateCommand();
        commande.CommandText = requete;
        using var lecture = commande.ExecuteReader();
        var valeurs = new List<string>();
        while (lecture.Read())
        {
            valeurs.Add(Convert.ToString(lecture.GetValue(0), CultureInfo.InvariantCulture)!);
        }

        return [.. valeurs];
    }

    /// <summary>Le dialogue remplacé : il garde les questions, et ce que contient le dossier pendant qu'il est ouvert.</summary>
    private sealed class FauxDialogue : IConfirmationDeLaRestauration
    {
        public bool Reponse { get; set; }

        public List<QuestionDeRestauration> Questions { get; } = [];

        public Func<Dictionary<string, string>>? Regarder { get; set; }

        public Dictionary<string, string>? PendantLaQuestion { get; private set; }

        public bool Confirmer(IWin32Window? proprietaire, QuestionDeRestauration question)
        {
            // Au lancement, aucune fenêtre ne peut posséder le dialogue.
            Assert.Null(proprietaire);
            Questions.Add(question);
            PendantLaQuestion = Regarder?.Invoke();
            return Reponse;
        }
    }

    /// <summary>Un disque plein à l'étape donnée, à chaque fois qu'elle passe.</summary>
    private sealed class EtapesEnPanne : IEtapesDeLaRestauration
    {
        public EtapeDeLaRestauration? Panne { get; set; }

        public void Atteinte(EtapeDeLaRestauration etape)
        {
            if (etape == Panne)
            {
                throw new IOException("Disque plein (essai).", unchecked((int)0x80070070));
            }
        }
    }

    /// <summary>Chaque entrée de journal, message et exception compris.</summary>
    private sealed class CaptureDuJournal : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> _entrees = new();

        private int _entreesDeDetail;

        public string[] Entrees => [.. _entrees];

        public int EntreesDeDetail => Volatile.Read(ref _entreesDeDetail);

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            _entrees.Enqueue(formatter(state, exception) + exception);
            if (logLevel <= LogLevel.Debug)
            {
                Interlocked.Increment(ref _entreesDeDetail);
            }
        }

        public void Dispose()
        {
        }
    }
}
