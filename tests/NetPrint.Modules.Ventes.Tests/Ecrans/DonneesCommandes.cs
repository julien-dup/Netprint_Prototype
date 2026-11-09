using NetPrint.Modules.Ventes.Contrats;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Commandes d'essai pour les tests d'écrans (aucune base) : client Clarins 411100 376, lignes à 1 000 ex. à 120 € le mille
internal static class DonneesCommandes
{
    public static readonly CleCommande Cle = new(68916, "9");

    public static LigneCommandeListe Ligne(int numero, CleCommande? commande = null, bool soldee = false, bool aLaDemande = false) => new(
        commande ?? Cle, numero, "402172", "", "", $"Étiquette {numero}", "", aLaDemande, false, "", new DateOnly(2026, 12, 1),
        1000, 0, 0, 1000, 120m, "M", false, false, 120m, "", 0, "", "", soldee, 0);

    public static CommandeListe Commande(int numero, EtatCommande etat = EtatCommande.EnCours, string client = "411100 376", int lignes = 1)
    {
        var cle = new CleCommande(numero, "1");
        return new(cle, TypesCommande.Negoce, client, "CLARINS", "", "REF-" + numero, "Étiquettes", new DateOnly(2026, 11, 2), null,
            new DateOnly(2026, 12, 1), null, "Représentant", "LEN", "", etat, 120m * lignes, 0,
            Enumerable.Range(1, lignes).Select(n => Ligne(n, cle, soldee: etat == EtatCommande.Soldee)).ToList());
    }

    public static FicheCommande Fiche(EtatCommande etat = EtatCommande.EnCours, bool nonModifiable = false, DroitsCommandes? droits = null,
        params LigneCommandeListe[] lignes)
    {
        var entete = new EnteteCommande(Cle, TypesCommande.Negoce, "1", "411100 376", "CLARINS", "", "", "Étiquettes", "", "REF-ESSAI", "",
            new DateOnly(2026, 11, 2), null, new DateOnly(2026, 12, 1), "", "Représentant", 0, "LEN", "", "", "DLP", "À livrer", "D",
            "Chèque", "EUR", "V01", 0, false, 0, nonModifiable, false, etat == EtatCommande.Soldee ? new DateOnly(2026, 11, 5) : null, etat,
            lignes.Sum(l => l.Valeur));
        return new(entete, lignes.Select(l => new LigneFiche(l, "SIÈGE", null, "", 0, 0, 0, 0, 0, 0, "", "", "")).ToList(), [], [], [], [], 0,
            droits ?? DroitsCommandes.Tous);
    }
}
