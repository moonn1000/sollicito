using System.Globalization;
using System.Text;

namespace Sollicito.Application.Candidatures;

/// <summary>Une colonne lue du suivi de career-ops (#64, ADR-0022 ; <c>docs/import-career-ops.md</c>).</summary>
public enum ColonneDuSuivi
{
    /// <summary><c>Date</c> : la date de la ligne, qui devient la date d'envoi.</summary>
    Date,

    /// <summary><c>Company</c> ou <c>Entreprise</c>.</summary>
    Entreprise,

    /// <summary><c>Role</c> ou <c>Rôle</c>.</summary>
    Poste,

    /// <summary><c>Status</c> ou <c>Statut</c>.</summary>
    Statut,
}

/// <summary>
/// Le tableau lu d'un suivi de career-ops : ses lignes, et le nom de chaque colonne lue dans la forme que son en-tête
/// emploie, tel que le code l'écrit (jamais la cellule de l'en-tête).
/// </summary>
/// <param name="Lignes">Les lignes du tableau, dans l'ordre du fichier.</param>
/// <param name="NomsDesColonnes">Le nom de chaque colonne lue, anglais ou français, selon l'en-tête.</param>
public sealed record SuiviCareerOps(IReadOnlyList<LigneDuSuivi> Lignes, IReadOnlyDictionary<ColonneDuSuivi, string> NomsDesColonnes);

/// <summary>
/// Une ligne du tableau : son numéro, celui d'un éditeur de texte (la première ligne du fichier est la ligne 1), et ses
/// quatre cellules lues, sans leurs blancs de bord, <c>—</c> et <c>-</c> rendus vides. Rien si elle n'a pas autant de
/// cellules que l'en-tête : elle est alors invalide.
/// </summary>
public sealed record LigneDuSuivi(int Numero, IReadOnlyDictionary<ColonneDuSuivi, string>? Cellules);

/// <summary>Pourquoi un suivi est refusé en entier : un mot fixé par le code, que le journal peut écrire (ADR-0022).</summary>
public enum SorteDeRefusDuSuivi
{
    /// <summary>Le fichier est vide.</summary>
    Vide,

    /// <summary>Le fichier dépasse 4 Mo.</summary>
    Taille,

    /// <summary>Le fichier n'est pas en UTF-8.</summary>
    Encodage,

    /// <summary>Aucun tableau dont l'en-tête nomme les quatre colonnes.</summary>
    AucunTableau,

    /// <summary>Une colonne lue apparaît deux fois dans l'en-tête.</summary>
    ColonneRepetee,

    /// <summary>La ligne qui suit l'en-tête n'est pas une séparation.</summary>
    Separation,

    /// <summary>Une ligne qui porte <c>|</c> suit la fin du tableau.</summary>
    TableauCoupe,

    /// <summary>Plus de 5 000 lignes dans le tableau.</summary>
    Lignes,

    /// <summary>Aucune ligne sous la séparation.</summary>
    AucuneLigne,
}

/// <summary>Ce que rend la lecture d'un suivi : le tableau lu, ou son refus.</summary>
public abstract record LectureDuSuivi
{
    private LectureDuSuivi()
    {
    }

    /// <summary>Le tableau est lu.</summary>
    public sealed record Lu(SuiviCareerOps Suivi) : LectureDuSuivi;

    /// <summary>Le fichier est refusé en entier : sa sorte, et le message pour l'utilisateur, qui ne cite jamais une cellule.</summary>
    public sealed record Refuse(SorteDeRefusDuSuivi Sorte, string Message) : LectureDuSuivi;
}

