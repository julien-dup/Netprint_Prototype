using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Societes;

// Sociétés (AA0007)
public interface ISocietes
{
    // Nom réduit de la société (AA0007.SRS) ; null si la société n'existe pas
    Task<string?> LireNomAsync(int societe, CancellationToken ct = default);

    // Toutes les sociétés (AA0007 : n° et nom réduit), par n° ; choix de la société à la connexion Microsoft Entra ID
    Task<IReadOnlyList<(int Societe, string Nom)>> ListerAsync(CancellationToken ct = default);

    // Identité de la société émettrice des documents (en-tête, mentions légales, logo de l'enseigne) ; null si absente.
    // typeLogo : logo propre au document (« Arc » : LogoArc<soc>… des éditions WinDev), sinon le logo général.
    Task<IdentiteSociete?> LireIdentiteAsync(int societe, string enseigne = "", string typeLogo = "", CancellationToken ct = default);
}

// Société émettrice (AA0007). Le logo vient du dossier Logos de l'application (src/NetPrint.Web/Logos, ou celui de la
// clé Documents:Logos) : voir Logos/LISEZMOI.md. Les logos des éditions IBM i sont des
// objets *OVL, inutilisables hors du 5250 ; on reprend les fichiers des éditions WinDev (répertoire de NetPrint sur les
// postes), sous leurs noms : voir SocietesDb2.NomsLogo.
public sealed record IdentiteSociete(
    int Societe, string RaisonSociale, string FormeJuridique, string Rue1, string Rue2, string CodePostal, string Ville,
    string Telephone, string Email, string SiteWeb, string Siren, string Siret, string Ape, string Capital, byte[]? Logo)
{
    // Pied des éditions : raison sociale et mentions légales, sauf si le papier à en-tête (logo) imprime déjà un pied
    public string PiedDeDocument => Socle.Documents.PapierEnTete.De(Logo) is { AvecPied: true }
        ? "" : $"{RaisonSociale} · {MentionsLegales}".Trim(' ', '·');

    // « SAS au capital de 160 000 € · SIRET 000000002 00024 · APE 222C »
    public string MentionsLegales => string.Join(" · ", new[]
    {
        (FormeJuridique + (Capital == "" ? "" : $" au capital de {CapitalFormate} €")).Trim(),
        Siren == "" ? "" : Siret == "" ? $"SIREN {Siren}" : $"SIRET {Siren} {Siret}",
        Ape == "" ? "" : $"APE {Ape}",
    }.Where(x => x != ""));

    private string CapitalFormate => decimal.TryParse(Capital.Replace(',', '.'), System.Globalization.NumberStyles.Number,
        System.Globalization.CultureInfo.InvariantCulture, out var c)
        ? c.ToString("#,##0.##", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) : Capital;
}

internal sealed class SocietesDb2(IConfiguration config, IHostEnvironment env) : ISocietes
{
    public async Task<string?> LireNomAsync(int societe, CancellationToken ct = default)
    {
        // Mode démo sans IBM i configuré : nom fictif
        if (ModeDemo.Actif(config, env) && string.IsNullOrWhiteSpace(config.GetConnectionString(BaseDb2.NomChaine)))
            return $"SOCIÉTÉ {societe} (démo)";

        var bib = BaseDb2.Bibliotheque(config);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT SRS FROM {bib}.AA0007 WHERE RSOC = ?";
        cmd.Parameters.Valeur(societe);
        var res = await cmd.ExecuteScalarAsync(ct);
        return res is null ? null : res is DBNull ? "" : Convert.ToString(res)!.Trim();
    }

    public async Task<IReadOnlyList<(int Societe, string Nom)>> ListerAsync(CancellationToken ct = default)
    {
        // Mode démo sans IBM i configuré : aucune société connue (la connexion Entra n'y est pas utilisée)
        if (ModeDemo.Actif(config, env) && string.IsNullOrWhiteSpace(config.GetConnectionString(BaseDb2.NomChaine)))
            return [];

        var bib = BaseDb2.Bibliotheque(config);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT RSOC, SRS FROM {bib}.AA0007 WHERE RSOC > 0 ORDER BY RSOC";
        var liste = new List<(int, string)>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            liste.Add((Convert.ToInt32(rd.GetValue(0)), rd.IsDBNull(1) ? "" : Convert.ToString(rd.GetValue(1))!.Trim()));
        return liste;
    }

