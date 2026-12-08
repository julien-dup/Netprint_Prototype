using NetPrint.Socle.Droits;

namespace NetPrint.Noyau.Droits;

// Représentant imposé (« mes dossiers ») d'une portée lue par IDroits ; null = pas de restriction. Règle unique, pour les
// tiers du Noyau et pour les modules (commandes, devis). Comportement d'origine (RepresentantImposeAsync des tiers, des
// commandes et des devis, B000F) : profil limité (ILIMIT = 'O') sans représentant (RREPR vide) => 0, le profil restait
// limité (tiers : aucun tiers accessible ; dossiers : seulement ceux sans représentant). Une portée limitée sans
// représentant garde ce comportement : 0, jamais « tout ».
public static class RepresentantImpose
{
    public static int? Depuis(Portee portee) => portee.Limitee ? portee.Representant ?? 0 : null;
}
