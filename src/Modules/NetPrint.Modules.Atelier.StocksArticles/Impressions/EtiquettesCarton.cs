using System.Globalization;
using NetPrint.Modules.Atelier.StocksArticles.Partage;
using NetPrint.Socle.Documents;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static NetPrint.Socle.Documents.DocumentsPdf;

namespace NetPrint.Modules.Atelier.StocksArticles.Impressions;

// =====================================================================
// Étiquettes des cartons de StocksArticles (lot SA5) : editeEtiquetteCarton et editeEtiquetteContenu d'ArticlesController
// (FPDF), au format du paramètre ETIQCARTONL × ETIQCARTONH (mm, 100 × 100 chez PRINTOR). Déposées en PDF sur l'IFS ; l'impression
// est faite ailleurs (comme le PHP).
// =====================================================================

// Expéditeur (custom.ini nomSociete, villeSociete) et format de l'étiquette (mm)
internal sealed record FormatEtiquette(string Expediteur, string VilleExpediteur, float Largeur, float Hauteur);

// Bloc de l'étiquette de contenu : un par article, lot (OF) et commande, quantité cumulée des unités ; unité de vente (StocksArticles
// PETREL) affichée après la quantité
internal sealed record ContenuEtiquette(
    string Article, string Lot, string RefImprime, string Designation, string RefCommande, string Commande, decimal Quantite,
    string UniteVente = "");

internal static class EtiquettesCarton
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    // Blocs de l'étiquette de contenu (le PHP regroupe par article, OF et n° de commande). StocksArticles PETREL (refClient) :
    // référence propre au client à la place de la réf. imprimé si elle existe, unité de vente après la quantité.
    public static List<ContenuEtiquette> Contenus(CartonStocks carton, bool refClient = false) =>
    [
        .. carton.Unites
            .GroupBy(u => (u.Article, u.NumeroOf, u.CleOf, u.Commande))
            .Select(g =>
            {
                var u = g.First();
                return new ContenuEtiquette(u.Article, $"{u.NumeroOf:00000}{u.CleOf}",
                    refClient && u.RefClient != "" ? u.RefClient : u.RefImprime, u.Designation, u.RefCommande,
                    u.Commande == 0 ? "" : $"{u.Commande:00000}{u.CleCommande}", g.Sum(x => x.Quantite), refClient ? u.UniteVente : "");
            }),
    ];

    // Étiquette carton : expéditeur, destinataire (livraison de l'OPR), « Carton <opr> - <n°> », Code 39 du code du carton
    public static byte[] Carton(FormatEtiquette f, OprStocks opr, int carton)
    {
        var code = CodesCarton.Code(opr.Numero, carton);
        return Generer(f, page => page.Content().Border(0.8f).Padding(3, Unit.Millimetre).Column(col =>
        {
            col.Item().Row(r =>
            {
                r.ConstantItem(22, Unit.Millimetre).Text("Expéditeur :");
                r.RelativeItem().Column(c =>
                {
                    c.Item().Text(f.Expediteur);
                    c.Item().Text(f.VilleExpediteur);
                });
            });
            col.Item().PaddingTop(2, Unit.Millimetre).Text("Destinataire :").Underline();
            col.Item().Text(t =>
            {
                t.DefaultTextStyle(s => s.Bold());
                foreach (var l in new[] { opr.LivraisonNom, opr.LivraisonRue1, opr.LivraisonRue2,
                             $"{opr.LivraisonCodePostal} {opr.LivraisonVille}".Trim() }.Where(l => l != ""))
                    t.Line(l);
            });
            col.Item().PaddingTop(3, Unit.Millimetre).Text(t =>
            {
                t.Span($"Carton {opr.Numero} - ").FontSize(14);
                t.Span(carton.ToString(Fr)).FontSize(20).Bold();
            });
            col.Item().PaddingTop(2, Unit.Millimetre).Height(15, Unit.Millimetre).Svg(CodeBarres.Code39Svg(code)).FitArea();
            col.Item().AlignCenter().Text(code).FontSize(8);
        }));
    }

    // Étiquette de contenu : deux blocs par page (lot, code, réf. imprimé, désignation, commande, quantité certifiée, date de
    // fabrication = jour de l'édition, comme le PHP)
    public static byte[] Contenu(FormatEtiquette f, int opr, int carton, IReadOnlyList<ContenuEtiquette> contenus, DateOnly jour)
    {
        var pages = contenus.Chunk(2).ToList();
        if (pages.Count == 0) pages.Add([]);
        return Generer(f, pages.Count, (page, i) => page.Content().Column(col =>
        {
            col.Item().Text(t =>
            {
                t.Span("OPR : ");
                t.Span($"{opr}   ").Bold();
                t.Span($"Carton : {carton}").FontSize(12).Bold();
            });
            foreach (var c in pages[i])
                col.Item().PaddingTop(2, Unit.Millimetre).Border(0.8f).Padding(2, Unit.Millimetre).Column(b =>
                {
                    b.Item().Text(t => { t.Span("Lot : "); t.Span(c.Lot).Bold(); });
                    b.Item().Text(t => { t.Span("Code : "); t.Span(c.Article).Bold(); });
                    b.Item().Text(t => { t.Span("Réf. imprimé : "); t.Span(c.RefImprime).Bold(); });
                    b.Item().Text(c.Designation).Bold();
                    b.Item().Text(t =>
                    {
                        t.Span("Commande : "); t.Span(c.RefCommande).Bold();
                        t.Span("   N/Réf. cde : "); t.Span(c.Commande).Bold();
                    });
                    b.Item().Text(t =>
                    {
                        t.Span("Quantité certifiée : ");
                        t.Span((c.Quantite.ToString("#,##0.###", Fr) + " " + c.UniteVente).Trim()).Bold();
                    });
                    b.Item().Text(t => { t.Span("Date de fabrication : "); t.Span(jour.ToString("dd/MM/yy", Fr)).Bold(); });
                });
        }));
    }

    private static byte[] Generer(FormatEtiquette f, Action<PageDescriptor> page) => Generer(f, 1, (p, _) => page(p));

    private static byte[] Generer(FormatEtiquette f, int pages, Action<PageDescriptor, int> page)
    {
        Initialiser();
        return Document.Create(conteneur =>
        {
            for (var i = 0; i < pages; i++)
            {
                var n = i;
                conteneur.Page(p =>
                {
                    p.Size(new PageSize(f.Largeur, f.Hauteur, Unit.Millimetre));
                    p.Margin(4, Unit.Millimetre);
                    p.DefaultTextStyle(t => t.FontSize(8).FontFamily(Polices.Texte));
                    page(p, n);
                });
            }
        }).GeneratePdf();
    }
}
