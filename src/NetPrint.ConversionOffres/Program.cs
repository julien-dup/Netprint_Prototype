// =====================================================================
// NetPrint.ConversionOffres : offres de prix RTF (application WinDev Offre) → DOCX, lot O0 (docs/analyse-offre.md)
//
//   * modèles  : CANOFFRE (canevas par chapitre, RTF)             → OFR210 (un .docx par chapitre)
//   * offres   : OFFRE (entête, corps, prix, pied, 4 RTF)         → OFR200 (un .docx, chapitres repérés par des signets)
//   * textes   : OFRTXT (textes types communs, toutes sociétés)  → OFR220 (OTPROF à blanc)
//   * dossier  : <poste>\…\TexteType\Offre\*.rtf (textes du poste) → OFR220 (OTPROF = profil de l'utilisateur du poste)
//
// La conversion est faite par Word (COM), sur un poste Windows où Word est installé : c'est lui qui lit le mieux le RTF
// produit par le contrôle RichEdit d'Offre.exe. Les tables RTF d'origine ne sont pas modifiées. Relancer la conversion
// remplace ce qu'elle avait écrit (même clé), elle ne touche pas aux offres générées ou déposées depuis l'application.
//
// Paramètres (user secrets, variables d'environnement ou ligne de commande) :
//   ConnectionStrings:Db2          chaîne ODBC IBM i (déjà dans les user secrets de NetPrint.Reprise / GestionOutils)
//   --societe=8                    société (obligatoire sauf --quoi=textes ou --dossier)
//   --quoi=modeles,offres,textes   (facultatif) ce qu'il faut convertir ; par défaut les trois
//   --devis=15417                  (facultatif) seulement les offres de ce devis
//   --dossier="C:\…\TexteType\Offre" --profil=DUPONT   textes types d'un poste, rattachés au profil de son utilisateur
//   --bibliotheque=NP11F           (facultatif) bibliothèque des données, sinon Db2:Bibliotheque, sinon NP11F
//   --sortie=C:\SAAS\_claude\offres-docx   (facultatif) dossier où sont aussi enregistrés les .docx (contrôle visuel)
//   --essai=1                      (facultatif) conversion et fichiers seulement, rien n'est écrit dans Db2
//   --oui=1                        (facultatif) pas de demande de confirmation
// =====================================================================
using System.Data;
using System.Data.Odbc;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
var ansi = Encoding.GetEncoding(1252);     // le RTF d'Offre.exe est en ANSI (\ansicpg1252)
var ebcdic = Encoding.GetEncoding(20297);  // EBCDIC France (CCSID 297), si un CLOB arrive en binaire

var config = new ConfigurationBuilder()
    .AddUserSecrets(Assembly.GetExecutingAssembly(), optional: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args)
    .Build();

var csDb2 = config.GetConnectionString("Db2");
if (string.IsNullOrWhiteSpace(csDb2))
{
    Console.Error.WriteLine("Chaîne manquante : ConnectionStrings:Db2 (user secrets ou --ConnectionStrings:Db2=...).");
    return 1;
}
var bib = (config["bibliotheque"] ?? config["Db2:Bibliotheque"] ?? "NP11F").Trim().ToUpperInvariant();
if (!Regex.IsMatch(bib, "^[A-Z][A-Z0-9_]{0,9}$")) { Console.Error.WriteLine($"Bibliothèque invalide : {bib}"); return 1; }
var dossierPoste = config["dossier"];
var profilPoste = (config["profil"] ?? "").Trim().ToUpperInvariant();
var quoi = (config["quoi"] ?? (dossierPoste is null ? "modeles,offres,textes" : ""))
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(q => q.ToLowerInvariant()).ToHashSet();
var societe = int.TryParse(config["societe"], out var s) ? s : 0;
var devisSeul = int.TryParse(config["devis"], out var d) ? d : 0;
var essai = config["essai"] is { } e && e != "0";
var sortie = config["sortie"] ?? Path.Combine(Environment.CurrentDirectory, "offres-docx");
if ((quoi.Contains("modeles") || quoi.Contains("offres")) && societe == 0)
{
    Console.Error.WriteLine("Indiquez la société : --societe=8");
    return 1;
}
if (dossierPoste is not null && (profilPoste == "" || profilPoste.Length > 10 || !Directory.Exists(dossierPoste)))
{
    Console.Error.WriteLine("--dossier doit exister et --profil (10 caractères au plus) doit être renseigné.");
    return 1;
}

Console.WriteLine($"Bibliothèque : {bib}   Société : {(societe == 0 ? "-" : societe)}   À convertir : "
    + string.Join(", ", quoi.Concat(dossierPoste is null ? [] : [$"dossier {dossierPoste} → profil {profilPoste}"])));
