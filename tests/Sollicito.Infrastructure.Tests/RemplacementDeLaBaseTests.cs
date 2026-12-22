using System.Runtime.Versioning;
using Microsoft.Data.Sqlite;
using Sollicito.Infrastructure.Sauvegardes;

namespace Sollicito.Infrastructure.Tests;

/// <summary>
/// Le remplacement du contenu d'une base par l'API de sauvegarde de SQLite, par tranches de pages (#28, ADR-0012) : une
/// seule transaction de la base, que SQLite ne valide qu'à la dernière tranche ; une erreur entre deux tranches la
/// défait. Il écrit aussi par-dessus une base abîmée, dont les fichiers se gardent d'abord tels quels, même quand son
/// en-tête ne se lit plus ou que son fichier est tronqué (#96, ADR-0024). Dossier temporaire ; données fictives.
/// </summary>
public sealed class RemplacementDeLaBaseTests : IDisposable
{
    private const int TailleDePage = 4096;
    private readonly string _dossier = Directory.CreateTempSubdirectory("sollicito-tests-").FullName;

    private string Base => Path.Combine(_dossier, "sollicito.db");

    private string Source => Path.Combine(_dossier, "copie.db");

    public RemplacementDeLaBaseTests()
    {
        Creer(Base, lignes: 400, poste: "Poste fictif d'avant");
        Creer(Source, lignes: 300, poste: "Poste fictif restauré");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dossier, recursive: true);
        }
        catch (IOException)
        {
            // Le dossier temporaire reste : le système le videra.
        }
    }

    [Fact]
    public async Task Le_remplacement_avance_par_tranches_dans_une_transaction_que_seule_la_derniere_valide()
    {
        var tranches = 0;
        var vuesPendant = new List<string>();

        await CopieDeLaBase.RemplacerAsync(Source, Base, TestContext.Current.CancellationToken, () =>
        {
            tranches++;
            // Une autre connexion, entre deux tranches, lit encore la base d'avant : rien n'est validé.
            vuesPendant.Add(Compter(Base));
        });

        Assert.True(tranches > 1, $"{tranches} tranche(s)");
        Assert.All(vuesPendant, vue => Assert.Equal("400", vue));
        Assert.Equal("300", Compter(Base));
        Assert.Equal("wal", Lire(Base, "PRAGMA journal_mode"));
        Assert.Equal("ok", Lire(Base, "PRAGMA integrity_check"));
    }

    [Fact]
    public async Task Une_erreur_entre_deux_tranches_defait_le_remplacement_et_laisse_la_base_d_avant_entiere()
    {
        var erreur = new IOException("Disque plein (essai).");

        var levee = await Assert.ThrowsAsync<IOException>(() => CopieDeLaBase.RemplacerAsync(Source, Base, TestContext.Current.CancellationToken, () => throw erreur));

        Assert.Same(erreur, levee);
        Assert.Equal("400", Compter(Base));
        Assert.Equal("ok", Lire(Base, "PRAGMA integrity_check"));
        Assert.Equal("wal", Lire(Base, "PRAGMA journal_mode"));
    }

    [Fact]
    public async Task Un_arret_quand_le_journal_porte_des_pages_non_validees_laisse_la_base_d_avant()
    {
        // Suites de #28 (#95, point 10). Une grosse copie déborde le cache de SQLite : des pages de la transaction vont au
        // journal -wal avant qu'elle soit validée. La base et son journal, pris tels qu'un arrêt les laisserait à cet
        // instant, se relisent à l'état d'avant.
        var grosse = Path.Combine(_dossier, "grosse.db");
        Creer(grosse, lignes: 20_000, poste: "Poste fictif restauré");
        var apresArret = Path.Combine(_dossier, "apres-arret.db");
        long octetsDuJournal = 0;

        await CopieDeLaBase.RemplacerAsync(grosse, Base, TestContext.Current.CancellationToken, () =>
        {
            var journal = new FileInfo(Base + "-wal");
            // Plus que l'en-tête de 32 octets : au moins une page, que la transaction n'a pas validée.
            if (octetsDuJournal == 0 && journal.Exists && journal.Length > 32 + TailleDePage)
            {
                CopierOuvert(Base, apresArret);
                CopierOuvert(Base + "-wal", apresArret + "-wal");
                octetsDuJournal = journal.Length;
            }
        });

        Assert.True(octetsDuJournal > 0, "Aucune page au journal avant la validation.");
        Assert.True(new FileInfo(apresArret + "-wal").Length > 32 + TailleDePage);
        Assert.Equal("ok", Lire(apresArret, "PRAGMA integrity_check"));
        Assert.Equal("400", Compter(apresArret));
        Assert.Equal("0", Lire(apresArret, "SELECT COUNT(*) FROM Candidatures WHERE Poste LIKE 'Poste fictif restauré%'"));
        // Le témoin : le remplacement, validé, a bien changé la base.
        Assert.Equal("20000", Compter(Base));
    }

    [Theory]
    [InlineData("racine de la table", 2, 0x5A)]
    [InlineData("page du milieu", 0, 0x5A)]
    [InlineData("page du milieu, mise à zéro", 0, 0x00)]
    [InlineData("dernière page", -1, 0x5A)]
    public async Task Une_base_abimee_se_remplace_et_ses_fichiers_se_gardent_d_abord_tels_quels(string _, int page, byte valeur)
    {
        var pages = (int)(new FileInfo(Base).Length / TailleDePage);
        Abimer(Base, page switch { 0 => pages / 2, -1 => pages, _ => page }, valeur);
        var abimee = await File.ReadAllBytesAsync(Base, TestContext.Current.CancellationToken);
        Assert.False(await CopieDeLaBase.SeRelitSaineAsync(Base, TestContext.Current.CancellationToken));
        // VACUUM INTO ne la copie plus : seule une copie brute la garde.
        await Assert.ThrowsAsync<SqliteException>(() => CopiesVerifiees.EcrireAsync(Base, Path.Combine(_dossier, "avant.db"), TestContext.Current.CancellationToken));
        var brute = Path.Combine(_dossier, "avant-brute.db");

        await CopiesBrutes.EcrireUneCopieBruteAsync(Base, brute, TestContext.Current.CancellationToken);
        await CopieDeLaBase.RemplacerAsync(Source, Base, TestContext.Current.CancellationToken);

        Assert.Equal(abimee, await File.ReadAllBytesAsync(brute, TestContext.Current.CancellationToken));
        Assert.True(await CopieDeLaBase.SeRelitSaineAsync(Base, TestContext.Current.CancellationToken));
        Assert.Equal("300", Compter(Base));
        Assert.Equal("wal", Lire(Base, "PRAGMA journal_mode"));
        Assert.False(File.Exists(Path.Combine(_dossier, "avant.db")));
        Assert.DoesNotContain(Directory.EnumerateFiles(_dossier), fichier => fichier.EndsWith(".partielle", StringComparison.Ordinal));
    }

    public static TheoryData<Abimage, bool> AbimagesAvecEtSansJournal()
    {
        var cas = new TheoryData<Abimage, bool>();
        foreach (var abimage in Enum.GetValues<Abimage>())
        {
            cas.Add(abimage, false);
            cas.Add(abimage, true);
        }

        return cas;
    }

    [Theory]
    [MemberData(nameof(AbimagesAvecEtSansJournal))]
    public async Task Une_base_qui_ne_s_ouvre_plus_se_remplace_et_ses_fichiers_se_gardent_d_abord_tels_quels(Abimage abimage, bool avecJournal)
    {
        if (avecJournal)
        {
            LaisserUnJournal();
        }

        Appliquer(abimage, Base);
        var abimee = await File.ReadAllBytesAsync(Base, TestContext.Current.CancellationToken);
        var journal = avecJournal ? await File.ReadAllBytesAsync(Base + "-wal", TestContext.Current.CancellationToken) : null;
        Assert.False(await CopieDeLaBase.SeRelitSaineAsync(Base, TestContext.Current.CancellationToken));
        var brute = Path.Combine(_dossier, "avant-brute.db");

        await CopiesBrutes.EcrireUneCopieBruteAsync(Base, brute, TestContext.Current.CancellationToken);
        await CopieDeLaBase.RemplacerAsync(Source, Base, TestContext.Current.CancellationToken, baseAbimee: true);

        Assert.Equal(abimee, await File.ReadAllBytesAsync(brute, TestContext.Current.CancellationToken));
        Assert.Equal(journal, avecJournal ? await File.ReadAllBytesAsync(brute + "-wal", TestContext.Current.CancellationToken) : null);
        Assert.Equal("ok", Lire(Base, "PRAGMA integrity_check"));
        Assert.Equal("300", Compter(Base));
    }

    [Theory]
    [MemberData(nameof(AbimagesAvecEtSansJournal))]
    public async Task Un_arret_pendant_le_remplacement_d_une_base_qui_ne_s_ouvre_plus_la_rend_telle_qu_avant(Abimage abimage, bool avecJournal)
    {
        // Une grosse copie déborde le cache de SQLite. Un en-tête illisible ne dit plus que la base est en WAL : sans
        // journal WAL à côté d'elle, SQLite écrit alors dans le fichier de la base avant la validation, et garde les pages
        // d'avant dans un journal « -journal ». L'arrêt se prend à cet instant.
        var grosse = Path.Combine(_dossier, "grosse.db");
        Creer(grosse, lignes: 20_000, poste: "Poste fictif restauré");
        if (avecJournal)
        {
            LaisserUnJournal();
        }

        Appliquer(abimage, Base);
        var temoin = Path.Combine(_dossier, "temoin.db");
        CopierLesFichiers(Base, temoin);
        var abimee = await File.ReadAllBytesAsync(Base, TestContext.Current.CancellationToken);
        var tailleDuJournal = avecJournal ? new FileInfo(Base + "-wal").Length : 0;
        var apresArret = Path.Combine(_dossier, "apres-arret.db");
        var pris = false;

        await CopieDeLaBase.RemplacerAsync(grosse, Base, TestContext.Current.CancellationToken, () =>
        {
            var ecrit = avecJournal ? new FileInfo(Base + "-wal").Length > tailleDuJournal : !LireOuvert(Base).AsSpan().SequenceEqual(abimee);
            if (!pris && ecrit)
            {
                CopierLesFichiers(Base, apresArret);
                pris = true;
            }
        }, baseAbimee: true);

        Assert.True(pris, "Rien d'écrit sur le disque avant la validation.");
        Assert.Equal(avecJournal, File.Exists(apresArret + "-wal"));
        Assert.Equal(!avecJournal, File.Exists(apresArret + "-journal"));
        // Le lancement suivant ouvre d'abord la base en écriture, ce qui défait la transaction, puis la relit. Le témoin,
        // la même base abîmée sans remplacement, passe par les mêmes ouvertures.
        foreach (var fichier in new[] { temoin, apresArret })
        {
            OuvrirEnEcriture(fichier);
            Assert.False(await CopieDeLaBase.SeRelitSaineAsync(fichier, TestContext.Current.CancellationToken));
        }

        if (avecJournal)
        {
            Assert.Equal(await File.ReadAllBytesAsync(temoin, TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(apresArret, TestContext.Current.CancellationToken));
        }
        else
        {
            // SQLite ne remet que des pages entières : une dernière page coupée se complète de zéros.
            Array.Resize(ref abimee, (abimee.Length + TailleDePage - 1) / TailleDePage * TailleDePage);
            Assert.Equal(abimee, await File.ReadAllBytesAsync(apresArret, TestContext.Current.CancellationToken));
        }

        // La question se repose, et le remplacement se refait.
        await CopieDeLaBase.RemplacerAsync(Source, apresArret, TestContext.Current.CancellationToken, baseAbimee: true);
        Assert.Equal("300", Compter(apresArret));
        Assert.Equal("ok", Lire(apresArret, "PRAGMA integrity_check"));
    }

    [Fact]
    public async Task Une_autre_taille_de_page_dans_l_en_tete_avec_un_journal_fait_echouer_le_remplacement_sans_rien_changer()
    {
        // La limite écrite dans l'ADR-0024 : deux pannes à la fois. Par ce journal, la base est en WAL, et SQLite y refuse
        // une copie d'une autre taille de page que celle de l'en-tête, ici 8192 au lieu de 4096.
        LaisserUnJournal();
        await using (var flux = new FileStream(Base, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            flux.Position = 16;
            flux.WriteByte(0x20);
        }

        var abimee = await File.ReadAllBytesAsync(Base, TestContext.Current.CancellationToken);
        var journal = await File.ReadAllBytesAsync(Base + "-wal", TestContext.Current.CancellationToken);
        Assert.False(await CopieDeLaBase.SeRelitSaineAsync(Base, TestContext.Current.CancellationToken));

        var refus = await Assert.ThrowsAsync<SqliteException>(() => CopieDeLaBase.RemplacerAsync(Source, Base, TestContext.Current.CancellationToken, baseAbimee: true));

        Assert.Equal(SQLitePCL.raw.SQLITE_READONLY, refus.SqliteErrorCode);
        Assert.Equal(abimee, await File.ReadAllBytesAsync(Base, TestContext.Current.CancellationToken));
        Assert.Equal(journal, await File.ReadAllBytesAsync(Base + "-wal", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("première page", "SELECT 1")]
    [InlineData("racine d'une table", "SELECT rootpage FROM sqlite_master WHERE name = 'Candidatures'")]
    // quick_check ne relit pas le contenu d'un index : il cite sa page dans son rapport, sans lever d'erreur.
    [InlineData("racine d'un index", "SELECT rootpage FROM sqlite_master WHERE name = 'IX_Poste'")]
    [UnsupportedOSPlatform("macos")]
    public async Task Une_page_que_le_disque_ne_rend_pas_leve_son_erreur_au_lieu_de_dire_la_base_abimee(string _, string requete)
    {
        var page = int.Parse(Lire(Base, requete), System.Globalization.CultureInfo.InvariantCulture);
        using var tenue = new FileStream(Base, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        tenue.Lock((page - 1) * TailleDePage, TailleDePage);

        var erreur = await Assert.ThrowsAsync<SqliteException>(() => CopieDeLaBase.SeRelitSaineAsync(Base, TestContext.Current.CancellationToken));

        Assert.Equal(SQLitePCL.raw.SQLITE_IOERR, erreur.SqliteErrorCode);
        tenue.Unlock((page - 1) * TailleDePage, TailleDePage);
        Assert.True(await CopieDeLaBase.SeRelitSaineAsync(Base, TestContext.Current.CancellationToken));
    }

    [Fact]
    [UnsupportedOSPlatform("macos")]
    public async Task Une_page_de_debordement_que_le_disque_ne_rend_pas_leve_aussi_une_erreur()
    {
        // Un texte long, comme celui d'une offre, tient sur des pages de débordement : quick_check cite celle qu'il ne lit
        // pas par une autre phrase, sans code d'erreur. Écrasée, la même page dit bien la base abîmée.
        using (var connexion = new SqliteConnection(CopieDeLaBase.ChaineDeConnexion(Base, SqliteOpenMode.ReadWrite)))
        {
            connexion.Open();
            Executer(connexion, "CREATE TABLE Offres (Id INTEGER PRIMARY KEY, Texte TEXT NOT NULL)");
            Executer(connexion, "INSERT INTO Offres (Texte) VALUES (replace(hex(zeroblob(10000)), '0', 'q'))");
        }

        // Une page de débordement : le numéro de la suivante sur quatre octets, puis rien que le texte.
        var octets = await File.ReadAllBytesAsync(Base, TestContext.Current.CancellationToken);
        var page = Enumerable.Range(1, octets.Length / TailleDePage).First(numero =>
            octets.AsSpan(((numero - 1) * TailleDePage) + 4, TailleDePage - 4).IndexOfAnyExcept((byte)'q') < 0);
        using (var tenue = new FileStream(Base, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            tenue.Lock((page - 1) * TailleDePage, TailleDePage);
            var erreur = await Assert.ThrowsAsync<SqliteException>(() => CopieDeLaBase.SeRelitSaineAsync(Base, TestContext.Current.CancellationToken));
            Assert.Equal(SQLitePCL.raw.SQLITE_IOERR, erreur.SqliteErrorCode);
            tenue.Unlock((page - 1) * TailleDePage, TailleDePage);
        }

        Assert.True(await CopieDeLaBase.SeRelitSaineAsync(Base, TestContext.Current.CancellationToken));
        Abimer(Base, page, 0x5A);
        Assert.False(await CopieDeLaBase.SeRelitSaineAsync(Base, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task La_copie_brute_garde_aussi_le_journal_et_ne_laisse_rien_de_provisoire_quand_elle_manque()
    {
        await File.WriteAllTextAsync(Base + "-wal", "journal fictif", TestContext.Current.CancellationToken);
        var brute = Path.Combine(_dossier, "avant-brute.db");

        await Assert.ThrowsAsync<IOException>(() => CopiesBrutes.EcrireUneCopieBruteAsync(Base, brute, TestContext.Current.CancellationToken, () => throw new IOException("Disque plein (essai).")));
        Assert.DoesNotContain(Directory.EnumerateFiles(_dossier), fichier => fichier.EndsWith(".partielle", StringComparison.Ordinal) || fichier.StartsWith(brute, StringComparison.Ordinal));

        await CopiesBrutes.EcrireUneCopieBruteAsync(Base, brute, TestContext.Current.CancellationToken);
        Assert.Equal(await File.ReadAllBytesAsync(Base, TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(brute, TestContext.Current.CancellationToken));
        Assert.Equal("journal fictif", await File.ReadAllTextAsync(brute + "-wal", TestContext.Current.CancellationToken));
        Assert.DoesNotContain(Directory.EnumerateFiles(_dossier), fichier => fichier.EndsWith(".partielle", StringComparison.Ordinal));
    }

    /// <summary>Ce qui empêche une base de s'ouvrir.</summary>
    public enum Abimage
    {
        EnTeteEcrase,
        EnTeteAZero,
        PremierePageEcrasee,
        PremierePageAbimeeSousLEnTete,
        FormatDuSchemaInconnu,
        RacineDUneTable,
        Tronquee,
        TronqueeEnPleinePage,
        TronqueeAUnePage,
    }

    private static void Appliquer(Abimage abimage, string fichier)
    {
        using var flux = new FileStream(fichier, FileMode.Open, FileAccess.Write, FileShare.None);
        var pages = flux.Length / TailleDePage;
        switch (abimage)
        {
            case Abimage.EnTeteEcrase:
                Ecrire(0, 100, 0x5A);
                break;
            case Abimage.EnTeteAZero:
                Ecrire(0, 100, 0x00);
                break;
            case Abimage.PremierePageEcrasee:
                Ecrire(0, TailleDePage, 0x5A);
                break;
            case Abimage.PremierePageAbimeeSousLEnTete:
                Ecrire(100, TailleDePage - 100, 0x5A);
                break;
            case Abimage.FormatDuSchemaInconnu:
                // Un seul octet de l'en-tête : SQLite rend une erreur générale, ni SQLITE_CORRUPT ni SQLITE_NOTADB.
                Ecrire(47, 1, 0x5A);
                break;
            case Abimage.RacineDUneTable:
                Ecrire(TailleDePage, TailleDePage, 0x5A);
                break;
            case Abimage.Tronquee:
                flux.SetLength(pages / 2 * TailleDePage);
                break;
            case Abimage.TronqueeEnPleinePage:
                flux.SetLength((pages / 2 * TailleDePage) + 1000);
                break;
            case Abimage.TronqueeAUnePage:
                flux.SetLength(TailleDePage);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(abimage));
        }

        void Ecrire(int position, int longueur, byte valeur)
        {
            flux.Position = position;
            flux.Write([.. Enumerable.Repeat(valeur, longueur)]);
        }
    }

    // Le journal WAL qu'un arrêt brutal laisse à côté de la base : une ligne modifiée et validée, que rien n'a encore
    // reportée dans le fichier. La première page n'y est pas : l'en-tête de la base reste le seul.
    private void LaisserUnJournal()
    {
        var prise = Path.Combine(_dossier, "prise.db");
        using (var connexion = new SqliteConnection(CopieDeLaBase.ChaineDeConnexion(Base, SqliteOpenMode.ReadWrite)))
        {
            connexion.Open();
            Executer(connexion, "PRAGMA wal_autocheckpoint = 0");
            Executer(connexion, "UPDATE Candidatures SET Poste = replace(Poste, 'fictif', 'inédit') WHERE Id = 7");
            CopierLesFichiers(Base, prise);
        }

        foreach (var suffixe in new[] { "", "-wal" })
        {
            File.Move(prise + suffixe, Base + suffixe, overwrite: true);
        }
    }

    private static void OuvrirEnEcriture(string fichier)
    {
        using var connexion = new SqliteConnection(CopieDeLaBase.ChaineDeConnexion(fichier, SqliteOpenMode.ReadWrite));
        connexion.Open();
        try
        {
            Executer(connexion, "SELECT COUNT(*) FROM Candidatures");
        }
        catch (SqliteException)
        {
            // Abîmée : seule l'ouverture compte.
        }
    }

    // La base et ses journaux, tels qu'un arrêt les laisserait. Le fichier « -shm » n'en est pas : SQLite le refait.
    private static void CopierLesFichiers(string source, string destination)
    {
        foreach (var suffixe in new[] { "", "-wal", "-journal" }.Where(suffixe => File.Exists(source + suffixe)))
        {
            CopierOuvert(source + suffixe, destination + suffixe);
        }
    }

    private static byte[] LireOuvert(string fichier)
    {
        using var flux = new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var octets = new byte[flux.Length];
        flux.ReadExactly(octets);
        return octets;
    }

    private static void Creer(string fichier, int lignes, string poste)
    {
        using var connexion = new SqliteConnection(CopieDeLaBase.ChaineDeConnexion(fichier, SqliteOpenMode.ReadWriteCreate));
        connexion.Open();
        Executer(connexion, "PRAGMA journal_mode = WAL");
        Executer(connexion, "CREATE TABLE Candidatures (Id INTEGER PRIMARY KEY, Poste TEXT NOT NULL)");
        Executer(connexion, "CREATE INDEX IX_Poste ON Candidatures (Poste)");
        using var transaction = connexion.BeginTransaction();
        for (var numero = 1; numero <= lignes; numero++)
        {
            using var commande = connexion.CreateCommand();
            commande.CommandText = "INSERT INTO Candidatures (Poste) VALUES ($poste)";
            commande.Parameters.AddWithValue("$poste", $"{poste} numéro {numero:D4}, avec un texte assez long pour remplir plusieurs pages");
            commande.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static void Abimer(string fichier, int page, byte valeur)
    {
        using var flux = new FileStream(fichier, FileMode.Open, FileAccess.Write, FileShare.None);
        flux.Position = (long)(page - 1) * TailleDePage;
        var octets = new byte[TailleDePage];
        Array.Fill(octets, valeur);
        flux.Write(octets);
    }

    // Une copie d'un fichier que SQLite tient ouvert, partagé en lecture et en écriture.
    private static void CopierOuvert(string source, string destination)
    {
        using var lu = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ecrit = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        lu.CopyTo(ecrit);
    }

    private static string Compter(string fichier) => Lire(fichier, "SELECT COUNT(*) FROM Candidatures");

    private static string Lire(string fichier, string requete)
    {
        using var connexion = new SqliteConnection(CopieDeLaBase.ChaineDeConnexion(fichier, SqliteOpenMode.ReadOnly));
        connexion.Open();
        using var commande = connexion.CreateCommand();
        commande.CommandText = requete;
        return Convert.ToString(commande.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
    }

    private static void Executer(SqliteConnection connexion, string sql)
    {
        using var commande = connexion.CreateCommand();
        commande.CommandText = sql;
        commande.ExecuteNonQuery();
    }
}
