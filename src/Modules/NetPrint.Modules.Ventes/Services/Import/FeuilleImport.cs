using System.Globalization;
using System.Text;
using ExcelDataReader;
using NetPrint.Socle;

namespace NetPrint.Modules.Ventes.Services.Import;

// =====================================================================
// Première feuille du fichier du client, cellule par cellule (lignes et colonnes numérotées à partir de 1, comme Excel
// et comme les modèles du WinDev). Valeurs : texte, nombre (double), date (DateTime), booléen ou null.
// =====================================================================
internal sealed class FeuilleImport(IReadOnlyList<object?[]> lignes)
{
    // Garde-fou de la charte (10 000 lignes) : une commande ne dépasse de toute façon pas 999 lignes
    public const int LignesMaximum = 10_000;

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public int NombreLignes => lignes.Count;
    public int NombreColonnes { get; } = lignes.Count == 0 ? 0 : lignes.Max(l => l.Length);

    public object? Valeur(int ligne, int colonne) =>
        ligne >= 1 && ligne <= lignes.Count && colonne >= 1 && colonne <= lignes[ligne - 1].Length ? lignes[ligne - 1][colonne - 1] : null;

    public string Texte(int ligne, int colonne) => colonne <= 0 ? "" : Afficher(Valeur(ligne, colonne)).Trim();

    public bool Vide(int ligne, int colonne) => Texte(ligne, colonne) == "";

    // Nombre : cellule numérique, ou texte « 1 200,50 » / « 1200.50 » ; null si vide ; échec si illisible
    public bool Nombre(int ligne, int colonne, out decimal? nombre)
    {
        nombre = null;
        switch (Valeur(ligne, colonne))
        {
            case null: return true;
            case double d: nombre = (decimal)d; return true;
            case int i: nombre = i; return true;
            case decimal m: nombre = m; return true;
            case bool: return false;
            case DateTime: return false;
        }
        var t = Texte(ligne, colonne).Replace(" ", "").Replace("\u00A0", "").Replace("\u202F", "").Replace(',', '.');
        if (t == "") return true;
        if (!decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var v)) return false;
        nombre = v;
        return true;
    }

    // Date : cellule date, n° de série Excel, nombre AAAAMMJJ, ou texte JJ/MM/AAAA, JJ/MM/AA, AAAA-MM-JJ, AAAAMMJJ
    public bool Date(int ligne, int colonne, out DateOnly? date)
    {
        date = null;
        var v = Valeur(ligne, colonne);
        switch (v)
        {
            case null: return true;
            case DateTime dt: date = DateOnly.FromDateTime(dt); return true;
            case double d when d == Math.Floor(d):
                if (d is >= 19000101 and <= 29991231) return AAAAMMJJ(((long)d).ToString(CultureInfo.InvariantCulture), out date);
                if (d is >= 1 and <= 2958465) { date = DateOnly.FromDateTime(DateTime.FromOADate(d)); return true; }
                return false;
        }
        var t = Texte(ligne, colonne);
        if (t == "") return true;
        if (t.Length == 8 && t.All(char.IsAsciiDigit)) return AAAAMMJJ(t, out date);
        string[] formats = ["dd/MM/yyyy", "d/M/yyyy", "dd/MM/yy", "d/M/yy", "yyyy-MM-dd", "dd.MM.yyyy", "dd-MM-yyyy"];
        // Une date texte peut être suivie d'une heure (« 15/11/2026 00:00:00 »)
        var jour = t.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        if (DateOnly.TryParseExact(jour, formats, Fr, DateTimeStyles.None, out var d2)) { date = d2; return true; }
        return false;
    }

    private static bool AAAAMMJJ(string t, out DateOnly? date)
    {
        date = DateOnly.TryParseExact(t, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        return date is not null;
    }

    // Texte affiché d'une cellule (aperçu, codes et désignations)
    public static string Afficher(object? v) => v switch
    {
        null => "",
        string s => s,
        double d => d.ToString("0.##########", CultureInfo.InvariantCulture),
        DateTime dt => dt.TimeOfDay == TimeSpan.Zero ? dt.ToString("dd/MM/yyyy", Fr) : dt.ToString("dd/MM/yyyy HH:mm", Fr),
        bool b => b ? "VRAI" : "FAUX",
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    // Lettre de colonne Excel (1 = A, 27 = AA)
    public static string Lettre(int colonne)
    {
        if (colonne <= 0) return "";
        var s = "";
        for (var n = colonne; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
        return s;
    }

    // N° de colonne d'une lettre (« AA » = 27) ou d'un nombre (« 27 ») ; 0 si vide ou invalide
    public static int Colonne(string? saisie)
    {
        var t = (saisie ?? "").Trim().ToUpperInvariant();
        if (t == "") return 0;
        if (int.TryParse(t, out var n)) return n is > 0 and <= 16384 ? n : 0;
        if (t.Length > 3 || !t.All(char.IsAsciiLetterUpper)) return 0;
        return t.Aggregate(0, (acc, c) => acc * 26 + (c - 'A' + 1));
    }

    // ------------------------------------------------------------------
    // Lecture de la première feuille d'un .xlsx / .xlsm / .xls (ExcelDataReader) ou d'un .csv (séparateur ; ou ,)
    // ------------------------------------------------------------------
    public static FeuilleImport Lire(string nom, byte[] contenu)
    {
        var extension = Path.GetExtension(nom).ToLowerInvariant();
        if (extension is not (".xlsx" or ".xlsm" or ".xls" or ".csv"))
            throw new RegleMetierException("Le fichier doit être un classeur Excel (.xlsx, .xls) ou un fichier .csv.");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);   // anciens .xls et .csv Windows-1252
        var lignes = new List<object?[]>();
        try
        {
            using var flux = new MemoryStream(contenu, writable: false);
            using var lecteur = extension == ".csv"
                ? ExcelReaderFactory.CreateCsvReader(flux, new ExcelReaderConfiguration
                {
                    FallbackEncoding = Encoding.GetEncoding(1252),
                    AutodetectSeparators = [';', ',', '\t'],
                })
                : ExcelReaderFactory.CreateReader(flux);
            while (lecteur.Read())
            {
                if (lignes.Count >= LignesMaximum)
                    throw new RegleMetierException($"Le fichier dépasse {LignesMaximum:N0} lignes : il ne peut pas être importé.");
                var valeurs = new object?[lecteur.FieldCount];
                for (var i = 0; i < valeurs.Length; i++) valeurs[i] = lecteur.GetValue(i);
                lignes.Add(valeurs);
            }
        }
        catch (RegleMetierException) { throw; }
        catch (Exception ex)
        {
            throw new RegleMetierException($"Le fichier ne peut pas être lu ({ex.Message}). Vérifiez qu'il s'agit bien d'un classeur Excel ; "
                + "un fichier protégé par mot de passe doit d'abord être enregistré sans protection.");
        }
        // Lignes vides de fin (mise en forme sans contenu)
        while (lignes.Count > 0 && lignes[^1].All(v => Afficher(v).Trim() == "")) lignes.RemoveAt(lignes.Count - 1);
        return new FeuilleImport(lignes);
    }
}
