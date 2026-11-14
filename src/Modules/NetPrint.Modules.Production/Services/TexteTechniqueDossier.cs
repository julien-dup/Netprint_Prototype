using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Texte technique d'un dossier (DOS560, lot P4d ; AB0011) : 8 lignes de 40 caractères (CCTXT1 à 8) et où l'imprimer (ARC,
// BL, facture : CCIARC, CCIBL, CCIFAC, O / N ; à blanc → N à l'ouverture). Enregistrement (SPVAL) : une transaction, ligne
// AB0011 créée si elle manque, historique DOS040 « TT » ; rien d'écrit si rien n'a changé ; ligne de plus de 40 caractères
// refusée (comme la saisie des commandes, SaisieCommandesService, qui écrit les mêmes zones). Refus si le dossier est soldé
// ou modifié entre-temps (DOS560 ne contrôlait pas le solde). À regrouper un jour avec la saisie des commandes (Noyau).
// =====================================================================
public interface ITexteTechniqueDossier
{
    Task<TexteTechniqueLu?> LireAsync(int numero, string cle, CancellationToken ct = default);

    Task EnregistrerAsync(int numero, string cle, TexteTechnique texte, string empreinte, CancellationToken ct = default);
}

public sealed class TexteTechnique
{
    public const int Lignes = 8, Largeur = 40;

    public string[] Texte { get; set; } = [.. Enumerable.Repeat("", Lignes)];
    public bool SurArc { get; set; }
    public bool SurBl { get; set; }
    public bool SurFacture { get; set; }

    public TexteTechnique Copier() => new() { Texte = [.. Texte], SurArc = SurArc, SurBl = SurBl, SurFacture = SurFacture };
}

public sealed record TexteTechniqueLu(int Numero, string Cle, TypeDossier Type, string Designation, bool Solde, bool Modifiable,
    TexteTechnique Texte, string Empreinte);

internal sealed class TexteTechniqueDossierService(TexteTechniqueDossierDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers,
    IUtilisateurCourant utilisateur) : ITexteTechniqueDossier
{
    public async Task<TexteTechniqueLu?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (lu is null) return null;
        var modifiable = !lu.Solde && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        return lu with { Modifiable = modifiable, Empreinte = Empreinte(lu.Texte) };
    }

    public async Task EnregistrerAsync(int numero, string cle, TexteTechnique texte, string empreinte, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var t = Normaliser(texte);
        if (t.Texte.Select((l, i) => (l, i)).FirstOrDefault(x => x.l.Length > TexteTechnique.Largeur) is { l: not null } trop)
            throw new RegleMetierException($"La ligne {trop.i + 1} du texte technique dépasse {TexteTechnique.Largeur} caractères.");
        await donnees.EnregistrerAsync(u.Societe, u.Profil, numero, UrlsProduction.CleLue(cle), t, empreinte, Empreinte,
            await tiers.RepresentantImposeAsync(ct), ct);
    }

    // Chaque ligne précédée de sa longueur : deux textes différents ne donnent jamais la même empreinte
    internal static string Empreinte(TexteTechnique t) =>
        string.Concat(t.Texte.Select(l => $"{l.Length}:{l}")) + $"|{t.SurArc}|{t.SurBl}|{t.SurFacture}";

    // Toujours 8 lignes, blancs de fin retirés (une ligne trop longue est refusée à l'enregistrement)
    internal static TexteTechnique Normaliser(TexteTechnique saisi)
    {
        var lignes = saisi.Texte ?? [];
        return new TexteTechnique
        {
            Texte = [.. Enumerable.Range(0, TexteTechnique.Lignes).Select(i => (i < lignes.Length ? lignes[i] : null)?.TrimEnd() ?? "")],
            SurArc = saisi.SurArc, SurBl = saisi.SurBl, SurFacture = saisi.SurFacture,
        };
    }
}
