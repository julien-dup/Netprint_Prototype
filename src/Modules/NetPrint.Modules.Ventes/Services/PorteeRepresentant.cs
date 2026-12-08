using NetPrint.Socle.Droits;

namespace NetPrint.Modules.Ventes.Services;

// Représentant imposé (« mes dossiers ») d'une portée lue par IDroits, commun aux commandes et aux devis ; null = pas de
// restriction. Règle unique du Noyau (RepresentantImpose.Depuis) : profil limité sans représentant => 0, jamais « tout ».
internal static class PorteeRepresentant
{
    internal static int? RepresentantImpose(Portee portee) => NetPrint.Noyau.Droits.RepresentantImpose.Depuis(portee);
}
