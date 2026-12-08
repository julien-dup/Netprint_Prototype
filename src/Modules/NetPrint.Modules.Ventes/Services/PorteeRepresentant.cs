using NetPrint.Socle.Droits;

namespace NetPrint.Modules.Ventes.Services;

// Représentant imposé (« mes dossiers ») d'une portée lue par IDroits, commun aux commandes et aux devis ; null = pas de
// restriction. Comportement d'origine (RepresentantImposeAsync des commandes et des devis, B000F) : profil limité
// (ILIMIT = 'O') sans représentant (RREPR vide) => 0, le profil restait limité (il ne voyait que les dossiers sans
// représentant). Une portée limitée sans représentant garde ce comportement : 0, jamais « tout ».
internal static class PorteeRepresentant
{
    internal static int? RepresentantImpose(Portee portee) => portee.Limitee ? portee.Representant ?? 0 : null;
}