/// <summary>
/// La lecture du suivi de career-ops, <c>data/applications.md</c> (#64, ADR-0022 ; <c>docs/import-career-ops.md</c>), sans
/// aucune entrée-sortie : des octets reçus, le tableau et ses lignes numérotées, ou le refus du fichier entier. Rien n'y
/// est interprété : ni gras, ni lien, ni HTML ; une cellule reste le texte qu'elle porte.
/// <list type="bullet">
/// <item>L'encodage est celui de l'import CSV : UTF-8 décodé strictement, BOM facultatif, octet nul et BOM UTF-16
/// refusés ; les fins de ligne sont CRLF, LF ou CR.</item>
/// <item>Le tableau lu est le premier dont l'en-tête nomme les quatre colonnes, chacune sous sa forme anglaise ou
/// française, après normalisation NFC, casse et blancs de bord libres. Le texte qui le précède n'est pas lu.</item>
/// <item>La ligne qui suit l'en-tête le sépare des lignes : autant de cellules que lui, chacune faite de tirets, avec
/// deux-points facultatifs aux bords.</item>
/// <item>Une ligne du tableau commence par <c>|</c>, blancs de tête permis ; la barre finale est facultative. Le tableau
/// finit à la première ligne qui ne commence pas par <c>|</c> ; toute ligne qui porte encore un <c>|</c> après lui refuse
/// le fichier.</item>
/// <item>Les bornes : 4 Mo, et 5 000 lignes sous la séparation.</item>
/// </list>
/// </summary>
public static class LectureDUnSuiviCareerOps
{
    /// <summary>La taille maximale d'un fichier, en octets : 4 Mo (4 194 304 octets).</summary>
    public const int TailleMaximale = 4 * 1024 * 1024;

    /// <summary>Le nombre maximal de lignes du tableau, sous la séparation.</summary>
    public const int LignesMaximales = 5_000;

    /// <summary>Le message d'un fichier vide.</summary>
    public const string MessageVide = "Le fichier est vide.";

    /// <summary>Le message d'un fichier trop gros.</summary>
    public const string MessageTaille = "Le fichier dépasse 4 Mo.";

    /// <summary>Le message d'un fichier qui n'est pas en UTF-8.</summary>
    public const string MessageEncodage = "Le fichier n'est pas en UTF-8.";

    /// <summary>Le message d'un fichier sans tableau reconnu.</summary>
    public const string MessageAucunTableau =
        "Le fichier ne contient aucun tableau dont l'en-tête nomme les colonnes Date, Company, Role et Status, ou Date, Entreprise, Rôle et Statut.";

    /// <summary>Le message d'un en-tête sans séparation sous lui.</summary>
    public const string MessageSeparation = "La ligne qui suit l'en-tête doit séparer l'en-tête des lignes, comme |---|---|.";

    /// <summary>Le message d'un tableau de trop de lignes.</summary>
    public const string MessageLignes = "Le tableau dépasse 5 000 lignes.";

    /// <summary>Le message d'un tableau sans ligne.</summary>
    public const string MessageAucuneLigne = "Le tableau n'a aucune ligne.";

    /// <summary>Le message d'une colonne lue répétée dans l'en-tête, sous le nom de sa première forme.</summary>
    public static string MessageColonneRepetee(string nom) => Format($"La colonne {nom} apparaît deux fois dans l'en-tête.");

    /// <summary>Le message d'un tableau coupé : une ligne qui porte <c>|</c> suit sa fin, à ce numéro.</summary>
    public static string MessageTableauCoupe(int ligne) =>
        Format($"Le tableau est coupé à la ligne {ligne} : une ligne du tableau suit une ligne qui n'en fait pas partie.");

    /// <summary>
    /// Les noms que l'en-tête peut donner à chaque colonne, tels que le code les écrit : la forme anglaise de career-ops,
    /// puis la forme française. Ils se comparent après normalisation NFC, à la casse près.
    /// </summary>
    public static readonly IReadOnlyList<(string Nom, ColonneDuSuivi Colonne)> NomsReconnus =
    [
        ("Date", ColonneDuSuivi.Date),
        ("Company", ColonneDuSuivi.Entreprise),
        ("Entreprise", ColonneDuSuivi.Entreprise),
        ("Role", ColonneDuSuivi.Poste),
        ("Rôle", ColonneDuSuivi.Poste),
        ("Status", ColonneDuSuivi.Statut),
        ("Statut", ColonneDuSuivi.Statut),
    ];

