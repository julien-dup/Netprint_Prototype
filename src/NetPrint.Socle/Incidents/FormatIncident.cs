using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace NetPrint.Socle.Incidents;

// =====================================================================
// Les deux présentations d'un même incident :
//   - la fiche, en français, qui raconte (qui, où, ce qu'il a fait, l'erreur, ce que le module avait signalé) ;
//   - le JSON, complet (pile d'appels, actions horodatées), une ligne par incident dans le fichier .jsonl.
// « Pour Claude » = la fiche sans la pile + le JSON indenté, dans deux blocs prêts à coller.
// =====================================================================
public static class FormatIncident
{
    // Accents et guillemets lisibles tels quels (pas de é) : le fichier est aussi lu à l'œil
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions Indente = new(Compact) { WriteIndented = true };

    public static string Json(Incident i, bool indente = false) => JsonSerializer.Serialize(i, indente ? Indente : Compact);

    // Une ligne illisible (fichier tronqué par un arrêt brutal) est ignorée, pas bloquante
    public static Incident? LireJson(string ligne)
    {
        if (string.IsNullOrWhiteSpace(ligne)) return null;
        try
        {
            return JsonSerializer.Deserialize<Incident>(ligne, Compact);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string Fiche(Incident i, bool avecPile = true)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{i.Numero} · {i.Le:dd/MM/yyyy HH:mm:ss} · {i.Machine} · {i.Version}");
        sb.AppendLine(Qui(i));
        if (i.Ecran.Length > 0 || i.Adresse.Length > 0)
            sb.AppendLine($"Écran : {Joindre(" · ", i.Ecran, i.Adresse)}");
        if (i.Actions.Count > 0)
        {
            sb.AppendLine("Ce qu'il a fait juste avant :");
            foreach (var a in i.Actions) sb.AppendLine($"  {a.Le:HH:mm:ss} {a.Texte}");
            sb.AppendLine($"  {i.Le:HH:mm:ss} ← plantage");
        }
        if (i.TypeErreur.Length > 0) sb.AppendLine($"Erreur : {i.TypeErreur} : {i.MessageErreur}");
        if (i.Lieu.Length > 0) sb.AppendLine($"Lieu : {i.Lieu}");
        if (i.Message.Length > 0 && i.Message != i.MessageErreur)
            sb.AppendLine($"Journal : {i.Message}" + (i.Categorie.Length > 0 ? $"  [{i.Categorie}]" : ""));
        if (i.Anomalies.Count > 0)
        {
            sb.AppendLine("Signalé avant par le module :");
            foreach (var a in i.Anomalies) sb.AppendLine($"  {a}");
        }
        if (i.Abrege) sb.AppendLine("(répétition en rafale : pile et actions non recopiées, voir le premier incident de la série)");
        if (avecPile && i.Pile.Length > 0)
        {
            sb.AppendLine("Pile d'appels :");
            sb.AppendLine(i.Pile);
        }
        return sb.ToString();
    }

    public static string PourClaude(Incident i, int occurrences = 1)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Incident NetPrint {i.Numero}"
                      + (occurrences > 1 ? $" (même erreur au même endroit : {occurrences} fois sur la période)" : ""));
        sb.AppendLine("```text");
        sb.Append(Fiche(i, avecPile: false));
        sb.AppendLine("```");
        sb.AppendLine("```json");
        sb.AppendLine(Json(i, indente: true));
        sb.AppendLine("```");
        return sb.ToString();
    }

    // Ligne courte du fichier lisible pour une répétition rapprochée de la même erreur
    public static string LigneRepetition(Incident i, string premier) =>
        $"{i.Le:HH:mm:ss} {i.Numero} : même erreur que {premier} · {Qui(i)}";

    private static string Qui(Incident i) =>
        Joindre(" · ",
            i.Origine,
            i.Societe > 0 ? $"société {i.Societe}" + (i.NomSociete.Length > 0 ? $" ({i.NomSociete})" : "") : "société inconnue",
            i.Utilisateur.Length > 0 ? $"utilisateur {i.Utilisateur}" : "utilisateur inconnu",
            i.Module.Length > 0 ? $"module {i.Module}" : "");

    private static string Joindre(string separateur, params string[] morceaux) =>
        string.Join(separateur, morceaux.Where(m => !string.IsNullOrEmpty(m)));
}