Console.WriteLine(essai ? $"ESSAI : rien n'est écrit dans Db2 ; fichiers .docx dans {sortie}"
                        : $"Les tables OFR200 / OFR210 / OFR220 vont être alimentées ; copie des .docx dans {sortie}");
if (!essai && config["oui"] is null)
{
    Console.Write("Tapez OUI pour continuer : ");
    if (!string.Equals(Console.ReadLine()?.Trim(), "OUI", StringComparison.OrdinalIgnoreCase)) { Console.WriteLine("Abandon."); return 0; }
}

const string Profil = "CONVERSION";
var chrono = Stopwatch.StartNew();
int nbModeles = 0, nbOffres = 0, nbTextes = 0, nbErreurs = 0;

using var word = new Word();
using var cnx = new OdbcConnection(csDb2);
cnx.Open();

// ---------- Modèles : CANOFFRE → OFR210 ----------
if (quoi.Contains("modeles"))
{
    var dossier = Directory.CreateDirectory(Path.Combine(sortie, $"modeles-{societe}")).FullName;
    var lignes = Lire($"""
        SELECT RTYPPDT, RCAT, RSCAT, CHAPITRE, CLANG, PRESCORPS, PRESPRIX, TEXTE FROM {bib}.CANOFFRE WHERE RSOC = ?
        ORDER BY RTYPPDT, RCAT, RSCAT, CHAPITRE, CLANG
        """, societe);
    var vus = new HashSet<string>();
    foreach (var l in lignes)
    {
        var (type, cat, scat, chap, lang) = (Txt(l[0]), Txt(l[1]), Txt(l[2]), Txt(l[3]), Txt(l[4]));
        var pres = chap == "C" ? Txt(l[5]) : chap == "P" ? Txt(l[6]) : "";
        var nom = $"{Nom(type)}-{Nom(cat)}-{Nom(scat)}-{chap}-{Langue(lang)}{(pres == "" ? "" : "-" + pres)}";
        if (!vus.Add($"{type}|{cat}|{scat}|{chap}|{lang}"))
            Console.WriteLine($"  ⚠ modèle {nom} en double dans CANOFFRE : le dernier lu est gardé");
        try
        {
            var (docx, cles) = word.Convertir([("", Rtf(l[7]))], Path.Combine(dossier, nom + ".docx"));
            if (!essai)
                Ecrire($"DELETE FROM {bib}.OFR210 WHERE RSOC = ? AND OMTYPD = ? AND RCAT = ? AND RSCAT = ? AND OMCHAP = ? AND OMLANG = ?",
                    [societe, Blanc(type), Blanc(cat), Blanc(scat), chap, Blanc(lang)],
                    $"""
                    INSERT INTO {bib}.OFR210 (RSOC, OMTYPD, RCAT, RSCAT, OMCHAP, OMLANG, OMPRES, OMFICH, OMORIG, OMPMOD)
                    VALUES (?, ?, ?, ?, ?, ?, ?, ?, 'C', ?)
                    """, [societe, Blanc(type), Blanc(cat), Blanc(scat), chap, Blanc(lang), Blanc(pres), docx, Profil]);
            nbModeles++;
            Console.WriteLine($"  modèle {nom} : {cles} mots-clés");
        }
        catch (Exception ex) { nbErreurs++; Console.WriteLine($"  ✗ modèle {nom} : {ex.Message}"); }
    }
}

// ---------- Offres : OFFRE → OFR200 (4 chapitres dans un seul .docx) ----------
if (quoi.Contains("offres"))
{
    var dossier = Directory.CreateDirectory(Path.Combine(sortie, $"offres-{societe}")).FullName;
    var lignes = Lire($"""
        SELECT RDEV, RVERS, TOLANG, ENTETE, CORPS, PRIX, PIED FROM {bib}.OFFRE
        WHERE RSOC = ? {(devisSeul > 0 ? "AND RDEV = ?" : "")} ORDER BY RDEV, RVERS, TOLANG
        """, devisSeul > 0 ? new object[] { societe, devisSeul } : new object[] { societe });
    foreach (var l in lignes)
    {
        var (dev, vers, lang) = (Convert.ToInt32(l[0]), Convert.ToInt32(l[1]), Txt(l[2]));
        var nom = $"{dev:00000}-{vers}-{Langue(lang)}";
        try
        {
            var (docx, cles) = word.Convertir(
                [("Entete", Rtf(l[3])), ("Corps", Rtf(l[4])), ("Prix", Rtf(l[5])), ("Pied", Rtf(l[6]))],
                Path.Combine(dossier, nom + ".docx"));
            var gardee = false;
            if (!essai)
            {
                // Une offre générée ou déposée depuis l'application (OFORIG ≠ C) n'est jamais écrasée
                Ecrire($"DELETE FROM {bib}.OFR200 WHERE RSOC = ? AND RDEV = ? AND RVERS = ? AND OFLANG = ? AND OFORIG = 'C'",
                    [societe, dev, vers, Blanc(lang)], null, []);
                gardee = Lire($"SELECT COUNT(*) FROM {bib}.OFR200 WHERE RSOC = ? AND RDEV = ? AND RVERS = ? AND OFLANG = ?",
                    societe, dev, vers, Blanc(lang)) is [[var n]] && Convert.ToInt32(n) > 0;
                if (!gardee)
                    Ecrire(null, [], $"""
                        INSERT INTO {bib}.OFR200 (RSOC, RDEV, RVERS, OFLANG, OFFICH, OFEMPR, OFORIG, OFPCRE, OFPMOD)
                        VALUES (?, ?, ?, ?, ?, ?, 'C', ?, ?)
                        """, [societe, dev, vers, Blanc(lang), docx, Empreinte(docx), Profil, Profil]);
            }
            if (gardee) { Console.WriteLine($"  offre {nom} : déjà créée ou retouchée dans l'application, gardée"); continue; }
            nbOffres++;
            Console.WriteLine($"  offre {nom} : {cles} mots-clés non remplacés");
        }
        catch (Exception ex) { nbErreurs++; Console.WriteLine($"  ✗ offre {nom} : {ex.Message}"); }
    }
}