    private static readonly UTF8Encoding Utf8Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // Les cellules que career-ops écrit pour une cellule vide : le tiret cadratin et le trait d'union seuls.
    private static readonly string[] CellulesVides = [((char)0x2014).ToString(), "-"];

    /// <summary>Lit les octets d'un fichier.</summary>
    public static LectureDuSuivi Lire(ReadOnlySpan<byte> contenu)
    {
        if (contenu.Length == 0)
        {
            return new LectureDuSuivi.Refuse(SorteDeRefusDuSuivi.Vide, MessageVide);
        }

        if (contenu.Length > TailleMaximale)
        {
            return new LectureDuSuivi.Refuse(SorteDeRefusDuSuivi.Taille, MessageTaille);
        }

        // Un octet nul n'est dans aucun texte d'un suivi : c'est la marque d'un fichier UTF-16 ou UTF-32 sans BOM, dont les
        // octets passeraient sinon pour de l'UTF-8 valide.
        if (contenu.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || contenu.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) || contenu.Contains((byte)0x00))
        {
            return new LectureDuSuivi.Refuse(SorteDeRefusDuSuivi.Encodage, MessageEncodage);
        }

        if (contenu.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            contenu = contenu[3..];
        }

        string texte;
        try
        {
            texte = Utf8Strict.GetString(contenu);
        }
        catch (DecoderFallbackException)
        {
            return new LectureDuSuivi.Refuse(SorteDeRefusDuSuivi.Encodage, MessageEncodage);
        }

        if (texte.Length == 0)
        {
            return new LectureDuSuivi.Refuse(SorteDeRefusDuSuivi.Vide, MessageVide);
        }

        var lignes = Decouper(texte);

        // L'en-tête : la première ligne de tableau qui nomme les quatre colonnes.
        var rangDeLEnTete = -1;
        Dictionary<ColonneDuSuivi, (int Rang, string Nom)>? colonnes = null;
        var cellulesDeLEnTete = 0;
        for (var rang = 0; rang < lignes.Count; rang++)
        {
            if (CellulesDe(lignes[rang]) is not { } cellules)
            {
                continue;
            }

            var lues = new Dictionary<ColonneDuSuivi, (int Rang, string Nom)>();
            string? repetee = null;
            for (var i = 0; i < cellules.Count; i++)
            {
                if (ColonneNommee(cellules[i]) is not { } nommee)
                {
                    continue;
                }

                if (!lues.TryAdd(nommee.Colonne, (i, nommee.Nom)))
                {
                    repetee ??= lues[nommee.Colonne].Nom;
                }
            }

            if (lues.Count < 4)
            {
                continue;
            }

            if (repetee is not null)
            {
                return new LectureDuSuivi.Refuse(SorteDeRefusDuSuivi.ColonneRepetee, MessageColonneRepetee(repetee));
            }

            rangDeLEnTete = rang;
            colonnes = lues;
            cellulesDeLEnTete = cellules.Count;
            break;
        }

        if (colonnes is null)
        {
            return new LectureDuSuivi.Refuse(SorteDeRefusDuSuivi.AucunTableau, MessageAucunTableau);
        }

        if (rangDeLEnTete + 1 >= lignes.Count || !EstUneSeparation(lignes[rangDeLEnTete + 1], cellulesDeLEnTete))
        {
            return new LectureDuSuivi.Refuse(SorteDeRefusDuSuivi.Separation, MessageSeparation);
        }

        var duTableau = new List<LigneDuSuivi>();
        var suite = rangDeLEnTete + 2;
        for (; suite < lignes.Count; suite++)
        {
            if (CellulesDe(lignes[suite]) is not { } cellules)
            {
                break;
            }

            if (duTableau.Count == LignesMaximales)
            {
                return new LectureDuSuivi.Refuse(SorteDeRefusDuSuivi.Lignes, MessageLignes);
            }

            var numero = suite + 1;
            if (cellules.Count != cellulesDeLEnTete)
            {
                duTableau.Add(new LigneDuSuivi(numero, null));
                continue;
            }

            var parColonne = new Dictionary<ColonneDuSuivi, string>(4);
            foreach (var (colonne, (rang, _)) in colonnes)
            {
                var cellule = cellules[rang];
                parColonne[colonne] = CellulesVides.Contains(cellule, StringComparer.Ordinal) ? "" : cellule;
            }

            duTableau.Add(new LigneDuSuivi(numero, parColonne));
        }

