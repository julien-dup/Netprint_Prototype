using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Lot S5i : copie d'un devis vers une destination (SPCHCO / FCHCO, puis écran 0 de DEV100) : même tiers par défaut,
// autre client, prospect ou devis type. FCHCO : clés du tiers ; devis type : enlèvement 'E', port, adresse et transporteur
// à blanc, pas de lieu, de fraction ni d'espacement, facturation '2', fabricant = initiales du profil ; client ou
// prospect : conditions de livraison du type de produit (VDCLAL…VDFATL), puis bloc « client changé » de l'écran 0.
// Puis l'écran 0 recharge représentant, interlocuteur, quantité juste et monnaie (CMON, sinon SMON) du destinataire.
// =====================================================================
public sealed record DestinationCopie(string TypeCout, int General, int Client, int Prospect)
{
    public bool DevisType => TypeCout == "T";
    public bool EstProspect => !DevisType && Client == 0 && Prospect != 0;

    // Clés écrites dans D5000F (RCOUT, RGEN, RCLI, RPROSP)
    public DestinationCopie Normalisee() => DevisType ? new("T", 0, 0, 0)
        : EstProspect ? new("C", 0, 0, Prospect) : new("C", General, Client, 0);

    public string Libelle => DevisType ? "devis type" : EstProspect ? $"prospect {Prospect}" : $"client {General} {Client}";
}

// Événement d'un dossier de commande (AB0019, types DOS030 affichés au renouvellement : TEAPRE = 'O'), AB0019R2
public sealed record EvenementDossier(string Type, string Libelle, DateTime? Date, string Texte1, string Texte2);

public static class CopieDevis
{
    // livraison : conditions de livraison d'un client ou prospect (CreationDevis.Livraison : type de produit, puis bloc
    // « client changé » de l'écran 0) ; ignorée pour un devis type
    public static void Appliquer(Devis d, DestinationCopie destination, IEnumerable<(string Colonne, object Valeur)>? livraison)
    {
        var n = destination.Normalisee();
        d.TypeDevis = n.TypeCout;
        d.CollectifClient = n.General;
        d.ClientId = n.Client;
        d.ProspectId = n.Prospect;
        d.transporteur ??= new Transporteur();
        if (n.DevisType)
        {
            d.enlevementAlivrer = "E"; d.typePort = ""; d.DestinationFacturation = ""; d.transporteur.Id = 0;
            d.nombreLieuxLivraison = 0; d.FractionLivraisons = 0; d.EspacementMois = 0; d.ModeFacturation = "2";
            return;
        }
        foreach (var (colonne, valeur) in livraison ?? [])
        {
            switch (colonne)
            {
                case "DECLAL": d.enlevementAlivrer = Convert.ToString(valeur) ?? ""; break;
                case "DEPORT": d.typePort = Convert.ToString(valeur) ?? ""; break;
                case "DETRS": d.transporteur.Id = Convert.ToInt32(valeur); break;
                case "DELIEU": d.nombreLieuxLivraison = Convert.ToInt32(valeur); break;
                case "DEFAC": d.DestinationFacturation = Convert.ToString(valeur) ?? ""; break;
                case "DEFRAC": d.FractionLivraisons = Convert.ToInt32(valeur); break;
                case "DEMOIS": d.EspacementMois = Convert.ToInt32(valeur); break;
                case "DEFATL": d.ModeFacturation = Convert.ToString(valeur) ?? ""; break;
            }
        }
    }
}
