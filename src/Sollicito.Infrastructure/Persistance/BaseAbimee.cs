namespace Sollicito.Infrastructure.Persistance;

/// <summary>
/// La base existe, mais elle est abîmée, et le lancement échoue sur elle (#96, ADR-0024) : la fenêtre propose alors de
/// restaurer une copie. Jamais levée pour une base occupée, refusée ou saine. Sans chemin, ni l'erreur d'origine, que
/// l'hôte écrirait en entier dans le journal.
/// </summary>
public sealed class BaseAbimee : InvalidOperationException
{
    /// <summary>La base abîmée, sans le chemin de son fichier.</summary>
    public BaseAbimee()
        : base("La base de données est abîmée, et ne s'ouvre plus.")
    {
    }
}
