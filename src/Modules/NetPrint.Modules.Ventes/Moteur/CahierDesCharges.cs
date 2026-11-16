namespace NetPrint.Modules.Ventes.Moteur;

// Recette du 13/11 : cahier des charges du client affiché dans le récap du devis, comme A550R appelé par DEV100
// (caractéristiques client) : chapitres CLICCE du client, titre du chapitre (CCCHAP.TCCLIB) et lignes CLICCD non vides.
internal sealed record ChapitreCahierDesCharges(string Code, string Titre, IReadOnlyList<string> Lignes);

internal static class CahierDesCharges
{
    // Chapitre affiché par A550R appelé par DEV100 (PDEV = 'O', autres paramètres à blanc) : indicateur « afficher au devis »
    // du client (CCADEV), sinon celui du chapitre (TCADEV), égal à 'O' ; A550R compare aussi les indicateurs dossier, BL,
    // facture et récap (CCADOS, CCABL, CCAFAC, CCAAU4, sinon ceux du chapitre) à ses paramètres restés à blanc : un
    // indicateur à blanc fait donc aussi afficher le chapitre (repris tel quel).
    public static bool Affiche(string devis, string dossier, string bl, string facture, string recap) =>
        devis == "O" || dossier == "" || bl == "" || facture == "" || recap == "";

    // Indicateur du client, sinon celui du chapitre
    public static string Indicateur(string client, string chapitre) => client.Trim() != "" ? client.Trim() : chapitre.Trim();
}