// ---------- Textes types communs : OFRTXT → OFR220 (OTPROF à blanc) ----------
if (quoi.Contains("textes"))
{
    var dossier = Directory.CreateDirectory(Path.Combine(sortie, "textes-communs")).FullName;
    var textes = Lire($"SELECT ID, DESIGN, TEXTE FROM {bib}.OFRTXT ORDER BY ID")
        .Select(l => (Designation: Txt(l[1]), Rtf: Rtf(l[2]), Fichier: $"{Convert.ToInt32(l[0]):00000} {Nom(Txt(l[1]))}"));
    nbTextes += ConvertirTextes(textes, " ", dossier);
}

// ---------- Textes types d'un poste : dossier TexteType\Offre → OFR220 (OTPROF = profil) ----------
if (dossierPoste is not null)
{
    var dossier = Directory.CreateDirectory(Path.Combine(sortie, $"textes-{profilPoste}")).FullName;
    var textes = Directory.GetFiles(dossierPoste, "*.rtf").OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
        .Select(f => (Designation: Path.GetFileNameWithoutExtension(f), Rtf: ansi.GetString(File.ReadAllBytes(f)),
                      Fichier: Nom(Path.GetFileNameWithoutExtension(f))));
    nbTextes += ConvertirTextes(textes, profilPoste, dossier);
}

Console.WriteLine($"Terminé en {chrono.Elapsed.TotalSeconds:0} s : {nbModeles} modèle(s), {nbOffres} offre(s), {nbTextes} texte(s) type(s), "
    + $"{nbErreurs} erreur(s){(essai ? " — ESSAI, rien écrit dans Db2" : "")}.");
return nbErreurs == 0 ? 0 : 2;

// ------------------------------------------------------------------
int ConvertirTextes(IEnumerable<(string Designation, string Rtf, string Fichier)> textes, string profil, string dossier)
{
    var liste = textes.ToList();
    if (!essai)
        try { Ecrire($"DELETE FROM {bib}.OFR220 WHERE OTPROF = ? AND OTORIG = 'C'", [profil], null, []); }
        catch (OdbcException ex) { nbErreurs++; Console.WriteLine($"  ✗ textes types{(profil.Trim() == "" ? "" : $" ({profil})")} : {ex.Message}"); return 0; }
    var n = 0;
    foreach (var t in liste)
    {
        try
        {
            var (docx, _) = word.Convertir([("", t.Rtf)], Path.Combine(dossier, t.Fichier + ".docx"));
            var designation = t.Designation.Length > 100 ? t.Designation[..100] : t.Designation;
            if (!essai)
                Ecrire(null, [], $"""
                    INSERT INTO {bib}.OFR220 (OTPROF, OTDESI, OTFICH, OTORIG, OTPMOD) VALUES (?, ?, ?, 'C', ?)
                    """, [profil, designation, docx, Profil]);
            n++;
            Console.WriteLine($"  texte type « {designation} »{(profil.Trim() == "" ? "" : $" ({profil})")}");
        }
        catch (Exception ex) { nbErreurs++; Console.WriteLine($"  ✗ texte type « {t.Designation} » : {ex.Message}"); }
    }
    return n;
}

List<object?[]> Lire(string sql, params object[] valeurs)
{
    using var cmd = cnx.CreateCommand();
    cmd.CommandText = sql;
    cmd.CommandTimeout = 0;
    foreach (var v in valeurs) cmd.Parameters.AddWithValue($"p{cmd.Parameters.Count + 1}", v);
    var lignes = new List<object?[]>();
    using var rd = cmd.ExecuteReader();
    while (rd.Read())
    {
        var l = new object?[rd.FieldCount];
        for (var i = 0; i < rd.FieldCount; i++) l[i] = rd.IsDBNull(i) ? null : rd.GetValue(i);
        lignes.Add(l);
    }
    return lignes;
}

