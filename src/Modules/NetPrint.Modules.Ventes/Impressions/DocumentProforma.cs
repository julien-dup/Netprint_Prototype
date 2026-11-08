using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Documents;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static NetPrint.Socle.Documents.DocumentsPdf;

namespace NetPrint.Modules.Ventes.Impressions;

// =====================================================================
// Mise en page de la proforma (reprise d'ETAT_Proforma2) : en-tête société, titre et n°, références et adresse de facturation,
// lignes avec texte complémentaire, totaux HT / TVA / TTC, texte de pied. Même présentation que l'ARC.
// =====================================================================
internal sealed class DocumentProforma(ModeleProforma m, IdentiteSociete? societe) : IDocument
{
    public void Compose(IDocumentContainer conteneur) => conteneur.Page(page =>
    {
        page.PageStandard(apercu: false);
        page.Header().Element(Entete);
        page.Content().PaddingTop(8).Element(Contenu);
        page.Footer().Element(Pied);
    });

    private void Entete(IContainer c) => c.Row(ligne =>
    {
        ligne.RelativeItem().Column(col =>
        {
            if (societe?.Logo is { } logo) col.Item().MaxHeight(48).MaxWidth(170).Image(logo).FitArea();
            if (societe is null) return;
            col.Item().Text(societe.RaisonSociale).Bold().FontSize(11).FontColor(Couleurs.Accent);
            foreach (var l in new[] { societe.Rue1, societe.Rue2, $"{societe.CodePostal} {societe.Ville}".Trim() }.Where(x => x != ""))
                col.Item().Text(l).FontSize(8);
            var contact = string.Join(" · ", new[] { societe.Telephone == "" ? "" : $"Tél. {societe.Telephone}", societe.Email, societe.SiteWeb }
                .Where(x => x != ""));
            if (contact != "") col.Item().Text(contact).FontSize(8).FontColor(Couleurs.Discret);
        });
        ligne.ConstantItem(240).AlignRight().Column(col =>
        {
            col.Item().AlignRight().Text($"{m.L.Titre} {m.Numero}").Bold().FontSize(13).FontColor(Couleurs.Accent);
            if (m.Date is { } d) col.Item().AlignRight().Text(DateLongue(d)).FontColor(Couleurs.Discret);
        });
    });

    private void Contenu(IContainer c) => c.Column(col =>
    {
        col.Spacing(8);
        col.Item().ShowOnce().Row(ligne =>
        {
            ligne.RelativeItem().Background(Couleurs.Fond).Padding(8).Table(t =>
            {
                t.ColumnsDefinition(d => { d.ConstantColumn(105); d.RelativeColumn(); });
                foreach (var (libelle, valeur) in m.References)
                {
                    t.Cell().PaddingBottom(2).Text(libelle).FontColor(Couleurs.Discret);
                    t.Cell().PaddingBottom(2).Text(valeur);
                }
            });
            ligne.ConstantItem(14);
            ligne.ConstantItem(220).Border(0.6f).BorderColor(Couleurs.Trait).Padding(10).Column(adr =>
            {
                var premiere = true;
                foreach (var l in m.Adresse)
                {
                    adr.Item().Text(l).FontSize(10).Gras(premiere);
                    premiere = false;
                }
            });
        });
        col.Item().Element(Lignes);
        col.Item().AlignRight().Width(240).Element(Totaux);
        if (m.Pied.Count > 0)
            col.Item().PaddingTop(6).Column(p => { foreach (var l in m.Pied) p.Item().Text(l == "" ? " " : l); });
    });

    private void Lignes(IContainer c) => c.Table(t =>
    {
        t.ColumnsDefinition(d =>
        {
            d.ConstantColumn(90);
            d.RelativeColumn();
            d.ConstantColumn(62);
            d.ConstantColumn(50);
            d.ConstantColumn(62);
            d.ConstantColumn(70);
        });
        t.Header(h =>
        {
            IContainer Titre(IContainer x) => x.Background(Couleurs.Accent).PaddingVertical(4).PaddingHorizontal(4);
            h.Cell().Element(Titre).Text(m.L.Reference).FontColor(Colors.White).Bold();
            h.Cell().Element(Titre).Text(m.L.Designation).FontColor(Colors.White).Bold();
            h.Cell().Element(Titre).AlignRight().Text(m.L.Quantite).FontColor(Colors.White).Bold();
            h.Cell().Element(Titre).AlignCenter().Text(m.L.Unite).FontColor(Colors.White).Bold();
            h.Cell().Element(Titre).AlignRight().Text(m.L.PrixUnitaire).FontColor(Colors.White).Bold();
            h.Cell().Element(Titre).AlignRight().Text(m.L.Valeur).FontColor(Colors.White).Bold();
        });
        static IContainer Cellule(IContainer x) => x.BorderBottom(0.5f).BorderColor(Couleurs.Trait).PaddingVertical(3).PaddingHorizontal(4);
        foreach (var l in m.Lignes)
        {
            t.Cell().Element(Cellule).Text(l.Reference).Bold();
            t.Cell().Element(Cellule).Text(x =>
            {
                x.Line(l.Designation);
                foreach (var ligne in l.Texte) x.Line(ligne == "" ? " " : ligne).FontSize(7.5f).FontColor(Couleurs.Discret);
            });
            t.Cell().Element(Cellule).AlignRight().Text(Quantite(l.Quantite));
            t.Cell().Element(Cellule).AlignCenter().Text(l.Unite);
            t.Cell().Element(Cellule).AlignRight().Text(l.PrixUnitaire is { } p ? Prix(p) : "");
            t.Cell().Element(Cellule).AlignRight().Text(l.Gratuite ? "—" : Montant(l.Valeur));
        }
    });

    private void Totaux(IContainer c) => c.Border(0.6f).BorderColor(Couleurs.Trait).Padding(6).Column(col =>
    {
        void Ligne(string libelle, string valeur, bool gras = false) => col.Item().Row(r =>
        {
            r.RelativeItem().Text(libelle).Gras(gras);
            r.ConstantItem(90).AlignRight().Text(valeur).Gras(gras);
        });
        Ligne($"{m.L.Ht} ({m.Devise})", Montant(m.Totaux.MontantHt));
        Ligne($"{m.L.Tva} {Quantite(m.Totaux.TauxTva)} %", Montant(m.Totaux.Tva));
        Ligne($"{m.L.Ttc} ({m.Devise})", Montant(m.Totaux.NetAPayer), gras: true);
    });

    private void Pied(IContainer c) => c.BorderTop(0.5f).BorderColor(Couleurs.Trait).PaddingTop(4).Row(r =>
    {
        r.RelativeItem().Text(societe is null ? "" : $"{societe.RaisonSociale} · {societe.MentionsLegales}".Trim(' ', '·'))
            .FontSize(7).FontColor(Couleurs.Discret);
        r.ConstantItem(170).AlignRight().Text(t =>
        {
            t.DefaultTextStyle(s => s.FontSize(7).FontColor(Couleurs.Discret));
            t.Span($"{m.L.Titre} {m.Numero} · ");
            t.CurrentPageNumber();
            t.Span(" / ");
            t.TotalPages();
        });
    });
}
