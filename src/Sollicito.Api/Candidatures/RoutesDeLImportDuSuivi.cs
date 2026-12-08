using System.Diagnostics;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Sollicito.Api.Offres;
using Sollicito.Api.Sauvegardes;
using Sollicito.Application.Candidatures;
using Sollicito.Domain.Candidatures;

namespace Sollicito.Api.Candidatures;

/// <summary>
/// Les routes de l'import du suivi de career-ops (#64, ADR-0022), derrière les contrôles de l'API comme toutes les autres,
/// et derrière la porte de la base (#28). Elles reprennent le transport de l'import CSV (ADR-0015) : la page lit le
/// fichier ; l'API n'en reçoit que les octets, en base64, dans le corps, jamais un chemin ni un nom de fichier.
/// <list type="bullet">
/// <item><c>POST /api/candidatures/import/apercu</c> n'écrit rien : il dit ce que l'import ferait de chaque ligne du
/// tableau.</item>
/// <item><c>POST /api/candidatures/import</c> reçoit le même fichier et les lignes gardées : la base se copie d'abord,
/// puis l'examen se refait dans l'écriture exclusive, et les lignes admises s'importent en une seule transaction. Sans la
/// copie, rien n'est importé.</item>
/// </list>
/// Les journaux n'en notent que des comptes, et la sorte d'un refus : jamais une cellule, ni rien qui en soit tiré.
/// </summary>
internal static class RoutesDeLImportDuSuivi
{
    /// <summary>La borne du corps : le fichier de 4 Mo au plus, en base64 (× 4/3), son enveloppe JSON et les lignes gardées.</summary>
    public const long BorneDuCorps = 6 * 1024 * 1024;

    /// <summary>Le motif d'un accord mal formé.</summary>
    public const string AccordMalForme = "Les lignes gardées doivent être des lignes du tableau, chacune une fois.";

    public static void Declarer(IEndpointRouteBuilder routes)
    {
        routes.MapPost("/api/candidatures/import/apercu", ExaminerAsync)
            .WithName("ExaminerUnSuiviCareerOps")
            .WithSummary("L'aperçu de l'import d'un suivi de career-ops : ce que l'import ferait de chaque ligne, sans rien écrire")
            .WithDescription(
                "Le corps porte les octets du fichier applications.md de career-ops, en base64 (contenu) : UTF-8, avec ou sans BOM, "
                + "un tableau Markdown dont l'en-tête nomme Date, Company, Role et Status, ou Date, Entreprise, Rôle et Statut. "
                + "Un fichier hors du format est refusé en entier (400). Corps de 6 Mio au plus.")
            .WithMetadata(new RequestSizeLimitAttribute(BorneDuCorps))
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .WithTags("Candidatures");

        routes.MapPost("/api/candidatures/import", ImporterAsync)
            .WithName("ImporterUnSuiviCareerOps")
            .WithSummary("Importer un suivi de career-ops, en une seule transaction")
            .WithDescription(
                "Le corps porte le même fichier (contenu) et les numéros des lignes dont l'utilisateur garde le doublon possible (garder). "
                + "Une ligne déjà enregistrée ou en double est écartée ; un doublon possible non gardé aussi ; une ligne pas envoyée n'entre pas. "
                + "Corps de 6 Mio au plus. La base se copie d'abord, comme avant une restauration : si la copie ne se fait pas, rien n'est importé (409).")
            .WithMetadata(new RequestSizeLimitAttribute(BorneDuCorps))
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .WithTags("Candidatures");
    }

    private static async Task<Results<Ok<CompteRenduDUnSuivi>, ValidationProblem>> ExaminerAsync(
        SuiviAExaminer corps,
        ImportDuSuiviCareerOps import,
        ILogger<JournalDeLImportDuSuivi> journal,
        CancellationToken annulation)
    {
        if (Lire(corps.Contenu, journal) is not { } suivi)
        {
            return Refuser(corps.Contenu);
        }

        var sorts = await import.ExaminerAsync(suivi, annulation);
        var compteRendu = CompteRendu(suivi, sorts);
        var comptes = compteRendu.Comptes;
        JournalDeLImportDuSuivi.SuiviExamine(journal, comptes.Lignes, comptes.AImporter, comptes.DoublonsPossibles, comptes.DejaEnregistrees + comptes.EnDouble, comptes.PasEnvoyees, comptes.Invalides);
        return TypedResults.Ok(compteRendu);
    }