// Suppression puis insertion dans une transaction (l'une ou l'autre peut être omise). Les tables doivent être
// journalisées (STRJRNPF, fin du script SQL), sinon Db2 refuse la transaction (SQL7008).
void Ecrire(string? supprimer, object[] valeursSuppr, string? inserer, object[] valeursIns)
{
    using var tx = cnx.BeginTransaction();
    foreach (var (sql, valeurs) in new[] { (supprimer, valeursSuppr), (inserer, valeursIns) })
    {
        if (sql is null) continue;
        using var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var v in valeurs)
        {
            var nom = $"p{cmd.Parameters.Count + 1}";
            if (v is byte[] octets) cmd.Parameters.Add(nom, OdbcType.Image, octets.Length).Value = octets;
            else cmd.Parameters.AddWithValue(nom, v);
        }
        cmd.ExecuteNonQuery();
    }
    tx.Commit();
}

// CLOB RTF : chaîne (CCSID converti par le pilote) ou octets (CCSID 65535 : ANSI si « {\rtf », sinon EBCDIC)
string Rtf(object? v) => v switch
{
    null => "",
    string t => t,
    byte[] b when b.Length > 4 && b[0] == (byte)'{' && b[1] == (byte)'\\' => ansi.GetString(b),
    byte[] b => ebcdic.GetString(b),
    _ => Convert.ToString(v) ?? "",
};

static string Txt(object? v) => (Convert.ToString(v) ?? "").Trim();
static string Blanc(string v) => v == "" ? " " : v;
static string Langue(string v) => v == "1" ? "en" : "fr";
static string Nom(string v) => v == "" ? "_" : string.Concat(v.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
static string Empreinte(byte[] o) => Convert.ToHexString(SHA256.HashData(o));

// =====================================================================
// Word en liaison tardive (COM) : un seul Word invisible pour toute la conversion
// =====================================================================
sealed class Word : IDisposable
{
    private const int FormatDocx = 16;          // wdFormatDocumentDefault
    private const int SansEnregistrer = 0;      // wdDoNotSaveChanges
    private const int VersLaFin = 0;            // wdCollapseEnd
    private static readonly Regex MotCle = new(@"<\$[A-Z0-9]+>");
    private readonly dynamic app;
    private readonly string temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "NetPrintConversionOffres")).FullName;
    private int numero;

    public Word()
    {
        var type = Type.GetTypeFromProgID("Word.Application")
            ?? throw new InvalidOperationException("Word n'est pas installé sur ce poste (Word.Application introuvable).");
        app = Activator.CreateInstance(type)!;
        app.Visible = false;
        app.DisplayAlerts = 0;   // wdAlertsNone
    }

    // Un ou plusieurs morceaux RTF (chapitres) → un .docx ; chaque chapitre nommé est repéré par un signet « Chapitre_… »
    // (utile au rechargement d'un chapitre, lot O3). Rend le .docx et le nombre de mots-clés <$…> du texte.
    public (byte[] Docx, int MotsCles) Convertir(IReadOnlyList<(string Chapitre, string Rtf)> morceaux, string fichier)
    {
        dynamic doc = app.Documents.Add();
        var ecrits = new List<string>();
        try
        {
            foreach (var (chapitre, rtf) in morceaux)
            {
                if (string.IsNullOrWhiteSpace(rtf)) continue;
                var source = Path.Combine(temp, $"morceau{++numero}.rtf");
                File.WriteAllBytes(source, Encoding.GetEncoding(1252).GetBytes(rtf));
                ecrits.Add(source);
                dynamic fin = doc.Content;
                fin.Collapse(VersLaFin);
                int debut = fin.Start;
                fin.InsertFile(source);
                if (chapitre != "")
                {
                    int finChapitre = doc.Content.End - 1;
                    if (finChapitre > debut) doc.Bookmarks.Add($"Chapitre_{chapitre}", doc.Range(debut, finChapitre));
                }
            }
            string texte = doc.Content.Text;
            var motsCles = MotCle.Matches(texte).Count;
            doc.SaveAs2(fichier, FormatDocx);
            doc.Close(SansEnregistrer);
            doc = null!;
            return (File.ReadAllBytes(fichier), motsCles);
        }
        finally
        {
            if (doc is not null) doc.Close(SansEnregistrer);
            foreach (var f in ecrits) File.Delete(f);
        }
    }

    public void Dispose()
    {
        try { app.Quit(SansEnregistrer); }
        catch { /* Word déjà fermé */ }
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(app);
    }
}
