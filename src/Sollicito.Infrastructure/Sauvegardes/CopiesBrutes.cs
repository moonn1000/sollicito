using Sollicito.Application.Sauvegardes;

namespace Sollicito.Infrastructure.Sauvegardes;

/// <summary>
/// Des fichiers copiés octet pour octet, sans SQLite (#28, ADR-0012) : la copie de travail d'une sauvegarde à restaurer,
/// et la copie brute d'une base abîmée, que <c>VACUUM INTO</c> ne sait plus copier. Un fichier qu'un autre programme
/// tient un instant se reprend quelques fois ; l'annulation se lit entre deux blocs.
/// </summary>
public static class CopiesBrutes
{
    private const int TailleDUnBloc = 1 << 16;

    /// <summary>
    /// Copie <paramref name="source"/> dans <paramref name="destination"/>, qui ne doit pas exister. La source se lit sans
    /// être jamais ouverte par SQLite : un journal resté à côté d'elle ne s'y rejoue pas, et elle n'est jamais écrite.
    /// </summary>
    public static async Task CopierLeFichierAsync(string source, string destination, CancellationToken annulation)
    {
        FileStream? lecture = null;
        await CopiesVerifiees.ReessayerAsync(
            () => lecture = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, TailleDUnBloc, FileOptions.Asynchronous | FileOptions.SequentialScan),
            annulation);
        await using (lecture!)
        {
            await using var ecriture = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, TailleDUnBloc, FileOptions.Asynchronous);
            await lecture!.CopyToAsync(ecriture, TailleDUnBloc, annulation);
            ecriture.Flush(flushToDisk: true);
        }
    }

    /// <summary>
    /// La copie brute d'une base : son fichier, et son journal WAL s'il en a un, copiés tels quels sous un nom provisoire,
    /// puis renommés. Le journal prend son nom le premier : la copie de la base ne paraît jamais sans le sien. À ne faire
    /// que connexions closes, porte de la base fermée. Une copie manquée retire ses fichiers provisoires.
    /// <paramref name="avantLeRenommage"/> voit les fichiers provisoires écrits.
    /// </summary>
    public static async Task EcrireUneCopieBruteAsync(string baseSource, string destination, CancellationToken annulation, Action? avantLeRenommage = null)
    {
        var dossier = Path.GetDirectoryName(destination)
            ?? throw new ArgumentException("Une copie se range dans un dossier.", nameof(destination));
        var journalSource = baseSource + "-wal";
        var provisoire = Path.Combine(dossier, NomsDesCopies.Provisoire(Path.GetFileName(destination)));
        var provisoireDuJournal = File.Exists(journalSource)
            ? Path.Combine(dossier, NomsDesCopies.Provisoire(Path.GetFileName(destination) + "-wal"))
            : null;
        try
        {
            await CopierLeFichierAsync(baseSource, provisoire, annulation);
            if (provisoireDuJournal is not null)
            {
                await CopierLeFichierAsync(journalSource, provisoireDuJournal, annulation);
            }

            avantLeRenommage?.Invoke();
            annulation.ThrowIfCancellationRequested();
            if (provisoireDuJournal is not null)
            {
                await CopiesVerifiees.ReessayerAsync(() => File.Move(provisoireDuJournal, destination + "-wal"), annulation);
            }

            await CopiesVerifiees.ReessayerAsync(() => File.Move(provisoire, destination), annulation);
        }
        finally
        {
            await EffacerSiPresentAsync(provisoire);
            if (provisoireDuJournal is not null)
            {
                await EffacerSiPresentAsync(provisoireDuJournal);
            }
        }
    }

    /// <summary>
    /// Vrai si la copie brute la plus récente de ce dossier garde déjà cette base, octet pour octet, journal WAL compris
    /// (#96) : des restaurations qui échouent l'une après l'autre, ou qu'un arrêt interrompt, n'empilent pas la même copie.
    /// Un journal vide vaut un journal absent. Dans le doute, une copie qui ne se lit pas par exemple, faux : la copie se
    /// refait. À ne lire que connexions closes, porte de la base fermée, juste avant le remplacement.
    /// </summary>
    public static async Task<bool> EstDejaGardeeAsync(string baseSource, string dossierDesCopies, CancellationToken annulation)
    {
        try
        {
            // L'instant, dans le nom, a une longueur fixe : le dernier nom est le plus récent.
            var derniere = Directory.EnumerateFiles(dossierDesCopies, NomsDesCopies.MotifDesCopiesBrutes).Max(StringComparer.Ordinal);
            return derniere is not null
                && await SontIdentiquesAsync(baseSource, derniere, annulation)
                && await SontIdentiquesAsync(baseSource + "-wal", derniere + "-wal", annulation);
        }
        catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task<bool> SontIdentiquesAsync(string fichier, string copie, CancellationToken annulation)
    {
        var taille = Taille(fichier);
        if (taille != Taille(copie))
        {
            return false;
        }

        if (taille == 0)
        {
            return true;
        }

        await using var premier = Lire(fichier);
        await using var second = Lire(copie);
        var (blocDuPremier, blocDuSecond) = (new byte[TailleDUnBloc], new byte[TailleDUnBloc]);
        int lus;
        do
        {
            lus = await premier.ReadAtLeastAsync(blocDuPremier, TailleDUnBloc, throwOnEndOfStream: false, annulation);
            var lusDuSecond = await second.ReadAtLeastAsync(blocDuSecond, TailleDUnBloc, throwOnEndOfStream: false, annulation);
            if (!blocDuPremier.AsSpan(0, lus).SequenceEqual(blocDuSecond.AsSpan(0, lusDuSecond)))
            {
                return false;
            }
        }
        while (lus == TailleDUnBloc);

        return true;

        static long Taille(string chemin) => File.Exists(chemin) ? new FileInfo(chemin).Length : 0;

        static FileStream Lire(string chemin) =>
            new(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0, FileOptions.Asynchronous | FileOptions.SequentialScan);
    }

    /// <summary>
    /// Pousse sur le disque ce que le système garde encore en mémoire d'un fichier : une copie d'avant doit survivre à une
    /// panne de courant pendant le remplacement qui la suit.
    /// </summary>
    public static Task ForcerSurLeDisqueAsync(string fichier, CancellationToken annulation) =>
        // Repris quelques fois : un antivirus examine souvent un fichier tout juste renommé.
        CopiesVerifiees.ReessayerAsync(
            () =>
            {
                using var flux = new FileStream(fichier, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                flux.Flush(flushToDisk: true);
            },
            annulation);

    private static async Task EffacerSiPresentAsync(string fichier)
    {
        try
        {
            await CopiesVerifiees.ReessayerAsync(() => File.Delete(fichier));
        }
        catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException)
        {
            // Laissé : le lancement suivant retire les fichiers provisoires d'une copie d'avant.
        }
    }
}
