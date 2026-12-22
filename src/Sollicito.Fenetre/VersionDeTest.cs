#if VERSION_DE_TEST
using System.Globalization;
using Sollicito.Application.Export;
using Sollicito.Application.Sauvegardes;

namespace Sollicito.Fenetre;

/// <summary>
/// La version de test (configuration Test), que pilote le test Playwright de la vraie fenêtre (ADR-0003, « Runtime
/// et tests ») et qui ne se publie jamais (Sollicito.Fenetre.csproj). Elle reprend les réglages de la version publiée
/// et ne s'en écarte que sur ces points, réglés par des variables d'environnement que pose le test :
/// <list type="bullet">
/// <item>le protocole CDP ouvert sur le port que le test choisit, en 127.0.0.1 ;</item>
/// <item>un dossier de données donné par le test, sans lequel elle refuse de se lancer : elle ne touche jamais à
/// celui de l'utilisateur ;</item>
/// <item>les liens externes notés dans un fichier de ce dossier au lieu d'être ouverts dans le navigateur, et les
/// navigations annulées notées dans un autre ;</item>
/// <item>le dossier de téléchargement placé dans ce dossier, où tomberait un téléchargement admis ;</item>
/// <item>une caméra et un micro simulés, pour que leur demande de permission ne dépende pas du poste ;</item>
/// <item>ses messages d'erreur écrits sur la sortie d'erreur, sans boîte de dialogue (<see cref="Signalement"/>) ;</item>
/// <item>le dialogue de dossier des sauvegardes remplacé par le dossier que le test écrit dans un fichier de ce
/// dossier, sans dialogue (#26) ; sans ce fichier, le choix est annulé. Tant qu'un autre fichier de ce dossier existe, le
/// choix attend, en servant les messages de la fenêtre comme le ferait le dialogue modal (#118) ;</item>
/// <item>le lien <c>mailto</c> du brouillon d'une relance noté dans un fichier de ce dossier au lieu d'être ouvert dans
/// la messagerie (#14) ;</item>
/// <item>le dialogue de la restauration remplacé par un fichier de ce dossier (#28) : il vaut le oui s'il contient
/// « restaurer » ; sans lui, la restauration est annulée. La question du dialogue est notée dans un autre fichier ;</item>
/// <item>un point d'arrêt de la restauration (#28) : à l'étape que donne une variable d'environnement, la restauration
/// écrit un fichier de ce dossier, puis attend que le test tue le processus, pour essayer un arrêt brutal ;</item>
/// <item>un point d'arrêt de l'export (#118) : à l'étape que donne une autre variable d'environnement, l'export écrit un
/// fichier de ce dossier, puis attend qu'un autre fichier y paraisse, sans fin s'il ne vient pas : le test essaie ainsi
/// les demandes faites pendant un export, et la fermeture de la fenêtre ;</item>
/// <item>les fournisseurs d'IA en ligne remplacés par un faux (#48), qui ne touche jamais le réseau : il répond selon le
/// scénario qu'un fichier de ce dossier donne (« réseau absent » sans lui), et note chaque demande dans un autre, avec
/// l'empreinte SHA-256 de l'en-tête qui porte la clé, jamais sa valeur. Le scénario « texte » rend, comme texte de l'IA,
/// le contenu d'un troisième fichier de ce dossier (#46) ;</item>
/// <item>le dialogue « Enregistrer sous » d'un export remplacé par le fichier que le test écrit dans un fichier de ce
/// dossier, et le oui à remplacer un fichier existant par une seconde ligne, « remplacer » (#49) ; sans ce fichier, ou
/// devant un fichier existant sans ce oui, l'export est annulé, comme dans le vrai dialogue. Chaque demande est notée dans
/// un autre fichier, avec le format et le nom proposé.</item>
/// <item>la notification d'une relance échue (#31) notée dans un fichier de ce dossier, titre et corps sur une ligne, au
/// lieu de s'afficher ; une variable d'environnement la fait afficher pour de vrai, pour l'unique essai à l'écran. Une
/// autre variable pose le dernier jour traité du rappel (AAAA-MM-JJ), la veille par exemple, pour que le changement de
/// jour parte à la première vérification.</item>
/// </list>
/// </summary>
internal static class VersionDeTest
{
    public const string VariableDuDossierDeDonnees = "SOLLICITO_TEST_DOSSIER_DONNEES";
    public const string VariableDuPortCdp = "SOLLICITO_TEST_PORT_CDP";
    public const string VariableDeLArretDeLaRestauration = "SOLLICITO_TEST_ARRET_RESTAURATION";
    public const string VariableDeLArretDeLExport = "SOLLICITO_TEST_ARRET_EXPORT";
    public const string VariableDuDernierJourTraite = "SOLLICITO_TEST_DERNIER_JOUR_TRAITE";
    public const string VariableDeLaNotificationALEcran = "SOLLICITO_TEST_NOTIFICATION_A_L_ECRAN";
    public const string FichierDesNotifications = "notifications.txt";
    public const string FichierDesLiensOuverts = "liens-ouverts.txt";
    public const string FichierDesNavigationsAnnulees = "navigations-annulees.txt";
    public const string DossierDesTelechargements = "telechargements";
    public const string FichierDuDossierAChoisir = "dossier-a-choisir.txt";
    public const string FichierDuChoixEnAttente = "dossier-en-attente.txt";
    public const string FichierDesBrouillonsOuverts = "brouillons-ouverts.txt";
    public const string FichierDeLaConfirmation = "restauration-a-confirmer.txt";
    public const string FichierDesRestaurationsDemandees = "restaurations-demandees.txt";
    public const string FichierDeLArret = "restauration-arretee.txt";
    public const string FichierDuScenarioDeLIA = "ia-scenario.txt";
    public const string FichierDuTexteDeLIA = "ia-texte.txt";
    public const string FichierDesDemandesALIA = "ia-demandes.txt";
    public const string FichierDeLExportAChoisir = "export-a-choisir.txt";
    public const string FichierDesExportsDemandes = "exports-demandes.txt";
    public const string FichierDeLArretDeLExport = "export-arrete.txt";
    public const string FichierDeLaRepriseDeLExport = "export-a-reprendre.txt";

