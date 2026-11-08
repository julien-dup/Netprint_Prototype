namespace NetPrint.Noyau.Tiers;

// =====================================================================
// Détail d'un client (FEN_SaisieClient, en lecture) : contacts PRT051F et leurs rôles de destinataire (R13), adresses
// A500F, jours de livraison PRT053F, textes BL (CLITXB) et facture (CLITXF), historique des modifications PRT056F,
// cahier des charges (CLICCE, CLICCD, chapitres CCCHAP).
// =====================================================================
public sealed record DetailClient(
    IReadOnlyList<ContactClient> Contacts, IReadOnlyList<AdresseClient> Adresses, IReadOnlyList<JoursLivraison> JoursLivraison,
    IReadOnlyList<string> TexteBl, IReadOnlyList<string> TexteFacture, IReadOnlyList<ModificationClient> Modifications,
    IReadOnlyList<ChapitreCahierCharges> CahierCharges,
    bool Tronque);   // une des listes a été coupée au garde-fou (LimitesRecherche.Maximum)

// Chapitre du cahier des charges d'un client (ChargeCahierCharges) : texte CLICCD et documents où il s'imprime
public sealed record ChapitreCahierCharges(
    string Code, string Libelle, IReadOnlyList<string> Texte, AffichageChapitre Devis, AffichageChapitre Dossier, AffichageChapitre Bl,
    AffichageChapitre Facture, AffichageChapitre EditionDossier);

// Affiche : le chapitre s'imprime sur ce document ; DuChapitre : valeur héritée du chapitre (CCCHAP), le client n'ayant
// ni « O » ni « N » (le WinDev l'affichait en magenta)
public sealed record AffichageChapitre(bool Affiche, bool DuChapitre)
{
    public static AffichageChapitre Lire(string client, string chapitre)
    {
        var (c, h) = (client.Trim().ToUpperInvariant(), chapitre.Trim().ToUpperInvariant());
        return c is "O" or "N" ? new(c == "O", false) : new(h == "O", true);
    }
}

// Périmètre représentant (B000F.ILIMIT) : un profil limité ne voit que les clients de son représentant ; sans représentant
// (0), aucun. Règle commune au tiers et aux vues des modules.
public static class PerimetreRepresentant
{
    public static bool Accessible(int representantClient, int? impose) => impose is null || impose != 0 && representantClient == impose;
}

// Document reçu par le contact ; Defaut : destinataire proposé par défaut (CNxxxD)
public sealed record RoleContact(string Document, bool Defaut);

public sealed record ContactClient(
    int Ligne, string Civilite, string Nom, CodeTiers Fonction, string Service, string Telephone, int Poste, string Portable,
    string Email, int AdresseLiee, IReadOnlyList<RoleContact> Roles);

public sealed record AdresseClient(
    int Numero, int Priorite, string Nom, IReadOnlyList<string> Rues, string CodePostal, string Ville, string Pays, string Telephone,
    string Telecopie, string Email, CodeTiers Transporteur, bool Livraison, bool LivraisonParDefaut, bool Facturation,
    bool FacturationParDefaut, bool Offre, bool Arc, string Commentaire, string CodeEan);

// Adresse 0 : toutes les adresses du client. Jours : lundi à samedi ; Arrivee : jour d'arrivée quand le départ est ce jour-là
public sealed record JoursLivraison(int Adresse, string NomAdresse, string Mode, IReadOnlyList<bool> Jours, IReadOnlyList<string> Arrivee)
{
    public static readonly string[] NomsJours = ["Lundi", "Mardi", "Mercredi", "Jeudi", "Vendredi", "Samedi"];

    // JLMODE (FEN_SaisieClient) ; JLARxx : 1 lundi à 6 samedi
    public static string LibelleMode(string code) => code switch { "1" => "Date de livraison", "2" => "Départ usine", _ => "" };
    public static string Jour(string code) => int.TryParse(code, out var n) && n is >= 1 and <= 6 ? NomsJours[n - 1] : "";
}

public sealed record ModificationClient(DateOnly? Date, string Libelle, string Profil)
{
    // HMTYPE (ChargeHistoModifs) ; type blanc : modification sans précision
    public static string LibelleType(string type, int ancienRepresentant, int prospect) => type switch
    {
        "C" => prospect != 0 ? $"Création à partir du prospect {prospect:00000}" : "Création",
        "A" => "Changement d'adresse",
        "R" => $"Changement de représentant (ancien {ancienRepresentant})",
        _ => "Modification",
    };
}
