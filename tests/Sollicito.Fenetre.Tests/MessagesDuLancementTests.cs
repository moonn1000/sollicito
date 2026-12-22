using Sollicito.Infrastructure.Persistance;

namespace Sollicito.Fenetre.Tests;

/// <summary>
/// Ce que la fenêtre dit d'un lancement qui a échoué (#26) : une mise à jour de la base ratée a son message, qui dit que
/// la base n'a pas changé et où est la copie d'avant ; un second lancement dit que Sollicito est déjà ouvert (#125) ;
/// toute autre erreur, le message général. Aucun ne cite de chemin.
/// </summary>
public sealed class MessagesDuLancementTests
{
    public static TheoryData<Exception> EchecsDeLaMiseAJour => new()
    {
        new MiseAJourDeLaBaseEchouee(RaisonDeLEchec.Migration, "SqliteException"),
        new InvalidOperationException("Enveloppe", new MiseAJourDeLaBaseEchouee(RaisonDeLEchec.Migration, "SqliteException")),
        new AggregateException(new IOException("autre"), new MiseAJourDeLaBaseEchouee(RaisonDeLEchec.Migration, "SqliteException")),
    };

    [Theory]
    [MemberData(nameof(EchecsDeLaMiseAJour))]
    public void Une_migration_ratee_dit_que_la_base_n_a_pas_change_et_ou_est_la_copie_d_avant(Exception erreur)
    {
        var message = MessagesDuLancement.Pour(erreur);

        Assert.Equal(MiseAJourDeLaBaseEchouee.MessageDeLaMigration, message);
        Assert.Contains("elle est restée telle qu'avant", message, StringComparison.Ordinal);
        Assert.Contains(@"%LOCALAPPDATA%\Sollicito\Sauvegardes", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Une_copie_d_avant_impossible_dit_que_la_base_n_a_pas_ete_touchee()
    {
        var message = MessagesDuLancement.Pour(new MiseAJourDeLaBaseEchouee(RaisonDeLEchec.CopieDAvant, "IOException"));

        Assert.Equal(MiseAJourDeLaBaseEchouee.MessageDeLaCopieDAvant, message);
        Assert.Contains("il ne l'a pas touchée", message, StringComparison.Ordinal);
    }

    public static TheoryData<Exception> SecondsLancements => new()
    {
        new BaseDejaOuverte(),
        new InvalidOperationException("Enveloppe", new BaseDejaOuverte()),
        new AggregateException(new IOException("autre"), new BaseDejaOuverte()),
    };

    [Theory]
    [MemberData(nameof(SecondsLancements))]
    public void Un_second_lancement_dit_que_Sollicito_est_deja_ouvert(Exception erreur)
    {
        var message = MessagesDuLancement.Pour(erreur);

        // Le texte validé mot pour mot, écrit ici en entier : remettre le message général ferait échouer ce test (#125).
        Assert.Equal("Sollicito est déjà ouvert. Passez à sa fenêtre, ou fermez-la avant de le relancer.", message);
    }

    [Fact]
    public void Toute_autre_erreur_donne_le_message_general_sans_reprendre_le_sien()
    {
        var message = MessagesDuLancement.Pour(new IOException(@"Cannot create 'C:\Users\Compte.Fictif\AppData\Local\Sollicito'"));

        Assert.Equal(MessagesDuLancement.ApiNonDemarree, message);
    }

    // Les textes de #96, écrits ici en entier.
    [Fact]
    public void Une_base_abimee_sans_restauration_a_ses_messages()
    {
        Assert.Equal("Votre base est abîmée et ne s'ouvre plus. Sollicito n'a trouvé aucune sauvegarde utilisable et n'a rien changé.", MessagesDuLancement.AucuneCopieUtilisable);
        Assert.Equal("La restauration n'a pas pu se faire : votre base n'a pas changé. Si le disque est plein, libérez de la place, puis relancez Sollicito.", MessagesDuLancement.RestaurationImpossible);
        Assert.Equal("Votre base a été restaurée, mais Sollicito n'a pas pu s'ouvrir. Relancez-le.", MessagesDuLancement.RestaureeSansOuverture);
        Assert.Equal("Message.", MessagesDuLancement.AvecLeDossierChoisi("Message.", dossierChoisiIllisible: false));
        Assert.Equal(
            "Message.\n\nLe dossier que vous avez choisi pour vos sauvegardes n'a pas pu être lu : une copie plus récente s'y trouve peut-être. "
            + "Rebranchez son support, puis relancez Sollicito.",
            MessagesDuLancement.AvecLeDossierChoisi("Message.", dossierChoisiIllisible: true));
    }

    [Fact]
    public void Seule_une_base_abimee_se_dit_abimee()
    {
        Assert.True(MessagesDuLancement.EstUneBaseAbimee(new BaseAbimee()));
        Assert.True(MessagesDuLancement.EstUneBaseAbimee(new AggregateException(new IOException("autre"), new BaseAbimee())));
        Assert.False(MessagesDuLancement.EstUneBaseAbimee(new BaseDejaOuverte()));
        Assert.False(MessagesDuLancement.EstUneBaseAbimee(new MiseAJourDeLaBaseEchouee(RaisonDeLEchec.CopieDAvant, "SqliteException")));
    }

    [Fact]
    public void Aucun_message_ne_cite_un_chemin_developpe()
    {
        foreach (var message in new[] { MiseAJourDeLaBaseEchouee.MessageDeLaMigration, MiseAJourDeLaBaseEchouee.MessageDeLaCopieDAvant, MessagesDuLancement.ApiNonDemarree, MessagesDuLancement.DejaOuvert })
        {
            Assert.DoesNotContain(@":\", message, StringComparison.Ordinal);
            Assert.DoesNotContain(Environment.UserName, message, StringComparison.OrdinalIgnoreCase);
        }
    }
}