    private static async Task<Results<Ok<CompteRenduDUnSuivi>, ValidationProblem, ProblemHttpResult>> ImporterAsync(
        SuiviAImporter corps,
        ImportDuSuiviCareerOps import,
        SauvegardesDeLaBase sauvegardes,
        ILogger<JournalDeLImportDuSuivi> journal,
        CancellationToken annulation)
    {
        if (Lire(corps.Contenu, journal) is not { } suivi)
        {
            return Refuser(corps.Contenu);
        }

        var numeros = suivi.Lignes.Select(ligne => ligne.Numero).ToHashSet();
        var gardees = corps.Garder ?? [];
        if (gardees.Length > LectureDUnSuiviCareerOps.LignesMaximales || gardees.Distinct().Count() != gardees.Length || !gardees.All(numeros.Contains))
        {
            JournalDeLImportDuSuivi.AccordRefuse(journal);
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]>(StringComparer.Ordinal) { [RoutesDeLImport.ChampDesLignesGardees] = [AccordMalForme] },
                title: RoutesDeLImport.TitreDeLAccordRefuse);
        }

        var gardes = gardees.ToHashSet();
        var rangsGardes = new HashSet<int>();
        for (var rang = 0; rang < suivi.Lignes.Count; rang++)
        {
            if (gardes.Contains(suivi.Lignes[rang].Numero))
            {
                rangsGardes.Add(rang);
            }
        }

        // D10 de l'ADR-0001 : l'import est précédé d'une sauvegarde, la copie d'avant une restauration, faite juste avant
        // l'écriture exclusive. Sans elle, rien n'est importé.
        if (await sauvegardes.FaireLaCopieDAvantLImportAsync(RoutesDeLImport.AttenteDeLaCopie, annulation) is { } motif)
        {
            JournalDeLImportDuSuivi.CopieImpossible(journal, motif);
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: RoutesDeLImport.TitreDeLaCopieImpossible);
        }

        JournalDeLImportDuSuivi.CopieFaite(journal);
        var sorts = await import.ImporterAsync(suivi, rangsGardes, annulation);
        var compteRendu = CompteRendu(suivi, sorts);
        var comptes = compteRendu.Comptes;
        JournalDeLImportDuSuivi.SuiviImporte(journal, comptes.Importees, comptes.DejaEnregistrees + comptes.EnDouble + comptes.DoublonsPossibles, comptes.PasEnvoyees, comptes.Invalides);
        return TypedResults.Ok(compteRendu);
    }

    // Le tableau lu, ou rien s'il est refusé : le journal ne note que la sorte du refus.
    private static SuiviCareerOps? Lire(byte[]? contenu, ILogger journal)
    {
        switch (LectureDUnSuiviCareerOps.Lire(contenu ?? []))
        {
            case LectureDuSuivi.Lu lu:
                return lu.Suivi;
            case LectureDuSuivi.Refuse refus:
                JournalDeLImportDuSuivi.SuiviRefuse(journal, refus.Sorte.ToString());
                return null;
            default:
                throw new UnreachableException();
        }
    }

    // Le refus du fichier, relu pour son message : la lecture est pure, et le refus le même.
    private static ValidationProblem Refuser(byte[]? contenu) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                [RoutesDeLImport.ChampDuContenu] = [((LectureDuSuivi.Refuse)LectureDUnSuiviCareerOps.Lire(contenu ?? [])).Message],
            },
            title: RoutesDeLImport.TitreDuRefus);

    // Le compte rendu, dans l'ordre du fichier. Une ligne invalide ne porte que ses motifs, une ligne pas envoyée rien
    // d'autre que son sort ; une ligne admise, ce qu'elle fait entrer, et ce qui explique son sort.
    private static CompteRenduDUnSuivi CompteRendu(SuiviCareerOps suivi, IReadOnlyList<SortDUneLigneDuSuivi> sorts)
    {
        var numeroDuRang = suivi.Lignes.Select(ligne => ligne.Numero).ToArray();
        IReadOnlyList<int> Numeros(IReadOnlyList<int> rangs) => [.. rangs.Select(rang => numeroDuRang[rang])];

        var lignes = new List<LigneDuSuiviRendue>(sorts.Count);
        for (var rang = 0; rang < sorts.Count; rang++)
        {
            var numero = numeroDuRang[rang];
            lignes.Add(sorts[rang] switch
            {
                SortDUneLigneDuSuivi.Invalide invalide => LigneDuSuiviRendue.Seule(numero, SortsDesLignesDuSuivi.Invalide) with { Refus = invalide.Refus },
                SortDUneLigneDuSuivi.PasEnvoyee => LigneDuSuiviRendue.Seule(numero, SortsDesLignesDuSuivi.PasEnvoyee),
                SortDUneLigneDuSuivi.AImporter a => LigneDuSuiviRendue.Admise(numero, SortsDesLignesDuSuivi.AImporter, a.Ligne),
                SortDUneLigneDuSuivi.Importee importee => LigneDuSuiviRendue.Admise(numero, SortsDesLignesDuSuivi.Importee, importee.Ligne) with
                {
                    Candidature = importee.Id,
                    Doublons = importee.Doublons?.EnBase,
                    NombreDeDoublons = importee.Doublons?.NombreEnBase,
                    LignesDuFichier = importee.Doublons is null ? null : Numeros(importee.Doublons.RangsDuFichier),
                    NombreDeLignesDuFichier = importee.Doublons?.NombreDansLeFichier,
                },
                SortDUneLigneDuSuivi.DejaEnregistree deja => LigneDuSuiviRendue.Admise(numero, SortsDesLignesDuSuivi.DejaEnregistree, deja.Ligne) with { Trouvee = deja.Trouvee },
                SortDUneLigneDuSuivi.EnDouble enDouble => LigneDuSuiviRendue.Admise(numero, SortsDesLignesDuSuivi.EnDouble, enDouble.Ligne) with { LigneDOrigine = numeroDuRang[enDouble.RangDOrigine] },
                SortDUneLigneDuSuivi.DoublonPossible doublon => LigneDuSuiviRendue.Admise(numero, SortsDesLignesDuSuivi.DoublonPossible, doublon.Ligne) with
                {
                    Doublons = doublon.Doublons.EnBase,
                    NombreDeDoublons = doublon.Doublons.NombreEnBase,
                    LignesDuFichier = Numeros(doublon.Doublons.RangsDuFichier),
                    NombreDeLignesDuFichier = doublon.Doublons.NombreDansLeFichier,
                },
                _ => throw new UnreachableException(),
            });
        }

        var compte = lignes.ToLookup(ligne => ligne.Sort);
        var noms = suivi.NomsDesColonnes;
        return new CompteRenduDUnSuivi(
            lignes,
            new ComptesDuSuivi(
                Lignes: lignes.Count,
                AImporter: compte[SortsDesLignesDuSuivi.AImporter].Count(),
                Importees: compte[SortsDesLignesDuSuivi.Importee].Count(),
                DejaEnregistrees: compte[SortsDesLignesDuSuivi.DejaEnregistree].Count(),
                EnDouble: compte[SortsDesLignesDuSuivi.EnDouble].Count(),
                DoublonsPossibles: compte[SortsDesLignesDuSuivi.DoublonPossible].Count(),
                PasEnvoyees: compte[SortsDesLignesDuSuivi.PasEnvoyee].Count(),
                Invalides: compte[SortsDesLignesDuSuivi.Invalide].Count()),
            new NomsDesColonnesDuSuivi(
                noms[ColonneDuSuivi.Date],
                noms[ColonneDuSuivi.Entreprise],
                noms[ColonneDuSuivi.Poste],
                noms[ColonneDuSuivi.Statut]));
    }
}

