using NetPrint.Modules.Logistique.Services;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Documents;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static NetPrint.Socle.Documents.DocumentsPdf;

namespace NetPrint.Modules.Logistique.Impressions;

// =====================================================================
// Certificat de conformité (reprise modernisée d'EXP045P / EXP045PR) : une page par élément, article et lot ; logo de
// la société (LogoCc<soc>…, sinon le logo général ; l'overlay PRT054F.CFLOGO de l'AS400 n'existe pas ici), cadre des
// références, textes et signatures de la fiche client (PRT054F).
// =====================================================================
internal sealed class DocumentCertificatConformite(ModeleCertificat m, IdentiteSociete? societe, bool apercu) : IDocument
{
    public const string TypeLogo = "Cc";

    public void Compose(IDocumentContainer conteneur)
    {
        foreach (var p in m.Pages)
            conteneur.Page(page =>
            {
                page.PageStandard(apercu);
                page.DefaultTextStyle(t => t.FontSize(11).FontFamily(Polices.Texte).FontColor(Couleurs.Texte));
                page.Content().Column(col =>
                {
                    col.Spacing(14);
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Column(c =>
                        {
                            if (societe?.Logo is { } logo) c.Item().MaxHeight(60).MaxWidth(200).Image(logo).FitArea();
                            else if (societe is not null) c.Item().Text(societe.RaisonSociale).Bold().FontSize(13).FontColor(Couleurs.Accent);
                        });
                    });
                    col.Item().PaddingVertical(10).AlignCenter().Text("CERTIFICAT DE CONFORMITÉ").Bold().FontSize(18);
                    col.Item().Border(0.75f).BorderColor(Couleurs.Trait).Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.ConstantColumn(130); c.RelativeColumn(); c.ConstantColumn(110); c.RelativeColumn(); });
                        void Cellule(string libelle, string valeur)
                        {
                            t.Cell().BorderBottom(0.5f).BorderColor(Couleurs.Trait).Padding(5).Text(libelle).FontColor(Couleurs.Discret);
                            t.Cell().BorderBottom(0.5f).BorderColor(Couleurs.Trait).Padding(5).Text(valeur).SemiBold();
                        }
                        Cellule("N° de commande", p.ReferenceCommande);
                        Cellule("V/référence", p.ReferenceImprime);
                        Cellule("N° d'appel", p.NumeroAppel);
                        Cellule("N° de BL", p.NumeroBl.ToString());
                        Cellule("Libellé article", p.Designation);
                        Cellule("Code article", p.Article);
                        Cellule("Date de livraison", p.Livraison?.ToString("dd/MM/yyyy") ?? "");
                        Cellule("Quantité", p.Quantite.ToString("#,##0"));
                        Cellule("N° lot fournisseur", p.Lot);
                        Cellule("N° spécification", p.Specification);
                    });
                    if (m.Textes.Count > 0)
                        col.Item().PaddingTop(10).Column(c => { foreach (var texte in m.Textes) c.Item().Text(texte); });
                    col.Item().PaddingTop(20).Text($"Le {p.Livraison:dd/MM/yyyy}");
                    if (m.Signatures.Count > 0)
                        col.Item().Column(c => { foreach (var s in m.Signatures) c.Item().Text(s).SemiBold(); });
                });
            });
    }
}

// =====================================================================
// Liste de colisage (reprise modernisée d'EXP046P par article et d'EXP046P2 par carton) : n° de BL, fournisseur (la
// société), destinataire, chargement total (palettes, cartons, poids brut), puis palettes et cartons (OPR-colisage),
// quantité, nombre d'UC (SSCC), commande et référence de commande du client.
// =====================================================================
internal sealed class DocumentListeColisage(ModeleColisage m, bool apercu) : IDocument
{
    public void Compose(IDocumentContainer conteneur) => conteneur.Page(page =>
    {
        page.PageStandard(apercu);
        page.Header().Element(Entete);
        page.Content().PaddingTop(10).Element(Lignes);
        page.Footer().AlignRight().Text(t =>
        {
            t.DefaultTextStyle(s => s.FontSize(8).FontColor(Couleurs.Discret));
            t.Span("Page ");
            t.CurrentPageNumber();
            t.Span(" / ");
            t.TotalPages();
        });
    });

