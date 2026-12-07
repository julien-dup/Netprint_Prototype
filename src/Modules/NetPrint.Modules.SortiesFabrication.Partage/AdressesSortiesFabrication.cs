namespace NetPrint.Modules.SortiesFabrication.Partage;

// Adresses du module. Les @page des écrans reprennent ces valeurs en dur (un @page ne lit pas une constante).
// 07/12/2026 : plus de tablette ni d'API pour ce module (la tablette de l'atelier est le module Atelier).
public static class AdressesSortiesFabrication
{
    // Écran du PC (mode serveur) : DescriptionModule.Url du module
    public const string EcranPc = "/fabrication/sorties";

    // Connexion de l'atelier : où renvoyer un écran commun qui perdrait sa session (SessionAtelierExpireeException)
    public const string ConnexionAtelier = "/atelier/connexion";
}