/// <summary>
/// Le journal de l'import du suivi de career-ops (#64) : des comptes et la sorte d'un refus, jamais une cellule, une
/// entreprise, un poste, une date ni le nom du fichier.
/// </summary>
internal sealed partial class JournalDeLImportDuSuivi
{
    [LoggerMessage(EventId = 140, Level = LogLevel.Information, Message = "Suivi career-ops refusé ({Sorte}).")]
    internal static partial void SuiviRefuse(ILogger journal, string sorte);

    [LoggerMessage(EventId = 141, Level = LogLevel.Information, Message = "Suivi career-ops examiné : {Lignes} lignes, {AImporter} à importer, {DoublonsPossibles} doublons possibles, {Ecartees} écartées, {PasEnvoyees} pas envoyées, {Invalides} invalides.")]
    internal static partial void SuiviExamine(ILogger journal, int lignes, int aImporter, int doublonsPossibles, int ecartees, int pasEnvoyees, int invalides);

    [LoggerMessage(EventId = 142, Level = LogLevel.Information, Message = "Suivi career-ops importé : {Importees} candidatures importées, {Ecartees} écartées, {PasEnvoyees} pas envoyées, {Invalides} invalides.")]
    internal static partial void SuiviImporte(ILogger journal, int importees, int ecartees, int pasEnvoyees, int invalides);

