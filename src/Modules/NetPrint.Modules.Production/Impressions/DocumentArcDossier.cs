using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Documents;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using static NetPrint.Socle.Documents.DocumentsPdf;

namespace NetPrint.Modules.Production.Impressions;

// =====================================================================
// ARC d'un dossier de fabrication (ARC100P / ARC101P, lot P8a) : en-tête société (logo de l'enseigne, adresse : remplace le fond de
// page de l'IBM i), titre et n° du dossier, puis le texte enregistré (ARC105F) en chasse fixe, 74 colonnes, gras si TADB = O ;
// mentions légales et pagination en pied. Même présentation que l'ARC des commandes (module Ventes), recopiée en minimal : un
// module ne référence pas un autre.
// =====================================================================
internal sealed class DocumentArcDossier(TexteArcEnregistre texte, IdentiteSociete? societe, bool apercu) : IDocument
{
    // Logos des éditions WinDev propres à l'ARC : LogoArc<soc>… (même choix que l'ARC des commandes)
    public const string TypeLogo = "Arc";

    public void Compose(IDocumentContainer conteneur) => conteneur.Page(page =>
    {
        page.PageStandard(apercu);
        page.FondSociete(societe?.Logo);
        page.Header().Element(Entete);
        page.Content().PaddingTop(10).Column(col =>
        {
            foreach (var l in texte.Lignes)
                col.Item().Text(l.Texte == "" ? " " : l.Texte).FontFamily(Polices.ChasseFixe).FontSize(9).Gras(l.Gras);
        });
        page.Footer().Element(Pied);
    });

    private void Entete(IContainer c) => c.Row(ligne =>
    {
        ligne.RelativeItem().Column(col =>
        {
            if (col.LogoSociete(societe?.Logo, 48, 170) || societe is null) return;
            col.Item().Text(societe.RaisonSociale).Bold().FontSize(11).FontColor(Couleurs.Accent);
            foreach (var l in new[] { societe.Rue1, societe.Rue2, $"{societe.CodePostal} {societe.Ville}".Trim() }.Where(x => x != ""))
                col.Item().Text(l).FontSize(8);
            var contact = string.Join(" · ", new[] { societe.Telephone == "" ? "" : $"Tél. {societe.Telephone}", societe.Email, societe.SiteWeb }
                .Where(x => x != ""));
            if (contact != "") col.Item().Text(contact).FontSize(8).FontColor(Couleurs.Discret);
        });
        ligne.ConstantItem(260).AlignRight().Column(col =>
        {
            col.Item().AlignRight().Text("ACCUSÉ DE RÉCEPTION DE COMMANDE").Bold().FontSize(11).FontColor(Couleurs.Accent);
            col.Item().AlignRight().Text($"Dossier {texte.Dossier}").Bold().FontSize(11);
            if (texte.ReferenceCommande != "")
                col.Item().AlignRight().Text($"Votre commande {texte.ReferenceCommande}"
                                             + (texte.DateCommande is { } dc ? $" du {Date(dc)}" : "")).FontSize(8);
            col.Item().AlignRight().Text(DateLongue(DateOnly.FromDateTime(DateTime.Today))).FontColor(Couleurs.Discret);
        });
    });

    private void Pied(IContainer c) => c.BorderTop(0.5f).BorderColor(Couleurs.Trait).PaddingTop(4).Row(r =>
    {
        r.RelativeItem().Text(societe is null ? "" : $"{societe.RaisonSociale} · {societe.MentionsLegales}".Trim(' ', '·'))
            .FontSize(7).FontColor(Couleurs.Discret);
        r.ConstantItem(170).AlignRight().Text(t =>
        {
            t.DefaultTextStyle(s => s.FontSize(7).FontColor(Couleurs.Discret));
            t.Span($"ARC {texte.Dossier} · ");
            t.CurrentPageNumber();
            t.Span(" / ");
            t.TotalPages();
        });
    });
}