    private void Entete(IContainer c) => c.Column(col =>
    {
        col.Item().Row(r =>
        {
            r.RelativeItem().Column(a =>
            {
                a.Item().Text("LISTE DE COLISAGE").Bold().FontSize(13).FontColor(Couleurs.Accent);
                a.Item().PaddingTop(6).Text("Fournisseur").FontSize(7.5f).FontColor(Couleurs.Discret);
                var premiere = true;
                foreach (var l in m.Entete.Fournisseur) { a.Item().Text(l).FontSize(8).Gras(premiere); premiere = false; }
                a.Item().PaddingTop(6).Text("Destinataire").FontSize(7.5f).FontColor(Couleurs.Discret);
                premiere = true;
                foreach (var l in m.Entete.Destinataire) { a.Item().Text(l).FontSize(8).Gras(premiere); premiere = false; }
            });
            r.ConstantItem(160).AlignRight().Column(a =>
            {
                a.Item().AlignRight().Text("Bon de livraison").FontSize(8).FontColor(Couleurs.Discret);
                a.Item().AlignRight().Text(m.Entete.NumeroBl.ToString()).Bold().FontSize(18);
            });
        });
        col.Item().PaddingTop(8).BorderTop(1).BorderBottom(1).BorderColor(Couleurs.Trait).PaddingVertical(4).Row(r =>
        {
            r.RelativeItem().Text("Chargement total :").SemiBold().FontSize(8);
            r.RelativeItem().Text($"{m.Entete.Palettes:#,##0} palettes").FontSize(8);
            r.RelativeItem().Text($"{m.Entete.Cartons:#,##0} cartons").FontSize(8);
            r.RelativeItem().AlignRight().Text($"Poids brut : {m.Entete.PoidsBrut:#,##0} kg").FontSize(8);
        });
    });

    private void Lignes(IContainer c) => c.Table(t =>
    {
        t.ColumnsDefinition(cols =>
        {
            cols.ConstantColumn(80); cols.ConstantColumn(70); cols.RelativeColumn(); cols.ConstantColumn(60); cols.ConstantColumn(45);
            cols.ConstantColumn(65); cols.ConstantColumn(85);
        });
        t.Header(h =>
        {
            foreach (var (libelle, droite) in new[] { ("V/réf.", false), ("Article", false), (m.ParCarton ? "Carton" : "Désignation / carton", false),
                         ("Quantité", true), ("Nb UC", true), ("Commande", false), ("V/cde", false) })
            {
                var cell = h.Cell().BorderBottom(0.75f).BorderColor(Couleurs.Trait).PaddingVertical(3).PaddingLeft(libelle == "Commande" ? 6 : 0);
                if (droite) cell.AlignRight().Text(libelle).SemiBold().FontSize(7.5f);
                else cell.Text(libelle).SemiBold().FontSize(7.5f);
            }
        });
        foreach (var g in m.Groupes)
        {
            t.Cell().PaddingTop(5).Text(g.ReferenceImprime).FontSize(7.5f).SemiBold();
            t.Cell().PaddingTop(5).Text(g.Article).FontSize(7.5f).SemiBold();
            t.Cell().ColumnSpan(5).PaddingTop(5).Text(g.Designation).FontSize(7.5f).SemiBold();
            foreach (var l in g.Lignes)
            {
                t.Cell().Text("");
                t.Cell().Text(m.ParCarton && l.Article != g.Article ? l.Article : "").FontSize(7);
                t.Cell().Text($"Carton {l.Carton}").FontSize(7);
                t.Cell().AlignRight().Text(l.Quantite.ToString("#,##0")).FontSize(7);
                t.Cell().AlignRight().Text(l.UnitesConditionnement.ToString("#,##0")).FontSize(7);
                t.Cell().PaddingLeft(6).Text(l.Commande).FontSize(7);
                t.Cell().Text(l.ReferenceCommande).FontSize(7);
            }
            t.Cell().ColumnSpan(7).PaddingTop(3).BorderBottom(0.5f).BorderColor(Couleurs.Trait);
        }
    });
}