    [LoggerMessage(EventId = 143, Level = LogLevel.Information, Message = "Import du suivi refusé : lignes gardées mal désignées.")]
    internal static partial void AccordRefuse(ILogger journal);

    [LoggerMessage(EventId = 144, Level = LogLevel.Information, Message = "Import d'un suivi career-ops : copie de la base faite avant lui.")]
    internal static partial void CopieFaite(ILogger journal);

    [LoggerMessage(EventId = 145, Level = LogLevel.Warning, Message = "Import du suivi refusé : la copie de la base avant lui n'a pas pu se faire ({Motif}).")]
    internal static partial void CopieImpossible(ILogger journal, string motif);
}

/// <summary>Le corps de l'aperçu : les octets du fichier, en base64, et rien d'autre.</summary>
/// <param name="Contenu">Les octets du fichier.</param>
public sealed record SuiviAExaminer(byte[]? Contenu);

/// <summary>Le corps de l'import : les octets du même fichier, et les numéros des lignes dont le doublon possible est gardé.</summary>
/// <param name="Contenu">Les octets du fichier.</param>
/// <param name="Garder">Les numéros de ligne des doublons possibles gardés ; un autre numéro de ligne du tableau est sans effet.</param>
public sealed record SuiviAImporter(byte[]? Contenu, int[]? Garder);

/// <summary>
/// Le compte rendu d'un suivi, à l'aperçu comme à l'import : chaque ligne du tableau, dans l'ordre du fichier, les
/// comptes, et le nom des colonnes lues dans la forme que l'en-tête emploie, tel que le code l'écrit.
/// </summary>
public sealed record CompteRenduDUnSuivi(IReadOnlyList<LigneDuSuiviRendue> Lignes, ComptesDuSuivi Comptes, NomsDesColonnesDuSuivi Colonnes);

/// <summary>Le nom de chaque colonne lue, sous la forme de l'en-tête (Company ou Entreprise…), pour nommer la colonne d'un motif.</summary>
public sealed record NomsDesColonnesDuSuivi(string Date, string Company, string Role, string Status);