    public static Lancement Lancement()
    {
        var dossier = Environment.GetEnvironmentVariable(VariableDuDossierDeDonnees);
        if (string.IsNullOrWhiteSpace(dossier) || !Path.IsPathFullyQualified(dossier))
        {
            throw new InvalidOperationException(
                $"La version de test exige un dossier de données absolu dans {VariableDuDossierDeDonnees}.");
        }

        var arguments = "--use-fake-device-for-media-stream";
        if (int.TryParse(Environment.GetEnvironmentVariable(VariableDuPortCdp), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            && port is > 0 and <= 65535)
        {
            arguments += string.Create(CultureInfo.InvariantCulture, $" --remote-debugging-port={port}");
        }

        var navigationsAnnulees = Path.Combine(dossier, FichierDesNavigationsAnnulees);
        return new Lancement(
            dossier,
            arguments,
            new JournalDesLiens(Path.Combine(dossier, FichierDesLiensOuverts)),
            Path.Combine(dossier, DossierDesTelechargements),
            adresse => File.AppendAllText(navigationsAnnulees, adresse + Environment.NewLine),
            new ChoixLuDansUnFichier(Path.Combine(dossier, FichierDuDossierAChoisir), Path.Combine(dossier, FichierDuChoixEnAttente)),
            new JournalDesBrouillons(Path.Combine(dossier, FichierDesBrouillonsOuverts)),
            new ConfirmationLueDansUnFichier(Path.Combine(dossier, FichierDeLaConfirmation), Path.Combine(dossier, FichierDesRestaurationsDemandees)),
            EtapesArreteesParLeTest.Lire(Environment.GetEnvironmentVariable(VariableDeLArretDeLaRestauration), Path.Combine(dossier, FichierDeLArret)),
            () => new FauxFournisseurDeLIA(
                Path.Combine(dossier, FichierDuScenarioDeLIA),
                Path.Combine(dossier, FichierDuTexteDeLIA),
                Path.Combine(dossier, FichierDesDemandesALIA)),
            new ExportLuDansUnFichier(Path.Combine(dossier, FichierDeLExportAChoisir), Path.Combine(dossier, FichierDesExportsDemandes)),
            ExportArreteParLeTest.Lire(
                Environment.GetEnvironmentVariable(VariableDeLArretDeLExport),
                Path.Combine(dossier, FichierDeLArretDeLExport),
                Path.Combine(dossier, FichierDeLaRepriseDeLExport)),
            Environment.GetEnvironmentVariable(VariableDeLaNotificationALEcran) == "1"
                ? new AvisParLaZoneDeNotification()
                : new JournalDesNotifications(Path.Combine(dossier, FichierDesNotifications)),
            DateOnly.TryParseExact(Environment.GetEnvironmentVariable(VariableDuDernierJourTraite), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var jour)
                ? jour
                : null);
    }

    /// <summary>Note chaque notification que la version publiée afficherait : son titre et son corps, sur une ligne.</summary>
    private sealed class JournalDesNotifications(string fichier) : IAvisDeLaFenetre
    {
        public void Attacher(Form fenetre)
        {
        }

        public void Prevenir(int echues) =>
            File.AppendAllText(fichier, Api.Relances.TextesDuRappel.Titre + " | " + Api.Relances.TextesDuRappel.Corps(echues) + Environment.NewLine);

        public void Retirer()
        {
        }
    }

    /// <summary>
    /// Le fichier d'un export, lu dans celui que le test écrit : le chemin sur la première ligne, et « remplacer » sur la
    /// seconde pour accepter de remplacer un fichier existant. Sans ce fichier, ou devant un fichier existant sans ce oui,
    /// le choix est annulé : le vrai dialogue ne rend jamais un fichier existant sans le oui de l'utilisateur. Chaque
    /// demande note le format et le nom proposé, pour que le test les vérifie.
    /// </summary>
    private sealed class ExportLuDansUnFichier(string choix, string demandes) : IChoixDUnFichierDExport
    {
        public FichierChoisi? Choisir(IWin32Window proprietaire, FormatDExport format, string nomPropose)
        {
            File.AppendAllText(demandes, format + " " + nomPropose + Environment.NewLine);
            if (!File.Exists(choix))
            {
                return null;
            }

            var lignes = File.ReadAllLines(choix);
            var chemin = lignes.Length > 0 ? lignes[0].Trim() : "";
            var oui = lignes.Length > 1 && lignes[1].Trim() == "remplacer";
            if (chemin.Length == 0 || (File.Exists(chemin) && !oui))
            {
                return null;
            }

            return new FichierChoisi(chemin, ARemplacer: Api.Export.FichierVu.Lire(chemin));
        }
    }

    /// <summary>
    /// Le oui de la restauration, lu dans le fichier que le test écrit ; sans lui, la restauration est annulée. La question
    /// du dialogue est notée, une ligne pour le titre et une pour le texte, pour que le test vérifie la date et la perte.
    /// </summary>
    private sealed class ConfirmationLueDansUnFichier(string reponse, string questions) : IConfirmationDeLaRestauration
    {
        public bool Confirmer(IWin32Window? proprietaire, QuestionDeRestauration question)
        {
            File.AppendAllText(questions, question.Titre + Environment.NewLine + question.Texte.ReplaceLineEndings(" ") + Environment.NewLine);
            return File.Exists(reponse) && File.ReadAllText(reponse).Trim() == "restaurer";
        }
    }

    /// <summary>
    /// Le point d'arrêt de la restauration : à l'étape donnée, écrit son nom dans un fichier, puis attend sans fin, sur le
    /// fil de la restauration ; le test tue alors le processus par son PID. Sans étape valide, rien ne s'arrête.
    /// </summary>
    private sealed class EtapesArreteesParLeTest(EtapeDeLaRestauration arret, string fichier) : Api.Sauvegardes.IEtapesDeLaRestauration
    {
        public static Api.Sauvegardes.IEtapesDeLaRestauration? Lire(string? etape, string fichier) =>
            Enum.TryParse<EtapeDeLaRestauration>(etape, ignoreCase: false, out var arret) && Enum.IsDefined(arret)
                ? new EtapesArreteesParLeTest(arret, fichier)
                : null;

        public void Atteinte(EtapeDeLaRestauration etape)
        {
            if (etape != arret)
            {
                return;
            }

            File.WriteAllText(fichier, etape.ToString());
            Thread.Sleep(Timeout.Infinite);
        }
    }

    /// <summary>
    /// Le point d'arrêt de l'export : à l'étape donnée, écrit son nom dans un fichier, puis attend, sur le fil de l'export,
    /// que le fichier de reprise paraisse ; sans lui, il attend sans fin. Sans étape valide, rien ne s'arrête.
    /// </summary>
    private sealed class ExportArreteParLeTest(EtapeDeLExport arret, string fichier, string reprise) : Api.Export.IEtapesDeLExport
    {
        public static Api.Export.IEtapesDeLExport? Lire(string? etape, string fichier, string reprise) =>
            Enum.TryParse<EtapeDeLExport>(etape, ignoreCase: false, out var arret) && Enum.IsDefined(arret)
                ? new ExportArreteParLeTest(arret, fichier, reprise)
                : null;

        public void Atteinte(EtapeDeLExport etape)
        {
            if (etape != arret)
            {
                return;
            }

            File.WriteAllText(fichier, etape.ToString());
            while (!File.Exists(reprise))
            {
                Thread.Sleep(50);
            }
        }
    }

    /// <summary>Note chaque lien que la version publiée ouvrirait dans le navigateur par défaut.</summary>
    private sealed class JournalDesLiens(string fichier) : IOuvreurDeLiens
    {
        public void Ouvrir(Uri lien) => File.AppendAllText(fichier, lien.AbsoluteUri + Environment.NewLine);
    }

    /// <summary>Note chaque brouillon que la version publiée ouvrirait dans la messagerie : son lien mailto, sur une ligne.</summary>
    private sealed class JournalDesBrouillons(string fichier) : IOuvreurDeBrouillons
    {
        public bool Ouvrir(string lien)
        {
            File.AppendAllText(fichier, lien + Environment.NewLine);
            return true;
        }
    }

    /// <summary>
    /// Le dossier que le test a écrit dans le fichier, au lieu du dialogue ; sans fichier, le choix est annulé. Tant que le
    /// fichier d'attente existe, le choix reste ouvert, et sert les messages de la fenêtre comme la boucle d'un dialogue
    /// modal : les demandes de la page arrivent pendant le choix (#118).
    /// </summary>
    private sealed class ChoixLuDansUnFichier(string fichier, string attente) : IChoixDUnDossier
    {
        public string? Choisir(IWin32Window proprietaire, string dossierActuel)
        {
            while (File.Exists(attente))
            {
                System.Windows.Forms.Application.DoEvents();
                Thread.Sleep(20);
            }

            return File.Exists(fichier) ? File.ReadAllText(fichier).Trim() : null;
        }
    }
}
#endif
