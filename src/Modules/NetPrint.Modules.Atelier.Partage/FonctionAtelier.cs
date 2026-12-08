namespace NetPrint.Modules.Atelier.Partage;

// Une fonction du menu d'une version de tablette (FEN_Menu du WinDev) : rang et libellé du bouton, droit qui l'affiche
// (nom d'un droit AUTO_* de USERS_TAB), adresse de l'écran (vide tant que la fonction n'est pas livrée : bouton grisé
// « bientôt »), masquée (bouton jamais visible dans le WinDev : non affichée tant que son usage n'est pas confirmé).
public sealed record FonctionAtelier(int Rang, string Libelle, string Droit, string Adresse = "", bool Masquee = false)
{
    public bool Livree => Adresse != "";
}
