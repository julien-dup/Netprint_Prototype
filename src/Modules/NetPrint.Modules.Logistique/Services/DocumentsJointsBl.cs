using NetPrint.Modules.Logistique.Donnees;

namespace NetPrint.Modules.Logistique.Services;

// =====================================================================
// Documents joints au BL selon la fiche client (remarque de David du 13/11) : règles d'EnvoideBL, EXPEMANA2, EXP045P,
// EXP046P et EXP046P2, sans base.
//   - Certificat de conformité si PRT054F.CFEDIT = 'O' et que le BL a au moins un article stocké.
//   - Liste de colisage si AA0003.CDRES2 = '1' (par article) ou '2' (par carton), BL ni de sous-traitance ni « de frais ».
//   - Un document sans ligne n'est pas produit (le RPG n'imprimait rien).
// ÉCART : une page de certificat par élément, article et lot, avec la quantité totale du lot (EXP045P imprimait la
// quantité de la première ligne lue du lot quand le lot figurait sur plusieurs lignes du BL).
// =====================================================================
internal sealed record PageCertificat(
    int NumeroBl, string ReferenceCommande, string ReferenceImprime, string NumeroAppel, string Designation, string Article,
    DateOnly? Livraison, decimal Quantite, string Lot, string Specification);

internal sealed record ModeleCertificat(int NumeroBl, IReadOnlyList<PageCertificat> Pages, IReadOnlyList<string> Textes,
    IReadOnlyList<string> Signatures);

internal sealed record LigneColisage(string Carton, decimal Quantite, int UnitesConditionnement, string Commande, string ReferenceCommande,
    string Article);   // article et indice

internal sealed record GroupeColisage(string ReferenceImprime, string Article, string Designation, IReadOnlyList<LigneColisage> Lignes);

internal sealed record ModeleColisage(EnteteColisageBrut Entete, bool ParCarton, IReadOnlyList<GroupeColisage> Groupes);

internal static class DocumentsJointsBl
{
    public static bool AvecCertificat(OptionsJointsBl o) => o.Certificat && !o.FraisSeulement;

    public static bool AvecColisage(OptionsJointsBl o) => o.Colisage != "" && !o.SousTraitance && !o.FraisSeulement;

    public static ModeleCertificat? Certificat(int numeroBl, OptionsJointsBl o, IReadOnlyList<LigneCertificatBrute> lignes)
    {
        if (!AvecCertificat(o) || lignes.Count == 0) return null;
        var pages = lignes
            .GroupBy(l => (l.Element, l.Article, l.Indice, l.Lot, l.NumeroAppel))   // un appel par page (son n° y est imprimé)
            .Select(g =>
            {
                var l = g.First();
                return new PageCertificat(numeroBl, l.ReferenceCommande, l.ReferenceImprime, l.NumeroAppel, l.Designation,
                    l.SansCodeArticle ? "" : $"{l.Article} {l.Indice}".Trim(),   // AB001.CCOP10 = 'O' : code article non imprimé
                    l.Livraison, g.Sum(x => x.Quantite), l.Lot, l.Specification);
            }).ToList();
        return new ModeleCertificat(numeroBl, pages, [.. o.TextesCertificat.Where(t => t.Trim() != "")],
            [.. o.Signatures.Where(s => s.Trim() != "")]);
    }

    // EXP046P : groupes par article (lignes par commande puis colisage) ; EXP046P2 : groupes par carton (OPR, colisage)
    public static ModeleColisage? Colisage(OptionsJointsBl o, EnteteColisageBrut entete, IReadOnlyList<LigneColisageBrute> lignes)
    {
        if (!AvecColisage(o) || lignes.Count == 0) return null;
        static string Article(LigneColisageBrute l) => $"{l.Article} {l.Indice}".Trim();
        static LigneColisage Ligne(LigneColisageBrute l) => new($"{l.NumeroOpr}-{l.NumeroColisage}", l.Quantite, l.UnitesConditionnement,
            $"{l.Dossier}/{l.Cle}", l.ReferenceCommande, Article(l));
        var parCarton = o.Colisage == "2";
        var groupes = parCarton
            ? lignes.OrderBy(l => l.NumeroOpr).ThenBy(l => l.NumeroColisage).ThenBy(l => l.Dossier).ThenBy(l => l.Cle, StringComparer.Ordinal)
                .ThenBy(Article, StringComparer.Ordinal)
                .GroupBy(l => (l.NumeroOpr, l.NumeroColisage))
                .Select(g => new GroupeColisage(g.First().ReferenceImprime, Article(g.First()), g.First().DesignationArticle, [.. g.Select(Ligne)]))
            : lignes.OrderBy(Article, StringComparer.Ordinal).ThenBy(l => l.Dossier).ThenBy(l => l.Cle, StringComparer.Ordinal)
                .ThenBy(l => l.NumeroColisage)
                .GroupBy(Article)
                .Select(g => new GroupeColisage(g.First().ReferenceImprime, g.Key, g.First().DesignationArticle, [.. g.Select(Ligne)]));
        return new ModeleColisage(entete, parCarton, [.. groupes]);
    }
}