/// <summary>
/// Le sort d'une ligne du tableau. Une ligne invalide ne porte que son numéro et ses motifs, jamais son contenu ; une
/// ligne pas envoyée, son numéro seul ; une ligne admise, ce qu'elle fait entrer, et ce qui explique son sort.
/// </summary>
/// <param name="Ligne">Son numéro : la première ligne du fichier est la ligne 1.</param>
/// <param name="Sort">Son sort (<see cref="SortsDesLignesDuSuivi"/>).</param>
/// <param name="Entreprise">Le nom de l'entreprise lu, pour une ligne admise.</param>
/// <param name="Poste">Le poste lu, pour une ligne admise.</param>
/// <param name="EnvoyeeLe">L'instant de l'envoi, en UTC : la date de la ligne à 00:00, heure du poste.</param>
/// <param name="Statut">Le statut de Sollicito où la candidature arrive.</param>
/// <param name="Candidature">L'identifiant de la candidature importée.</param>
/// <param name="Trouvee">La candidature déjà enregistrée, de même entreprise, même poste et même jour.</param>
/// <param name="LigneDOrigine">La ligne d'avant du fichier, de même entreprise, même poste et même jour.</param>
/// <param name="Doublons">Les candidatures en base de même entreprise et de même poste, envoyées un autre jour : les dix plus proches au plus (<see cref="DoublonsDUneLigne.Montres"/>), par identifiant.</param>
/// <param name="NombreDeDoublons">Le nombre de ces candidatures, en tout.</param>
/// <param name="LignesDuFichier">Les lignes d'avant du fichier, de même entreprise et de même poste, à un autre jour : les dix plus proches au plus, dans l'ordre du fichier.</param>
/// <param name="NombreDeLignesDuFichier">Le nombre de ces lignes, en tout.</param>
/// <param name="Refus">Les motifs d'une ligne invalide, par colonne (date, company, role, status), ou sous « ligne ».</param>
public sealed record LigneDuSuiviRendue(
    int Ligne,
    string Sort,
    string? Entreprise,
    string? Poste,
    DateTime? EnvoyeeLe,
    StatutDeCandidature? Statut,
    int? Candidature,
    CandidatureTrouvee? Trouvee,
    int? LigneDOrigine,
    IReadOnlyList<CandidatureTrouvee>? Doublons,
    int? NombreDeDoublons,
    IReadOnlyList<int>? LignesDuFichier,
    int? NombreDeLignesDuFichier,
    IReadOnlyDictionary<string, string[]>? Refus)
{
    internal static LigneDuSuiviRendue Seule(int ligne, string sort) =>
        new(ligne, sort, null, null, null, null, null, null, null, null, null, null, null, null);

    internal static LigneDuSuiviRendue Admise(int ligne, string sort, LigneAdmise admise) =>
        new(ligne, sort, admise.NomDeLEntreprise, admise.Poste, admise.EnvoyeeLe, admise.Statut, null, null, null, null, null, null, null, null);
}

/// <summary>Les sorts d'une ligne du tableau, tels que la réponse les écrit.</summary>
public static class SortsDesLignesDuSuivi
{
    /// <summary>À l'aperçu : la ligne s'importera.</summary>
    public const string AImporter = "aImporter";

    /// <summary>À l'import : la ligne est importée.</summary>
    public const string Importee = "importee";

    /// <summary>Une candidature de même entreprise, même poste et même jour est déjà en base : écartée.</summary>
    public const string DejaEnregistree = "dejaEnregistree";

    /// <summary>Une ligne d'avant du fichier a la même entreprise, le même poste et le même jour : écartée.</summary>
    public const string EnDouble = "enDouble";

    /// <summary>Un doublon possible : à l'aperçu, il attend l'accord ; à l'import, il est écarté faute d'accord.</summary>
    public const string DoublonPossible = "doublonPossible";

    /// <summary>Son statut dit que la candidature n'est pas partie : non importée.</summary>
    public const string PasEnvoyee = "pasEnvoyee";

    /// <summary>La ligne est invalide : non importée.</summary>
    public const string Invalide = "invalide";
}

/// <summary>Les comptes d'un suivi.</summary>
/// <param name="Lignes">Les lignes du tableau.</param>
/// <param name="AImporter">À l'aperçu, les lignes qui s'importeront.</param>
/// <param name="Importees">À l'import, les lignes importées.</param>
/// <param name="DejaEnregistrees">Les lignes déjà enregistrées, écartées.</param>
/// <param name="EnDouble">Les lignes en double dans le fichier, écartées.</param>
/// <param name="DoublonsPossibles">Les doublons possibles : à l'aperçu, en attente de l'accord ; à l'import, écartés.</param>
/// <param name="PasEnvoyees">Les lignes pas envoyées, non importées.</param>
/// <param name="Invalides">Les lignes invalides.</param>
public sealed record ComptesDuSuivi(int Lignes, int AImporter, int Importees, int DejaEnregistrees, int EnDouble, int DoublonsPossibles, int PasEnvoyees, int Invalides);
