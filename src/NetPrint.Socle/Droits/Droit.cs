using System.Text.RegularExpressions;

namespace NetPrint.Socle.Droits;

// Un droit déclaré par un module : code stable (« commandes.forcer-encours »), libellé affiché, groupe de regroupement,
// et sa traduction vers l'ancienne source (PRT000P1, USERS_TAB) tant que le modèle ancien est en place.
// SensiblePortee : le droit n'a de sens que pour les données de la portée de l'utilisateur.
public sealed record Droit(string Code, string Libelle, string Groupe, TraductionAncienne Ancien, bool SensiblePortee = false)
{
    // Forme « module.action » : minuscules, chiffres, points et tirets, au moins un point
    private static readonly Regex FormeCode = new(@"^[a-z0-9-]+(\.[a-z0-9-]+)+\z", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public string Code { get; } = Code is not null && FormeCode.IsMatch(Code)
        ? Code
        : throw new ArgumentException($"Code de droit mal formé : « {Code} » (attendu : module.action, en minuscules, chiffres, points et tirets).", nameof(Code));
}