        // Après la fin du tableau, une ligne qui porte encore un | : une ligne du tableau a perdu sa barre de tête, et la
        // suite ne disparaît pas en silence.
        for (; suite < lignes.Count; suite++)
        {
            if (lignes[suite].Contains('|', StringComparison.Ordinal))
            {
                return new LectureDuSuivi.Refuse(SorteDeRefusDuSuivi.TableauCoupe, MessageTableauCoupe(suite + 1));
            }
        }

        if (duTableau.Count == 0)
        {
            return new LectureDuSuivi.Refuse(SorteDeRefusDuSuivi.AucuneLigne, MessageAucuneLigne);
        }

        return new LectureDuSuivi.Lu(new SuiviCareerOps(duTableau, colonnes.ToDictionary(paire => paire.Key, paire => paire.Value.Nom)));
    }

    // Les lignes du texte, sans leurs fins : CRLF, LF ou CR seul ; la dernière fin de ligne ne fait pas de ligne de plus.
    private static List<string> Decouper(string texte)
    {
        var lignes = new List<string>();
        var debut = 0;
        var i = 0;
        while (i < texte.Length)
        {
            if (texte[i] is '\r' or '\n')
            {
                lignes.Add(texte[debut..i]);
                i += texte[i] == '\r' && i + 1 < texte.Length && texte[i + 1] == '\n' ? 2 : 1;
                debut = i;
                continue;
            }

            i++;
        }

        if (debut < texte.Length)
        {
            lignes.Add(texte[debut..]);
        }

        return lignes;
    }

    // Les cellules d'une ligne de tableau, sans leurs blancs de bord, ou rien si la ligne ne commence pas par | (blancs
    // de tête permis). La barre finale est facultative.
    private static List<string>? CellulesDe(string ligne)
    {
        var debut = ligne.TrimStart();
        if (!debut.StartsWith('|'))
        {
            return null;
        }

        var corps = debut[1..].TrimEnd();
        if (corps.EndsWith('|'))
        {
            corps = corps[..^1];
        }

        return [.. corps.Split('|').Select(cellule => cellule.Trim())];
    }

    // La colonne qu'une cellule de l'en-tête nomme, et son nom tel que le code l'écrit ; rien pour une autre colonne. Une
    // cellule que la normalisation refuse, comme un non-caractère (U+FFFE), valide en UTF-8, ne nomme aucune colonne.
    private static (ColonneDuSuivi Colonne, string Nom)? ColonneNommee(string cellule)
    {
        string nom;
        try
        {
            nom = cellule.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return null;
        }

        foreach (var (reconnu, colonne) in NomsReconnus)
        {
            if (string.Equals(reconnu, nom, StringComparison.OrdinalIgnoreCase))
            {
                return (colonne, reconnu);
            }
        }

        return null;
    }

    // Vrai pour une séparation d'autant de cellules que l'en-tête, chacune faite de tirets, deux-points permis aux bords.
    private static bool EstUneSeparation(string ligne, int cellulesDeLEnTete)
    {
        if (CellulesDe(ligne) is not { } cellules || cellules.Count != cellulesDeLEnTete)
        {
            return false;
        }

        foreach (var cellule in cellules)
        {
            var tirets = cellule;
            if (tirets.StartsWith(':'))
            {
                tirets = tirets[1..];
            }

            if (tirets.EndsWith(':'))
            {
                tirets = tirets[..^1];
            }

            if (tirets.Length == 0 || tirets.Any(caractere => caractere != '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static string Format(FormattableString message) => message.ToString(CultureInfo.InvariantCulture);
}