    public async Task<IdentiteSociete?> LireIdentiteAsync(int societe, string enseigne = "", string typeLogo = "", CancellationToken ct = default)
    {
        if (ModeDemo.Actif(config, env) && string.IsNullOrWhiteSpace(config.GetConnectionString(BaseDb2.NomChaine)))
            return new IdentiteSociete(societe, $"SOCIÉTÉ {societe} (démo)", "SAS", "1 rue de l'Exemple", "", "75000", "PARIS",
                "01 00 00 00 00", "", "", "", "", "", "", Logo(societe, enseigne, typeLogo));

        var bib = BaseDb2.Bibliotheque(config);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"""
            SELECT SRS, SFJ, SRUE1, SRUE2, SPOST, SVILLE, STEL, SEMAIL, SADWEB, SIREN, SIRET, SAPE, SCAPIT
            FROM {bib}.AA0007 WHERE RSOC = ?
            """;
        cmd.Parameters.Valeur(societe);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        string T(int i) => rd.IsDBNull(i) ? "" : Convert.ToString(rd.GetValue(i))!.Trim();
        return new IdentiteSociete(societe, T(0), T(1), T(2), T(3), T(4), T(5), T(6), T(7), T(8), T(9), T(10), T(11), T(12),
            Logo(societe, enseigne, typeLogo));
    }

    private byte[]? Logo(int societe, string enseigne, string typeLogo)
    {
        // Dossier Logos de l'application (à côté de NetPrint.Web), sauf autre dossier configuré (Documents:Logos)
        var dossier = config["Documents:Logos"] is { Length: > 0 } configure ? configure : Path.Combine(env.ContentRootPath, "Logos");
        if (!Directory.Exists(dossier)) return null;
        foreach (var nom in LogosSociete.Noms(societe, enseigne, typeLogo))
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".bmp" })
                if (Path.Combine(dossier, nom + ext) is var chemin && File.Exists(chemin)) return LireLogo(chemin);
        return null;
    }

    // Logos gardés en mémoire tant que le fichier ne change pas (l'aperçu d'ARC est régénéré à chaque modification)
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Date, byte[] Contenu)> Logos = new();

    private static byte[] LireLogo(string chemin)
    {
        var date = File.GetLastWriteTimeUtc(chemin);
        if (Logos.TryGetValue(chemin, out var l) && l.Date == date) return l.Contenu;
        var contenu = File.ReadAllBytes(chemin);
        Logos[chemin] = (date, contenu);
        return contenu;
    }
}

public static class LogosSociete
{
    // Noms cherchés, du plus précis au plus général, d'abord ceux sans ambiguïté (<soc>-<enseigne>, <soc>), puis ceux des
    // éditions WinDev, la société sur 4 chiffres (Logo0008 : David, 20/11, pour ne pas confondre société et enseigne) :
    // Logo<type><ssss><enseigne>, Logo<ssss><enseigne>, Logo<type><ssss>, Logo<ssss> ; puis les anciens noms sans zéros
    // (VisuArc : Logo<type><soc><n°>…, ambigus : Logo12 = société 12, ou société 1 enseigne 2), enfin Logo<type>.
    public static IEnumerable<string> Noms(int societe, string enseigne, string typeLogo = "")
    {
        var e = enseigne.Trim();
        var t = typeLogo.Trim();
        if (e != "") yield return $"{societe}-{e}";
        yield return $"{societe}";
        var s4 = societe.ToString("0000");
        if (e != "" && t != "") yield return $"Logo{t}{s4}{e}";
        if (e != "") yield return $"Logo{s4}{e}";
        if (t != "") yield return $"Logo{t}{s4}";
        yield return $"Logo{s4}";
        if (e != "" && t != "") yield return $"Logo{t}{societe}{e}";
        if (e != "") yield return $"Logo{societe}{e}";
        if (t != "") yield return $"Logo{t}{societe}";
        yield return $"Logo{societe}";
        if (t != "") yield return $"Logo{t}";
    }
}
